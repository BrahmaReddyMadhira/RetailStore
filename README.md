# Store Order Intake

This project demonstrates how a retailer can evaluate OMS orders against store capacity and carrier rules. It is built with .NET 10 and SQLite, and includes a background consumer, REST API, SSE decision events, Swagger, tests, and a small Blazor dashboard.

## Project map

| Area | What it contains |
|---|---|
| `src/StoreOrderIntake.Domain` | Orders, decisions, rejection codes, and configuration models. |
| `src/StoreOrderIntake.Application` | Interfaces and the capacity, carrier, and decision rules. |
| `src/StoreOrderIntake.Infrastructure` | EF Core/SQLite persistence, JSON message input, consumer, and event publishing. |
| `src/StoreOrderIntake.Api` | Minimal APIs, Swagger, dependency injection, and order/capacity endpoints. |
| `src/StoreOrderIntake.Dashboard` | Blazor page showing committed and available store capacity. |
| `tests/StoreOrderIntake.UnitTests` | Fast tests for individual business rules. |
| `tests/StoreOrderIntake.IntegrationTests` | End-to-end API, database, duplicate, concurrency, and event tests. |
| `data/capacity-config.json` | Store schedules, overrides, shut-offs, and carrier settings. |
| `data/order-messages.json` | The sample OMS message stream. |
| `documentation/business-rules-flowchart.md` | A visual explanation of the order decision flow. |

## Running locally

```powershell
dotnet restore StoreOrderIntake.sln
dotnet test StoreOrderIntake.sln
dotnet run --project src/StoreOrderIntake.Api
```

In a second terminal, start the dashboard:

```powershell
dotnet run --project src/StoreOrderIntake.Dashboard
```

The dashboard opens on its local HTTP address, usually `http://localhost:5057`. It defaults to calling the API at `http://localhost:5002/`; change `OrderIntakeApi:BaseUrl` if the API runs elsewhere. Select a store and ship date to see committed orders, committed items, remaining capacity, and the resolved capacity source.

For production, the `appsettings.Production.json` files keep Information-level noise out of logs while preserving warnings and errors. You can override `Logging:LogLevel` through deployment configuration when deeper diagnostics are needed.
## Requirement or product owner questions

1.	What decision should OMS receive?
Which fields and status values should an accepted or rejected response contain? For example, should rejection responses include every applicable reason or just the main reason?
2.	How do you identify a unique order?
Should duplicate detection use messageId, orderId, or a combination of order and ship date?
3.	Can an accepted order be changed or cancelled?
If OMS updates or cancels an accepted order, should the store’s reserved order and item capacity be released or recalculated?
4.	What is the response-time requirement?
How quickly should OMS receive the decision after the order arrives—for example, within 1 second, 5 seconds, or 30 seconds? This will determine the messaging and retry design.

## API overview

| Method | Endpoint | Purpose |
|---|---|---|
| `GET` | `/health` | Returns service health status. |
| `POST` | `/orders/messages` | Submits an OMS order message and returns its accepted, rejected, stale, or duplicate decision. |
| `GET` | `/orders/{orderId}` | Retrieves the persisted order by order ID. |
| `GET` | `/stores/{storeId}/capacity/{date}` | Returns resolved capacity, capacity source, committed load, remaining load, and carrier deadlines. |
| `GET` | `/events/orders` | Opens an SSE stream for `OrderAccepted` and `OrderRejected` decision events. |
| `GET` | `/swagger` | Browses the interactive Swagger UI in Development. |
| `GET` | `/swagger/v1/swagger.json` | Returns the OpenAPI document in Development. |

### Capacity response shape

| Response area | Fields | Meaning |
|---|---|---|
| `capacity` | `maxOrders`, `maxItems` | Resolved order and item limits for the store and ship date. |
| `source` | `type`, `effectiveFrom`, `reason` | Origin of the resolved values: `BASE`, `OVERRIDE`, or `SHUT_OFF`, with optional effective date or reason. |
| `committed` | `orders`, `items` | Accepted order count and accepted item quantity already committed. |
| `remaining` | `orders`, `items` | Remaining order count and item quantity. |
| Assigned carriers | `carrier`, `cutoffLocal`, `cutoffUtc`, `stagingLocal`, `stagingUtc` | Each carrier's fulfillment cutoff and staging deadline in local and UTC time. |

Local deadline timestamps have no offset. UTC values end in `Z`.

## Event delivery

