namespace StoreOrderIntake.Domain.Orders;

public sealed class StoreOrder
{
    public required string OrderId { get; set; }
    public required string StoreId { get; set; }
    public required string Carrier { get; set; }
    public DateOnly ShipDate { get; set; }
    public int Version { get; set; }
    public int ItemCount { get; set; }
    public int TotalQuantity { get; set; }
    public OrderStatus Status { get; set; }
    public string? RejectionReason { get; set; }
    public List<string> RejectionCodes { get; set; } = [];
    public required string LastMessageId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
