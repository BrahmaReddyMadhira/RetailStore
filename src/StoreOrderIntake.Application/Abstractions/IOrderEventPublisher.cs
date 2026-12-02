using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Application.Abstractions;

public interface IOrderEventPublisher
{
    Task PublishAsync(OrderDecisionEvent publishedEvent, CancellationToken cancellationToken);
}
