using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Application.Abstractions;

public interface ICarrierRuleEngine
{
    string? GetRejectionReason(OrderMessage message);
}
