# Store Order Intake

Store Order Intake is a .NET 10 minimal API and background consumer for checking store order messages against capacity and carrier rules. Decisions and processed message IDs are stored in SQLite.

## Layout

- `src/StoreOrderIntake.Domain`: order, decision, and configuration models.
- `src/StoreOrderIntake.Application`: service contracts and order rules.
- `src/StoreOrderIntake.Infrastructure`: SQLite/EF Core, JSON message source, background consumer, and decision publisher.
- `src/StoreOrderIntake.Api`: minimal HTTP endpoints and dependency injection.
- `src/StoreOrderIntake.Dashboard`: Blazor Server dashboard for committed versus configured store capacity.
- `tests/StoreOrderIntake.UnitTests`: business rule tests.
- `tests/StoreOrderIntake.IntegrationTests`: API and SQLite persistence tests.
- `data/capacity-config.json`: store schedules and carrier rules.
- `data/order-messages.json`: sample event stream.

## Run

```powershell
dotnet restore StoreOrderIntake.sln
dotnet test StoreOrderIntake.sln
dotnet run --project src/StoreOrderIntake.Api
```

In a second terminal, start the dashboard:

```powershell
dotnet run --project src/StoreOrderIntake.Dashboard
```

Production-specific settings suppress Information-level logs by setting the default logging threshold to `Warning`; warnings and errors remain enabled. This applies to application logs, ASP.NET Core, EF Core database commands, and dashboard HTTP client logs. Override `Logging:LogLevel` through deployment configuration if a production diagnostic requires a lower threshold.

Open the dashboard URL shown by the Blazor app. It defaults to calling the API at `http://localhost:5002/`; override `OrderIntakeApi:BaseUrl` in dashboard configuration when the API uses a different address. The page lets you select a configured store and ship date, and shows committed orders/items against capacity, remaining capacity, source, and refresh time.

The API exposes `GET /health`, `POST /orders/messages`, `GET /orders/{orderId}`, `GET /stores/{storeId}/capacity/{date}`, and `GET /events/orders`. The capacity endpoint returns a nested `capacity` object (`maxOrders`, `maxItems`), a `source` object (`type`: `BASE`, `OVERRIDE`, or `SHUT_OFF`), nested `committed` and `remaining` counts, and assigned-carrier deadlines as `cutoffLocal`, `cutoffUtc`, `stagingLocal`, and `stagingUtc`. Local deadline timestamps have no offset; UTC values end in `Z`. `/events/orders` is a Server-Sent Events stream; subscribers receive typed `OrderAccepted` payloads (`eventType`, `orderId`, `storeId`, `shipDate`) or `OrderRejected` payloads (`eventType`, `orderId`, `reasons`) after the decision is committed. A duplicate message ID returns its stored decision without publishing a second event. This in-memory channel delivers only to currently connected subscribers and does not replay or durably retain events; production should replace it with a durable broker/outbox. In Development, browse the interactive Swagger UI at `/swagger` (OpenAPI JSON at `/swagger/v1/swagger.json`). Services use the built-in `Microsoft.Extensions.Logging` pipeline and log to the configured ASP.NET Core providers. Unit and API end-to-end tests use Shouldly. The hosted consumer reads the JSON fixture at startup and polls it every 30 seconds; it processes distinct order streams concurrently (bounded by `OrderConsumer:MaxConcurrency`, default 4) while preserving arrival order within each order. SQLite intake decisions acquire an immediate write transaction before reading committed load, serializing duplicate lookup, capacity checks, and persistence. Repeated message IDs return the original persisted decision and do not create another decision record or commitment. The hosted consumer processes distinct order streams concurrently while preserving arrival order within each stream; accepted version checks prevent a late older version from overwriting newer accepted state. Set `OrderConsumer:Enabled=false` to disable polling. SQLite defaults to `data/store-orders.db`, and EF migrations run at startup. The connection string default is in `src/StoreOrderIntake.Api/appsettings.json`; use ASP.NET Core User Secrets for per-developer overrides, for example `dotnet user-secrets set "ConnectionStrings:Orders" "Data Source=store-orders.db" --project src/StoreOrderIntake.Api`. JSON paths and poll interval can also be overridden with ASP.NET Core configuration.

## Business logic

Messages with previously processed IDs are duplicates; a version less than or equal to the latest accepted order version is stale. Rejected messages are recorded for audit, but do not establish or advance an order's authoritative version; this allows a corrected event at the same version to be evaluated. Only accepted orders participate in authoritative version checks. Carrier/store eligibility, blackout dates, and the fulfillment cutoff are checked alongside both capacity dimensions so a rejection reports every applicable failure. Rejection codes are `NO_ORDER_CAPACITY`, `NO_ITEM_CAPACITY`, `CARRIER_UNAVAILABLE`, `PAST_CUTOFF`, and `STORE_SHUT_OFF`; codes are returned by the API and persisted with orders and processed-message audit records. The fulfillment cutoff is pickup-window start minus the fulfillment buffer in store-local time; the staging buffer does not move this cutoff. Capacity uses the latest effective schedule or a date override; a shut-off takes precedence over an override. Accepted orders alone consume capacity, and an update excludes the existing order from its own capacity calculation. Rejected updates are audited without replacing an earlier accepted order.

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

Note on Database:
chose SQL Lite locally and would use Azure SQL in production because the core domain is capacity allocation with strong consistency requirements. The critical operation is atomically accepting an order and updating committed capacity. Azure SQL provides straightforward transactional guarantees and optimistic concurrency controls. Cosmos DB could work, especially if capacity buckets and orders were colocated in the same logical partition and updated through TransactionalBatch operations,
## Non Functional Requirements or Performance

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

## Assumptions & trade-offs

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

build in this order to prove the hardest business behavior early and leave time for integration verification and documentation:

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


This order prioritizes a working, tested decision path before transport and deployment details. At each stage, keep a small testable vertical slice so if time expires the submission still demonstrates correct core business behavior.

Additionally the solution is validated against all the user stories. User stories document is also in the solution.
