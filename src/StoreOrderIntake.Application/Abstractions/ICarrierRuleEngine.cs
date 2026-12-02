using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Application.Abstractions;

public interface ICarrierRuleEngine
{
    IReadOnlyList<OrderRuleFailure> GetFailures(OrderMessage message);
}
