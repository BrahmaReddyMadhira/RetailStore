using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Domain.Configuration;

namespace StoreOrderIntake.Api;

public static class CapacityReadEndpoints
{
    public static IEndpointRouteBuilder MapCapacityReadEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/stores/{storeId}/capacity/{date}", async (
            string storeId,
            DateOnly date,
            CapacityConfiguration configuration,
            ICapacityResolver capacityResolver,
            IOrderRepository repository,
            CancellationToken cancellationToken) =>
        {
            var store = configuration.Stores.FirstOrDefault(item =>
                string.Equals(item.StoreId, storeId, StringComparison.OrdinalIgnoreCase));
            if (store is null)
            {
                return Results.NotFound();
            }

            var capacity = capacityResolver.Resolve(storeId, date);
            var acceptedOrders = await repository.GetAcceptedOrdersAsync(storeId, date, cancellationToken);
            var committedOrders = acceptedOrders.Count;
            var committedItems = acceptedOrders.Sum(order => (long)order.TotalQuantity);
            var timeZone = TimeZoneInfo.FindSystemTimeZoneById(store.TimeZone);
            var carrierDeadlines = store.Carriers.Select(carrierCode =>
            {
                var carrier = configuration.Carriers.FirstOrDefault(item =>
                    string.Equals(item.CarrierCode, carrierCode, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"Carrier '{carrierCode}' assigned to store '{store.StoreId}' has no carrier configuration.");

                var cutoffLocal = date.ToDateTime(carrier.PickupWindow.Start)
                    .AddMinutes(-carrier.FulfillmentBufferMinutes);
                var stagingLocal = date.ToDateTime(carrier.PickupWindow.Start)
                    .AddMinutes(-carrier.StagingBufferMinutes);
                var cutoff = ToDeadline(cutoffLocal, timeZone);
                var staging = ToDeadline(stagingLocal, timeZone);
                return new CarrierCapacityDeadline(
                    carrier.CarrierCode,
                    cutoff.Local,
                    cutoff.Utc,
                    staging.Local,
                    staging.Utc);
            }).ToArray();

            return Results.Ok(new StoreCapacityReadResponse(
                store.StoreId,
                date,
                store.TimeZone,
                new ResolvedCapacity(capacity.MaxOrders, capacity.MaxItems),
                new CapacitySource(ToSourceType(capacity.Source), capacity.EffectiveFrom, capacity.Reason),
                new CapacityLoad(committedOrders, committedItems),
                new CapacityLoad(capacity.MaxOrders - committedOrders, capacity.MaxItems - committedItems),
                carrierDeadlines));
        });

        return endpoints;
    }

    private static string ToSourceType(string source) => source switch
    {
        "base" => "BASE",
        "override" => "OVERRIDE",
        "shut-off" => "SHUT_OFF",
        _ => "UNAVAILABLE"
    };

    private static CarrierDeadline ToDeadline(DateTime localTime, TimeZoneInfo timeZone)
    {
        var unspecifiedLocalTime = DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified);
        var utcTime = TimeZoneInfo.ConvertTimeToUtc(unspecifiedLocalTime, timeZone);
        return new CarrierDeadline(unspecifiedLocalTime, utcTime);
    }
}

public sealed record StoreCapacityReadResponse(
    string StoreId,
    DateOnly Date,
    string TimeZone,
    ResolvedCapacity Capacity,
    CapacitySource Source,
    CapacityLoad Committed,
    CapacityLoad Remaining,
    IReadOnlyList<CarrierCapacityDeadline> Carriers);

public sealed record ResolvedCapacity(int MaxOrders, int MaxItems);

public sealed record CapacitySource(string Type, DateOnly? EffectiveFrom, string? Reason);

public sealed record CapacityLoad(int Orders, long Items);

public sealed record CarrierCapacityDeadline(
    string Carrier,
    DateTime CutoffLocal,
    DateTime CutoffUtc,
    DateTime StagingLocal,
    DateTime StagingUtc);

public sealed record CarrierDeadline(DateTime Local, DateTime Utc);
