using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Application.Abstractions;

public interface IOrderDecisionEngine
{
    string? GetRejectionReason(OrderMessage message, IReadOnlyList<StoreOrder> acceptedOrders);
}