| Item | Behavior |
|---|---|
| Accepted event | `{ "eventType": "OrderAccepted", "orderId": "...", "storeId": "...", "shipDate": "..." }` |
| Rejected event | `{ "eventType": "OrderRejected", "orderId": "...", "reasons": ["..."] }` |
| Event timing | Events are published after the decision is committed. |
| Duplicate message | The stored decision is returned and no second event is published. |
| Current implementation | The in-memory bus delivers events only to currently connected SSE subscribers. |
| Production recommendation | Replace the bus with a durable broker/outbox so disconnected subscribers do not miss events and publication can be coordinated with persistence. |

## Consumer, persistence, and configuration

| Area | Current behavior |
|---|---|
| Consumer | Reads `data/order-messages.json` at startup, then polls every 30 seconds. |
| Concurrency | Processes distinct order streams concurrently, bounded by `OrderConsumer:MaxConcurrency` (default `4`) while preserving arrival order within each order stream. |
| Version handling | Accepted versions prevent a late older accepted message from overwriting newer order state. |
| Idempotency | Repeated message IDs return the original persisted decision and create no second decision record or capacity commitment. |
| Persistence | Uses SQLite and EF Core; migrations run at startup. |
| Transaction boundary | SQLite intake acquires an immediate write transaction before duplicate lookup, capacity evaluation, and persistence. |
| Default database | `data/store-orders.db`. |
| Connection override | Set `ConnectionStrings:Orders`, for example `dotnet user-secrets set "ConnectionStrings:Orders" "Data Source=store-orders.db" --project src/StoreOrderIntake.Api`. |
| Consumer override | Set `OrderConsumer:Enabled=false` to disable polling; JSON paths and poll interval can also be overridden through ASP.NET Core configuration. |
| Logging | Uses the built-in `Microsoft.Extensions.Logging` pipeline and ASP.NET Core logging providers. |
| Tests | Unit and API end-to-end tests use xUnit and Shouldly. |

## How an order is decided

Each message is checked in one place, then one of these outcomes is returned:

- **Accepted:** the complete order fits the store, carrier, and capacity rules.
- **Rejected:** every applicable failure is reported together.
- **Duplicate:** the original stored decision is returned without processing the message again.
- **Stale:** the message is older than or equal to the latest accepted order version.

Capacity is resolved in this order:

1. Use the latest base schedule effective on or before the ship date.
2. Replace base values with a date-specific override.
3. If a shut-off exists, set both limits to zero and give it the highest precedence.

Carrier, cutoff, and capacity rules are all evaluated, so a message can include several rejection codes at once: `NO_ORDER_CAPACITY`, `NO_ITEM_CAPACITY`, `CARRIER_UNAVAILABLE`, `PAST_CUTOFF`, and `STORE_SHUT_OFF`. Rejected orders do not consume capacity. A complete visual flow is available in [the business rules flowchart](documentation/business-rules-flowchart.md).

## Supplied message outcomes

The table below describes the first processing pass through `data/order-messages.json` against an empty local database and the supplied capacity configuration. The consumer preserves fixture order within each order ID; unrelated order IDs may run concurrently. On later passes, already-processed message IDs return their stored decisions, so the outcomes are not recomputed.

