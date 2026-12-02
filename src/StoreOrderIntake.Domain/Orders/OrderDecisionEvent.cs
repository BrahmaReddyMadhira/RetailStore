using System.Text.Json.Serialization;

namespace StoreOrderIntake.Domain.Orders;

public abstract record OrderDecisionEvent(
    [property: JsonPropertyName("eventType")] string EventType,
    [property: JsonPropertyName("orderId")] string OrderId);

public sealed record OrderAcceptedEvent(
    string OrderId,
    [property: JsonPropertyName("storeId")] string StoreId,
    [property: JsonPropertyName("shipDate")] DateOnly ShipDate)
    : OrderDecisionEvent("OrderAccepted", OrderId);

public sealed record OrderRejectedEvent(
    string OrderId,
    [property: JsonPropertyName("reasons")] IReadOnlyList<string> Reasons)
    : OrderDecisionEvent("OrderRejected", OrderId);
