namespace StoreOrderIntake.Domain.Orders;

public enum OrderDecisionStatus
{
    Accepted,
    Rejected,
    Duplicate,
    Stale
}

public sealed record OrderDecision(
    string MessageId,
    string OrderId,
    OrderDecisionStatus Status,
    string? Reason,
    int Version,
    DateTimeOffset DecidedAt);
