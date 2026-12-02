using System.Text.Json.Serialization;

namespace StoreOrderIntake.Domain.Orders;

public sealed record OrderMessage(
    string MessageId,
    string Type,
    string OrderId,
    int Version,
    DateTimeOffset SentAt,
    OrderPayload Payload);

public sealed record OrderPayload(
    string StoreId,
    string Carrier,
    DateOnly ShipDate,
    IReadOnlyList<OrderItem> Items);

public sealed record OrderItem(string Sku, [property: JsonPropertyName("qty")] int Quantity);
