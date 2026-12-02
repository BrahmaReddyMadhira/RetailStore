using System.Globalization;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Application.Constants;
using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Application.Services;

public sealed class OrderDecisionEngine(
    ICarrierRuleEngine carrierRuleEngine,
    ICapacityResolver capacityResolver) : IOrderDecisionEngine
{
    public IReadOnlyList<OrderRuleFailure> GetFailures(OrderMessage message, IReadOnlyList<StoreOrder> acceptedOrders)
    {
        var failures = carrierRuleEngine.GetFailures(message).ToList();
        var capacity = capacityResolver.Resolve(message.Payload.StoreId, message.Payload.ShipDate);
        if (!capacity.IsAvailable)
        {
            if (capacity.RejectionCode == OrderRejectionCodes.StoreShutOff)
            {
                failures.Add(new OrderRuleFailure(OrderRejectionCodes.StoreShutOff,
                    capacity.Reason ?? OrderIntakeMessages.CapacityUnavailable));
                return failures;
            }

            var unavailableReason = capacity.Reason ?? OrderIntakeMessages.CapacityUnavailable;
            failures.Add(new OrderRuleFailure(OrderRejectionCodes.NoOrderCapacity, unavailableReason));
            failures.Add(new OrderRuleFailure(OrderRejectionCodes.NoItemCapacity, unavailableReason));
            return failures;
        }

        var otherOrders = acceptedOrders.Where(order =>
            !string.Equals(order.OrderId, message.OrderId, StringComparison.OrdinalIgnoreCase));
        var orderCount = otherOrders.Count() + 1;
        var itemCount = otherOrders.Sum(order => (long)order.TotalQuantity) + message.Payload.Items.Sum(item => (long)item.Quantity);

        if (orderCount > capacity.MaxOrders)
        {
            failures.Add(new OrderRuleFailure(OrderRejectionCodes.NoOrderCapacity,
                string.Format(CultureInfo.InvariantCulture, OrderIntakeMessages.OrderCapacityReachedFormat,
                    message.Payload.StoreId, message.Payload.ShipDate)));
        }

        if (itemCount > capacity.MaxItems)
        {
            failures.Add(new OrderRuleFailure(OrderRejectionCodes.NoItemCapacity,
                string.Format(CultureInfo.InvariantCulture, OrderIntakeMessages.ItemCapacityReachedFormat,
                    message.Payload.StoreId, message.Payload.ShipDate)));
        }

        return failures;
    }
}
