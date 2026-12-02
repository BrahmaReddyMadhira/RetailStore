using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Application.Abstractions;

public interface IOrderEventSubscriber
{
    IOrderEventSubscription Subscribe();
}

public interface IOrderEventSubscription : IAsyncDisposable
{
    IAsyncEnumerable<OrderDecisionEvent> ReadAllAsync(CancellationToken cancellationToken);
}
