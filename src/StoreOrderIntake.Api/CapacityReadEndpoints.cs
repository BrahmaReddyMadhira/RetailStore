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
                return new CarrierCapacityDeadline(
                    carrier.CarrierCode,
                    ToDeadline(cutoffLocal, timeZone),
                    ToDeadline(stagingLocal, timeZone));
            }).ToArray();

            return Results.Ok(new StoreCapacityReadResponse(
                store.StoreId,
                date,
                store.TimeZone,
                capacity.Source,
                capacity.EffectiveFrom,
                capacity.Reason,
                capacity.MaxOrders,
                capacity.MaxItems,
                committedOrders,
                committedItems,
                capacity.MaxOrders - committedOrders,
                capacity.MaxItems - committedItems,
                carrierDeadlines));
        });

        return endpoints;
    }

    private static CapacityDeadline ToDeadline(DateTime localTime, TimeZoneInfo timeZone)
    {
        var unspecifiedLocalTime = DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified);
        var utcTime = TimeZoneInfo.ConvertTimeToUtc(unspecifiedLocalTime, timeZone);
        return new CapacityDeadline(unspecifiedLocalTime, new DateTimeOffset(utcTime));
    }
}

public sealed record StoreCapacityReadResponse(
    string StoreId,
    DateOnly ShipDate,
    string TimeZone,
    string CapacitySource,
    DateOnly? EffectiveFrom,
    string? CapacityReason,
    int MaxOrders,
    int MaxItems,
    int CommittedOrders,
    long CommittedItems,
    long RemainingOrders,
    long RemainingItems,
    IReadOnlyList<CarrierCapacityDeadline> Carriers);

public sealed record CarrierCapacityDeadline(
    string CarrierCode,
    CapacityDeadline Cutoff,
    CapacityDeadline StagingDeadline);

public sealed record CapacityDeadline(DateTime Local, DateTimeOffset Utc);
