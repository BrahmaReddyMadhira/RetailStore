using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Application.Abstractions;

public interface IOrderMessageSource
{
    Task<IReadOnlyList<OrderMessage>> ReadAsync(CancellationToken cancellationToken);
}
