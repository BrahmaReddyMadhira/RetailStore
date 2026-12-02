# Store Order Intake

Store Order Intake is a .NET 10 minimal API and background consumer for checking store order messages against capacity and carrier rules. Decisions and processed message IDs are stored in SQLite.

## Layout

- `src/StoreOrderIntake.Domain`: order, decision, and configuration models.
- `src/StoreOrderIntake.Application`: service contracts and order rules.
- `src/StoreOrderIntake.Infrastructure`: SQLite/EF Core, JSON message source, background consumer, and decision publisher.
- `src/StoreOrderIntake.Api`: minimal HTTP endpoints and dependency injection.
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

The API exposes `GET /health`, `POST /orders/messages`, `GET /orders/{orderId}`, `GET /stores/{storeId}/capacity/{date}`, and `GET /events/orders`. The capacity endpoint returns a nested `capacity` object (`maxOrders`, `maxItems`), a `source` object (`type`: `BASE`, `OVERRIDE`, or `SHUT_OFF`), nested `committed` and `remaining` counts, and assigned-carrier deadlines as `cutoffLocal`, `cutoffUtc`, `stagingLocal`, and `stagingUtc`. Local deadline timestamps have no offset; UTC values end in `Z`. `/events/orders` is a Server-Sent Events stream; subscribers receive typed `OrderAccepted` payloads (`eventType`, `orderId`, `storeId`, `shipDate`) or `OrderRejected` payloads (`eventType`, `orderId`, `reasons`) after the decision is committed. A duplicate message ID returns its stored decision without publishing a second event. This in-memory channel delivers only to currently connected subscribers and does not replay or durably retain events; production should replace it with a durable broker/outbox. In Development, browse the interactive Swagger UI at `/swagger` (OpenAPI JSON at `/swagger/v1/swagger.json`). Services use the built-in `Microsoft.Extensions.Logging` pipeline and log to the configured ASP.NET Core providers. Unit and API end-to-end tests use Shouldly. The hosted consumer reads the JSON fixture at startup and polls it every 30 seconds; it processes distinct order streams concurrently (bounded by `OrderConsumer:MaxConcurrency`, default 4) while preserving arrival order within each order. SQLite intake decisions acquire an immediate write transaction before reading committed load, serializing duplicate lookup, capacity checks, and persistence. Repeated message IDs return the original persisted decision and do not create another decision record or commitment. The hosted consumer processes distinct order streams concurrently while preserving arrival order within each stream; accepted version checks prevent a late older version from overwriting newer accepted state. Set `OrderConsumer:Enabled=false` to disable polling. SQLite defaults to `data/store-orders.db`, and EF migrations run at startup. The connection string default is in `src/StoreOrderIntake.Api/appsettings.json`; use ASP.NET Core User Secrets for per-developer overrides, for example `dotnet user-secrets set "ConnectionStrings:Orders" "Data Source=store-orders.db" --project src/StoreOrderIntake.Api`. JSON paths and poll interval can also be overridden with ASP.NET Core configuration.

## Business logic

Messages with previously processed IDs are duplicates; a version less than or equal to the latest accepted order version is stale. Rejected messages are recorded for audit, but do not establish or advance an order's authoritative version; this allows a corrected event at the same version to be evaluated. Only accepted orders participate in authoritative version checks. Carrier/store eligibility, blackout dates, and the fulfillment cutoff are checked alongside both capacity dimensions so a rejection reports every applicable failure. Rejection codes are `NO_ORDER_CAPACITY`, `NO_ITEM_CAPACITY`, `CARRIER_UNAVAILABLE`, `PAST_CUTOFF`, and `STORE_SHUT_OFF`; codes are returned by the API and persisted with orders and processed-message audit records. The fulfillment cutoff is pickup-window start minus the fulfillment buffer in store-local time; the staging buffer does not move this cutoff. Capacity uses the latest effective schedule or a date override; a shut-off takes precedence over an override. Accepted orders alone consume capacity, and an update excludes the existing order from its own capacity calculation. Rejected updates are audited without replacing an earlier accepted order.

## Azure architecture (reference)

```mermaid
flowchart LR
    Producer[Order producers] --> Queue[Azure Service Bus queue]
    Queue --> Worker[Order Intake API and worker on Azure Container Apps]
    Ops[Operations client] --> API[HTTPS Minimal API]
    API --> Worker
    Worker --> Rules[Capacity configuration]
    Worker --> DB[(Managed relational database)]
    Worker --> Publisher[Decision event publisher]
    Publisher --> Topic[Service Bus topic]
    Worker --> Monitor[Application Insights / Log Analytics]
```

## Assumptions & trade-offs

- `maxItems` represents total unit quantity, not distinct SKU lines.
- A store shut-off is stronger than a dated capacity override; carrier blackouts independently block shipments.
- An order is rejected if its local `sentAt` is later than pickup-window start minus the fulfillment buffer; an order exactly at cutoff is allowed. The staging deadline is separate and does not change order acceptance cutoff.
- An update may be the first accepted event observed. Rejected events are auditable but do not advance the authoritative order version, so a corrected message at the same version can be accepted.
- The in-memory event channel is a local/demo output adapter: connected SSE subscribers receive accepted/rejected decisions, while disconnected subscribers miss events. Production should use durable messaging and a transactional outbox.
- SQLite is suitable for local development and a single instance, not multi-replica production. The JSON poller is a demo adapter; production should use a durable input queue and managed database.