| Message ID | Order | Outcome | Reason / notes |
|---|---|---|---|
| `m-001` | `O-1001` | Accepted or rejected | Competes with `m-003`, `m-005`, and `m-006` for store 101's three-order Monday capacity on Nov 23. Exactly one of these four first-time orders is rejected with `NO_ORDER_CAPACITY`; total item quantity remains within 12 for any three. |
| `m-001` (repeat) | `O-1001` | Duplicate; original decision returned | Same message ID; no additional decision, capacity commitment, or event. |
| `m-003` | `O-1003` v2 | Accepted or rejected | Same Nov 23 capacity cohort; if accepted, its following v1 message is stale. If rejected for capacity, the v1 message is evaluated as a new candidate. |
| `m-004` | `O-1003` v1 | Stale or rejected | Stale if v2 was accepted; otherwise evaluated and rejected with `NO_ORDER_CAPACITY` once the three-order limit is committed. |
| `m-005` | `O-1004` | Accepted or rejected | Same Nov 23 capacity cohort; one of the four competing first-time orders is rejected with `NO_ORDER_CAPACITY`. |
| `m-006` | `O-1005` | Accepted or rejected | Same Nov 23 capacity cohort; one of the four competing first-time orders is rejected with `NO_ORDER_CAPACITY`. |
| `m-007` | `O-1006` | Rejected | `PAST_CUTOFF`; sent at 11:30 a.m. store-local time, after the 11:00 a.m. cutoff for Nov 24. |
| `m-008` | `O-2001` | Rejected | `STORE_SHUT_OFF`, `PAST_CUTOFF`; Nov 24 shut-off overrides capacity, and it was also submitted after the local cutoff. |
| `m-009` | `O-2002` | Accepted | Sent before the local cutoff and within configured capacity. |
| `m-010` | `O-1007` | Rejected | `CARRIER_UNAVAILABLE`; PARCEL is blacked out on Nov 26. |
| `m-011` | `O-0901` | Rejected | `PAST_CUTOFF`; sent at 11:30 a.m. store-local time, after the 11:00 a.m. cutoff on Oct 30. |
| `m-012` | `O-0902` | Accepted | Sent before the local cutoff and within configured capacity. |
| `m-013` | `O-2003` | Rejected | `NO_ITEM_CAPACITY`; 12 units exceed the effective schedule's 10-item limit on Nov 30. |
| `m-014` | `O-1008` | Accepted | Black Friday override allows 5 orders and 20 items; this order is within both limits and before cutoff. |
| `m-015` | `O-9999` | Rejected | `CARRIER_UNAVAILABLE`, `NO_ORDER_CAPACITY`, `NO_ITEM_CAPACITY`; store 999 is not configured. |
| `m-016` | `O-1009` | Rejected | `PAST_CUTOFF`; sent at noon store-local time on Nov 22, after the 11:00 a.m. cutoff for Nov 23. |

## Azure architecture (reference)

```mermaid
flowchart LR
    OMS[OMS] --> Queue[Azure Service Bus queue]
    Queue --> Consumer[Azure Function consumer]
    Consumer --> SQL[(Azure SQL)]
    SQL --> Outbox[Outbox publisher Function]
    Outbox --> Events[Decision Events: Service Bus topic]
    Ops[Operations client] --> API[HTTPS Minimal API]
    API --> SQL
    Consumer --> Monitor[Application Insights / Log Analytics]
```

The queue decouples OMS delivery from processing and provides durable buffering, retries, and dead-letter handling. A Service Bus-triggered Azure Function scales consumers with message volume and keeps the worker stateless. Azure SQL provides managed relational storage, transactional capacity decisions, and operational backups. A decision-events topic lets downstream subscribers react independently. In production, persist the decision and an outbox record in the same SQL transaction, then publish the outbox event; this avoids losing an event if the consumer stops between database commit and publication. The local assignment instead uses SQLite, a hosted JSON poller, and an in-memory event bus.

## Security

The production API will use Microsoft Entra ID for authentication and authorization. The local assignment does not require authentication so it can be started and tested quickly.

| Area | Production approach |
|---|---|
| API authentication | Require Microsoft Entra access tokens issued for the Store Order Intake API. Validate issuer, audience, signature, tenant, and token lifetime. |
| API authorization | Enforce Entra app roles or scopes for operation type. For example, OMS integrations may submit orders and read accepted/rejected responses, while operations users may read capacity. |
| OMS service identity | Use a managed identity for the OMS producer or integration service. Do not embed client secrets in application settings or source control. |
| Azure Function identity | Assign a managed identity to each Function or worker component. Grant only the Service Bus, Azure SQL, Key Vault, and monitoring permissions it needs. |
| Azure Service Bus sender access | Use Azure RBAC roles such as `Azure Service Bus Data Sender`; restrict send permission to the OMS input queue or required namespace scope. |
| Azure Service Bus receiver access | Use `Azure Service Bus Data Receiver` for the intake Function and any OMS response consumer. Do not grant the broad sender role when a component only needs to receive. |
| Topic subscriptions | Create separate subscriptions for OMS response consumers or downstream systems. Apply least-privilege sender/receiver access to each subscription and use filters or separate topics when message visibility must be isolated. |
| Azure SQL access | Prefer managed identity and Microsoft Entra authentication. Grant the application identity only its required database roles rather than using a shared SQL username and password. |
| Secrets | Store configuration and certificates in Azure Key Vault. Use managed identity access policies or RBAC to restrict each workload. |
| Transport and network | Use HTTPS/TLS for API traffic and private endpoints or service endpoints where required. Disable public network access if the production deployment permits it. |
| Audit and monitoring | Log authentication failures, authorization failures, message ID, order ID, decision, and correlation ID. Never log tokens, secrets, payload credentials, or unnecessary personal data. |

