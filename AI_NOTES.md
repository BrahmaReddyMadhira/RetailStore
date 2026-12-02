# AI implementation notes

## Scope

The layered .NET solution uses the supplied capacity and message fixtures. The message sample includes duplicate delivery, an update received before its create event, capacity constraints, a store shut-off, carrier blackout, unsupported store, and carrier eligibility rules.

## Decisions

- Processed message records are separate from current order state so duplicate detection survives restarts and stale/rejected events remain auditable.
- Capacity counts accepted orders and total item quantities; an order update excludes its current accepted state.
- A store shut-off takes precedence over a dated capacity override.
- Rejected updates do not replace an earlier accepted order.

## Trade-offs

The JSON poller and logging publisher are local adapters. Persistence and event publication do not share an outbox transaction. SQLite and the supplied fixtures target local development and a single instance; production should replace adapters behind the interfaces with durable messaging and managed storage.
