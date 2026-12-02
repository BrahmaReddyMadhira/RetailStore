namespace StoreOrderIntake.Dashboard.Models;

public sealed record StoreCapacityResponse(
    string StoreId,
    DateOnly Date,
    string TimeZone,
    CapacityValues Capacity,
    CapacitySourceInfo Source,
    CapacityLoad Committed,
    CapacityLoad Remaining);

public sealed record CapacityValues(int MaxOrders, int MaxItems);

public sealed record CapacitySourceInfo(string Type, DateOnly? EffectiveFrom, string? Reason);

public sealed record CapacityLoad(int Orders, long Items);