### Service Bus retries and dead-letter queue

| Stage | Behavior |
|---|---|
| Temporary failure | Retry transient delivery or processing failures using exponential back-off and jitter. Use the Azure Service Bus SDK retry policy or an isolated Function retry configuration. |
| Poison message | After the configured maximum delivery or retry count, move the message to the queue or subscription dead-letter queue (DLQ). Preserve message ID, delivery count, error reason, and correlation ID for diagnosis. |
| Decision delivery | Store the decision and outbox record in the same transaction first. The outbox publisher retries event publication independently, so a temporary response-publication failure does not roll back or double-count capacity. |
| Duplicate redelivery | Service Bus at-least-once delivery may repeat messages. Use the persisted message ID and existing decision to return the original result without another commitment or event. |
| DLQ access | Restrict DLQ receive/delete permissions to authorized operators or a monitored repair process. Alert on dead-letter growth and require a replay or discard decision with an audit trail. |
| Replay | Replaying a DLQ message must be idempotent. Validate and reprocess it through the normal message-ID and version checks before publishing a new event. |

Topic subscriptions should have independent DLQs and retry policies. A failure in one OMS or downstream consumer should not block the accepted/rejected event for another subscription.

## Architecture choices and rejected alternatives

These choices are for the local assignment implementation; the Azure diagram shows the production direction.

| Choice | Why it was selected | Rejected alternative |
|---|---|---|
| Layered Domain, Application, Infrastructure, and API projects | Keeps business rules and repository contracts independent of HTTP and EF Core, and lets adapters be replaced without moving decision logic. | A single project with endpoints directly calling EF Core was rejected because it couples transport, persistence, and business rules and makes isolated unit testing harder. |
| ASP.NET Core Minimal APIs | The HTTP surface is small, and minimal endpoints provide the requested routes with less controller ceremony while supporting OpenAPI/Swagger. | MVC controllers were not selected because this assignment does not need controller-specific conventions or a larger HTTP resource model. |
| EF Core with SQLite | Provides relational persistence, migrations, and transaction support with a zero-service local setup suitable for the assignment. | Azure SQL/PostgreSQL was not used for local execution because it requires a separately managed database; SQLite is not claimed as a multi-replica production store. |
| JSON fixture source and hosted polling consumer | Makes the supplied messages reproducible locally and exercises the same intake service without requiring external infrastructure. | Azure Service Bus consumption was not wired into the assignment because it needs Azure resources and credentials; it is the production replacement shown in the diagram. |
| SQLite immediate write transaction for intake | Serializes duplicate lookup, capacity evaluation, and persistence so concurrent local consumers cannot overcommit the shared database. | Read-then-write without a transaction was rejected because concurrent requests could both observe available capacity and commit. |
| Process-local event bus with SSE | Demonstrates accepted/rejected event shapes and allows live local subscribers without a broker dependency. | Logging-only publication was rejected because downstream clients could not consume events; a durable broker/outbox is also intentionally not implemented and is the production alternative because this bus has no replay or cross-process delivery. |

### Database choice

SQLite is used locally because it is simple to run, supports EF Core migrations and transactions, and needs no external database service. Azure SQL is the stronger production choice for this workload because accepting an order and updating committed capacity are tightly coupled operations that need transaction and concurrency guarantees.

Cosmos DB could also work when the store/date capacity bucket and order decisions are partitioned and updated together. It is better suited to a larger, globally distributed design, while Azure SQL is the more direct fit for the transactional model demonstrated here.

## Non-functional requirements and performance

The sizing estimates below assume approximately 280 stores and are expressed for capacity planning. The average TPS values are spread over 24 hours, while peak TPS represents short burst or holiday load and requires queue buffering and autoscaling.

### Order intake capacity tiers

| Sizing Scenario | Orders / Store / Day | Total Daily Orders | Average TPS (24h) | Peak TPS (Burst / Holiday) | Architectural Approach |
|---|---:|---:|---:|---:|---|
| Simple / Baseline | ~100 | ~28,000 | ~0.3 TPS | 2-5 TPS | App Service or Container Apps, Function App, and Azure SQL Standard/General Purpose |
| Average / Realistic | ~200-230 | ~56,000-65,000 | ~0.7 TPS | 10-25 TPS | Multi-AZ AKS or Container Apps, Function App, Azure Service Bus queue, and Cosmos DB or Azure SQL |
| Best / Peak-Ready | ~400+ (holidays) | ~112,000+ | ~1.3 TPS | 50-150+ TPS | Active-active multi-region deployment across North Central US and East US 2, Event Hubs or Service Bus, partitioned Cosmos DB, and autoscaling |

