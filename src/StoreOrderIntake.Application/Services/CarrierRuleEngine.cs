using System.Globalization;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Application.Constants;
using StoreOrderIntake.Domain.Configuration;
using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Application.Services;

public sealed class CarrierRuleEngine(CapacityConfiguration configuration) : ICarrierRuleEngine
{
    public string? GetRejectionReason(OrderMessage message)
    {
        var store = configuration.Stores.FirstOrDefault(x => string.Equals(x.StoreId, message.Payload.StoreId, StringComparison.OrdinalIgnoreCase));
        if (store is null)
        {
            return string.Format(CultureInfo.InvariantCulture, OrderIntakeMessages.UnknownStoreFormat, message.Payload.StoreId);
        }

        if (!store.Carriers.Contains(message.Payload.Carrier, StringComparer.OrdinalIgnoreCase))
        {
            return string.Format(CultureInfo.InvariantCulture, OrderIntakeMessages.CarrierNotEnabledForStoreFormat,
                message.Payload.Carrier, store.StoreId);
        }

        var carrier = configuration.Carriers.FirstOrDefault(x => string.Equals(x.CarrierCode, message.Payload.Carrier, StringComparison.OrdinalIgnoreCase));
        if (carrier is null)
        {
            return string.Format(CultureInfo.InvariantCulture, OrderIntakeMessages.CarrierRulesMissingFormat, message.Payload.Carrier);
        }

        if (carrier.BlackoutDates.Contains(message.Payload.ShipDate))
        {
            return string.Format(CultureInfo.InvariantCulture, OrderIntakeMessages.CarrierBlackoutFormat,
                carrier.CarrierCode, message.Payload.ShipDate);
        }

        if (carrier.FulfillmentBufferMinutes < 0 || carrier.StagingBufferMinutes < 0 || carrier.PickupWindow.End <= carrier.PickupWindow.Start)
        {
            throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture,
                OrderIntakeMessages.InvalidCarrierConfigurationFormat, carrier.CarrierCode));
        }

        var storeTimeZone = TimeZoneInfo.FindSystemTimeZoneById(store.TimeZone);
        var receivedAtLocal = TimeZoneInfo.ConvertTime(message.SentAt, storeTimeZone);
        if (DateOnly.FromDateTime(receivedAtLocal.DateTime) > message.Payload.ShipDate)
        {
            return string.Format(CultureInfo.InvariantCulture, OrderIntakeMessages.ShipDateBeforeReceivedDateFormat,
                message.Payload.ShipDate, store.StoreId);
        }

        if (DateOnly.FromDateTime(receivedAtLocal.DateTime) == message.Payload.ShipDate)
        {
            var readyAt = receivedAtLocal.TimeOfDay + TimeSpan.FromMinutes(carrier.FulfillmentBufferMinutes + carrier.StagingBufferMinutes);
            if (readyAt > carrier.PickupWindow.Start.ToTimeSpan())
            {
                return string.Format(CultureInfo.InvariantCulture, OrderIntakeMessages.PickupCutoffExceededFormat,
                    carrier.PickupWindow.Start, carrier.CarrierCode);
            }
        }

        return null;
    }
}
