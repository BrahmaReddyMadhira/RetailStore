using System.Text.Json.Serialization;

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
    [property: JsonPropertyName("decision")]
    [property: JsonConverter(typeof(JsonStringEnumConverter<OrderDecisionStatus>))]
    OrderDecisionStatus Status,
    string? Reason,
    [property: JsonPropertyName("reasons")]
    IReadOnlyList<string> RejectionCodes,
    int Version,
    DateTimeOffset DecidedAt);
