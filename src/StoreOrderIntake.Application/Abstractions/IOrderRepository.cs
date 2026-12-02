using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Application.Abstractions;

public interface IOrderRepository
{
    Task<bool> IsMessageProcessedAsync(string messageId, CancellationToken cancellationToken);
    Task<StoreOrder?> GetOrderAsync(string orderId, CancellationToken cancellationToken);
    Task<IReadOnlyList<StoreOrder>> GetAcceptedOrdersAsync(string storeId, DateOnly shipDate, CancellationToken cancellationToken);
    Task SaveDecisionAsync(OrderMessage message, OrderDecision decision, StoreOrder order, bool replaceCurrentOrder, CancellationToken cancellationToken);
}
