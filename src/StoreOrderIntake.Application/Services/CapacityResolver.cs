using System.Globalization;
using Microsoft.Extensions.Logging;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Application.Constants;
using StoreOrderIntake.Domain.Configuration;
using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Application.Services;

public sealed class CapacityResolver(
    CapacityConfiguration configuration,
    ILogger<CapacityResolver> logger) : ICapacityResolver
{
    public CapacityLimit Resolve(string storeId, DateOnly shipDate)
    {
        var store = FindStore(storeId);
        if (store is null)
        {
            logger.LogWarning(OrderIntakeMessages.CapacityLookupUnknownStoreLog, storeId, shipDate);
            return Unavailable(string.Format(CultureInfo.InvariantCulture, OrderIntakeMessages.UnknownStoreFormat, storeId));
        }

        var shutOff = ResolveShutOff(store, shipDate);
        if (shutOff is not null)
        {
            return shutOff;
        }

        var capacityOverride = ResolveOverride(store, shipDate);
        if (capacityOverride is not null)
        {
            return capacityOverride;
        }

        return ResolveScheduledCapacity(store, shipDate);
    }

    private StoreCapacityConfiguration? FindStore(string storeId) =>
        configuration.Stores.FirstOrDefault(store =>
            string.Equals(store.StoreId, storeId, StringComparison.OrdinalIgnoreCase));

    private CapacityLimit? ResolveShutOff(StoreCapacityConfiguration store, DateOnly shipDate)
    {
        var shutOff = store.ShutOffs.FirstOrDefault(item => item.Date == shipDate);
        if (shutOff is null)
        {
            return null;
        }

        var reason = string.Format(CultureInfo.InvariantCulture, OrderIntakeMessages.StoreShutOffFormat, shipDate, shutOff.Reason);
        logger.LogWarning(OrderIntakeMessages.CapacityUnavailableLog, store.StoreId, shipDate, shutOff.Reason);
        return Unavailable(reason, OrderRejectionCodes.StoreShutOff);
    }

    private CapacityLimit? ResolveOverride(StoreCapacityConfiguration store, DateOnly shipDate)
    {
        var capacityOverride = store.Overrides.FirstOrDefault(item => item.Date == shipDate);
        if (capacityOverride is null)
        {
            return null;
        }

        ValidateCapacity(store.StoreId, shipDate, capacityOverride.MaxOrders, capacityOverride.MaxItems);
        logger.LogInformation(OrderIntakeMessages.CapacityOverrideUsedLog,
            store.StoreId, shipDate, capacityOverride.MaxOrders, capacityOverride.MaxItems, capacityOverride.Reason);
        return Available(capacityOverride.MaxOrders, capacityOverride.MaxItems, "override", reason: capacityOverride.Reason);
    }

    private CapacityLimit ResolveScheduledCapacity(StoreCapacityConfiguration store, DateOnly shipDate)
    {
        var schedule = store.BaseSchedules
            .Where(item => item.EffectiveFrom <= shipDate)
            .OrderByDescending(item => item.EffectiveFrom)
            .FirstOrDefault();
        if (schedule is null || !schedule.Days.TryGetValue(shipDate.DayOfWeek, out var dailyCapacity))
        {
            var reason = string.Format(CultureInfo.InvariantCulture, OrderIntakeMessages.NoCapacityScheduleFormat, shipDate);
            logger.LogWarning(OrderIntakeMessages.CapacityScheduleMissingLog, store.StoreId, shipDate);
            return Unavailable(reason);
        }

        ValidateCapacity(store.StoreId, shipDate, dailyCapacity.MaxOrders, dailyCapacity.MaxItems);
        logger.LogDebug(OrderIntakeMessages.CapacityScheduleUsedLog,
            schedule.EffectiveFrom, store.StoreId, shipDate, dailyCapacity.MaxOrders, dailyCapacity.MaxItems);
        return Available(dailyCapacity.MaxOrders, dailyCapacity.MaxItems, "base", schedule.EffectiveFrom);
    }

    private static void ValidateCapacity(string storeId, DateOnly shipDate, int maxOrders, int maxItems)
    {
        if (maxOrders < 0 || maxItems < 0)
        {
            throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture,
                OrderIntakeMessages.InvalidCapacityFormat, storeId, shipDate));
        }
    }

    private static CapacityLimit Available(
        int maxOrders,
        int maxItems,
        string source,
        DateOnly? effectiveFrom = null,
        string? reason = null) =>
        new(true, maxOrders, maxItems, reason, Source: source, EffectiveFrom: effectiveFrom);

    private static CapacityLimit Unavailable(string reason, string? rejectionCode = null) =>
        new(false, 0, 0, reason, rejectionCode, rejectionCode == OrderRejectionCodes.StoreShutOff ? "shut-off" : "unavailable");
}
