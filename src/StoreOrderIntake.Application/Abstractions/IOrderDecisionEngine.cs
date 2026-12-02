using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Application.Abstractions;

public interface IOrderDecisionEngine
{
    IReadOnlyList<OrderRuleFailure> GetFailures(OrderMessage message, IReadOnlyList<StoreOrder> acceptedOrders);
}
