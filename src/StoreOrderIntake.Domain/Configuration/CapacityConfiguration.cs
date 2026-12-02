namespace StoreOrderIntake.Domain.Configuration;

public sealed class CapacityConfiguration
{
    public List<StoreCapacityConfiguration> Stores { get; init; } = [];
    public List<CarrierConfiguration> Carriers { get; init; } = [];
}

public sealed class StoreCapacityConfiguration
{
    public required string StoreId { get; init; }
    public required string TimeZone { get; init; }
    public List<string> Carriers { get; init; } = [];
    public List<BaseSchedule> BaseSchedules { get; init; } = [];
    public List<CapacityOverride> Overrides { get; init; } = [];
    public List<CapacityShutOff> ShutOffs { get; init; } = [];
}

public sealed class BaseSchedule
{
    public DateOnly EffectiveFrom { get; init; }
    public Dictionary<DayOfWeek, DailyCapacity> Days { get; init; } = [];
}

public sealed class DailyCapacity
{
    public int MaxOrders { get; init; }
    public int MaxItems { get; init; }
}

public sealed class CapacityOverride
{
    public DateOnly Date { get; init; }
    public int MaxOrders { get; init; }
    public int MaxItems { get; init; }
    public required string Reason { get; init; }
}

public sealed class CapacityShutOff
{
    public DateOnly Date { get; init; }
    public required string Reason { get; init; }
}

public sealed class CarrierConfiguration
{
    public required string CarrierCode { get; init; }
    public required PickupWindow PickupWindow { get; init; }
    public int FulfillmentBufferMinutes { get; init; }
    public int StagingBufferMinutes { get; init; }
    public List<DateOnly> BlackoutDates { get; init; } = [];
}

public sealed class PickupWindow
{
    public TimeOnly Start { get; init; }
    public TimeOnly End { get; init; }
}

public sealed record CapacityLimit(
    bool IsAvailable,
    int MaxOrders,
    int MaxItems,
    string? Reason,
    string? RejectionCode = null,
    string Source = "unavailable",
    DateOnly? EffectiveFrom = null);