### Azure region pairing

| Primary Region | Physical Location | Paired Region | Physical Location |
|---|---|---|---|
| East US 2 (`eastus2`) | Virginia | Central US (`centralus`) | Iowa |
| East US (`eastus`) | Virginia | West US (`westus`) | California |
| North Central US (`northcentralus`) | Illinois | South Central US (`southcentralus`) | Texas |
| West Central US (`westcentralus`) | Wyoming | West US 2 (`westus2`) | Washington |

For peak-ready deployments, select a primary and geographically separate paired region according to Azure regional availability and service support, then combine active-active stateless compute, regional data replication, service-health failover, and retry/dead-letter policies.

## Assumptions and trade-offs

- Partial acceptance is not supported: an order is accepted as a whole only when all applicable validation and capacity rules pass; otherwise it is rejected with all applicable reason codes.
- The latest accepted order version is authoritative. A message at or below that version is stale, so accepted updates supersede earlier accepted state. Rejected messages are auditable but do not advance the authoritative version, allowing a corrected message at the same version to be evaluated.
- Unknown stores are rejected with `CARRIER_UNAVAILABLE`; capacity cannot be resolved for an unconfigured store.
- Duplicate message IDs are idempotent: the stored decision is returned and no additional capacity commitment or event is produced. "Ignored" means not reprocessed, rather than silently discarded.
- `maxItems` represents total unit quantity, not distinct SKU lines.
- A store shut-off is stronger than a dated capacity override; carrier blackouts independently block shipments.
- An order is rejected if its local `sentAt` is later than pickup-window start minus the fulfillment buffer; an order exactly at cutoff is allowed. The staging deadline is separate and does not change order acceptance cutoff.
- The in-memory event channel is a local/demo output adapter: connected SSE subscribers receive accepted/rejected decisions, while disconnected subscribers miss events. Production should use durable messaging and a transactional outbox.
- SQLite is suitable for local development and a single instance, not multi-replica production. The JSON poller is a demo adapter; production should use a durable input queue and managed database.

## Build order for a time-boxed assignment

This is the order to follow if you only have about four hours. It proves the hardest business behavior early, before spending time on transport or presentation details:

1. **Models** — define the message, order, capacity, and decision contracts before their rules depend on them.
2. **Capacity resolver** — establish effective schedules, overrides, and shut-off precedence.
3. **Carrier rules** — implement store/carrier eligibility, blackout dates, local cutoff, and staging calculations.
4. **DbContext** — model persistence and indexes needed for order state and message idempotency.
5. **Decision engine** — combine capacity and carrier failures, including all applicable rejection reasons and no partial acceptance.
6. **Idempotency** — make duplicate message handling return the original decision without re-committing capacity.
7. **Version handling** — enforce latest accepted version wins and deterministic stale-message handling.
8. **Consumer** — connect message delivery to the application service and preserve per-order ordering.
9. **Concurrency** — make capacity reads and commits atomic to prevent overcommitment.
10. **Event publisher** — publish the accepted/rejected decision only after persistence, with durable outbox semantics as a production hardening step.
11. **API** — expose order intake and capacity read routes after the business behavior is usable.
12. **Integration tests** — verify the end-to-end rules, persistence, duplicate handling, and concurrency through the public surface.
13. **README** — explain how to run the solution and summarize assumptions, outcomes, architecture, and trade-offs.

This order keeps the working, tested decision path ahead of transport and presentation details. Even if time runs short, the submission still demonstrates the core business behavior clearly.

The user stories and their test coverage are included in the solution documentation. Open-ended contract and operational choices are also captured in [the Product Owner questions document](documentation/product-owner-questions.md).

## Quick summary

The local solution favors simplicity and correctness: SQLite keeps setup lightweight, EF Core transactions protect capacity updates, and the JSON consumer demonstrates deterministic duplicate, version, and concurrent intake behavior. In Azure, Service Bus, Azure Functions, Azure SQL, and an outbox can replace the local adapters without changing the core rules.
