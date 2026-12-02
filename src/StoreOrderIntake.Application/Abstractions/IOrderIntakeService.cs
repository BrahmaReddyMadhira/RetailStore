using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Application.Abstractions;

public interface IOrderIntakeService
{
    Task<OrderDecision> ProcessAsync(OrderMessage message, CancellationToken cancellationToken = default);
}
