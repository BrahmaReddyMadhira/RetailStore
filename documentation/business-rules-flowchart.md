# Order Intake Business Rules Flowchart

```mermaid
flowchart TD
	A[Receive OMS message] --> B{Message ID already processed?}
	B -- Yes --> C[Return stored decision; do not commit or publish again]
	B -- No --> D{Version at or below latest accepted order version?}
	D -- Yes --> E[Record and return stale decision]
	D -- No --> F[Initialize rejection reason list]

	F --> G[Validate configured store, carrier assignment, and blackout date; add CARRIER_UNAVAILABLE for failures]
	G --> H{Store and carrier configuration available for local-time calculation?}
	H -- Yes --> I[Calculate local cutoff and staging deadline]
	H -- No --> J[Skip cutoff calculation because required store/carrier settings are unavailable]
	I --> K{sentAt after local cutoff?}
	K -- Yes --> L[Add PAST_CUTOFF]
	K -- No --> M[Resolve capacity]
	L --> M
	J --> M

	M --> N{Store configured and capacity schedule available?}
	N -- No --> O[Add NO_ORDER_CAPACITY and NO_ITEM_CAPACITY; capacity unavailable]
	N -- Yes --> P{Shut-off exists?}
	P -- Yes --> Q[Set limits to zero; source SHUT_OFF; add STORE_SHUT_OFF]
	P -- No --> R{Date override exists?}
	R -- Yes --> S[Use override values; source OVERRIDE]
	R -- No --> T[Use latest base schedule effective on or before ship date; source BASE]

	O --> U
	Q --> U
	S --> V[Read accepted load; exclude this order's prior accepted state on update]
	T --> V
	V --> W[Check committed orders + 1 against maxOrders]
	W --> X{Order limit exceeded?}
	X -- Yes --> Y[Add NO_ORDER_CAPACITY]
	X -- No --> Z[Check committed item quantity + incoming total quantity against maxItems]
	Y --> Z
	Z --> AA{Item limit exceeded?}
	AA -- Yes --> AB[Add NO_ITEM_CAPACITY]
	AA -- No --> U
	AB --> U

	U{Any rejection reasons?}
	U -- Yes --> AC[Persist rejection decision and audit record; do not change committed load]
	U -- No --> AD[Atomically persist accepted order and decision; update committed orders and item quantity]
	AC --> AE[Publish OrderRejected with all reason codes]
	AD --> AF[Publish OrderAccepted]
	AE --> AG[Return decision]
	AF --> AG
```

## Rule notes

- Capacity is shared by all carriers for each store and ship date. `maxItems` is the sum of incoming line-item quantities, not the number of SKU lines.
- Base capacity uses the schedule with the latest `effectiveFrom` that is on or before the ship date. A date override replaces that day's base values; a shut-off takes precedence over both and sets capacity to zero.
- Cutoff is pickup-window start minus the fulfillment buffer, evaluated in the store's local time on the ship date. Use the message's `sentAt` as the evaluation time. Exactly-at-cutoff is allowed; only a later timestamp fails. Staging deadline is pickup-window start minus the staging buffer and is informational, not an acceptance rule.
- Return all applicable rejection codes: `NO_ORDER_CAPACITY`, `NO_ITEM_CAPACITY`, `CARRIER_UNAVAILABLE`, `PAST_CUTOFF`, and `STORE_SHUT_OFF`. A rejected decision never changes committed load.
- OMS delivery is at least once. Message ID idempotency returns the original decision and prevents another commitment or event. Older or equal order versions are stale relative to the latest accepted version; rejected messages do not advance that version.
- Consumers can process different order IDs concurrently. Processing and capacity commitment must be transactional so concurrent messages cannot overcommit a store/date capacity bucket.

## Assumptions to confirm with the product owner

- Is an update a replacement of the prior accepted order's full item quantity and capacity commitment? This implementation treats it as a replacement, not an additional order.
- Should a shut-off rejection also include `NO_ORDER_CAPACITY` and `NO_ITEM_CAPACITY` because the resolved limits are zero, or should `STORE_SHUT_OFF` be the capacity-specific reason? The current decision behavior reports the shut-off reason rather than both capacity-limit reasons.
- Should the staging deadline be informational only, or should late messages be rejected against a separate staging readiness rule? The current rules use only the fulfillment cutoff for acceptance.
