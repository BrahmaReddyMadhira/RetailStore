using Microsoft.Extensions.Logging;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Infrastructure.Messaging;

public sealed class LoggingOrderEventPublisher(ILogger<LoggingOrderEventPublisher> logger) : IOrderEventPublisher
{
    public Task PublishAsync(OrderDecision decision, CancellationToken cancellationToken)
    {
        logger.LogInformation("Order decision published: {MessageId} {OrderId} {Status} {Reason}",
            decision.MessageId, decision.OrderId, decision.Status, decision.Reason);
        return Task.CompletedTask;
    }
}
