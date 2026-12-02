namespace StoreOrderIntake.Domain.Orders;

public sealed record OrderDecisionEvent(string EventType, OrderDecision Decision);
