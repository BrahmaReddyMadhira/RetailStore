namespace StoreOrderIntake.Domain.Orders;

public sealed class ProcessedMessage
{
    public required string MessageId { get; set; }
    public required string OrderId { get; set; }
    public int Version { get; set; }
    public OrderDecisionStatus Status { get; set; }
    public string? Reason { get; set; }
    public List<string> RejectionCodes { get; set; } = [];
    public DateTimeOffset DecidedAt { get; set; }
}
