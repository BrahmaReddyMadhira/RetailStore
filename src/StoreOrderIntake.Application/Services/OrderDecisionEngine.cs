using System.Globalization;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Application.Constants;
using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Application.Services;

public sealed class OrderDecisionEngine(
    ICarrierRuleEngine carrierRuleEngine,
    ICapacityResolver capacityResolver) : IOrderDecisionEngine
{
    public string? GetRejectionReason(OrderMessage message, IReadOnlyList<StoreOrder> acceptedOrders)
    {
        var carrierReason = carrierRuleEngine.GetRejectionReason(message);
        if (carrierReason is not null)
        {
            return carrierReason;
        }

        var capacity = capacityResolver.Resolve(message.Payload.StoreId, message.Payload.ShipDate);
        if (!capacity.IsAvailable)
        {
            return capacity.Reason ?? OrderIntakeMessages.CapacityUnavailable;
        }

        var otherOrders = acceptedOrders.Where(order =>
            !string.Equals(order.OrderId, message.OrderId, StringComparison.OrdinalIgnoreCase));
        var orderCount = otherOrders.Count() + 1;
        var itemCount = otherOrders.Sum(order => (long)order.TotalQuantity) + message.Payload.Items.Sum(item => (long)item.Quantity);

        if (orderCount > capacity.MaxOrders)
        {
            return string.Format(CultureInfo.InvariantCulture, OrderIntakeMessages.OrderCapacityReachedFormat,
                message.Payload.StoreId, message.Payload.ShipDate);
        }

        if (itemCount > capacity.MaxItems)
        {
            return string.Format(CultureInfo.InvariantCulture, OrderIntakeMessages.ItemCapacityReachedFormat,
                message.Payload.StoreId, message.Payload.ShipDate);
        }

        return null;
    }
}
