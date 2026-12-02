using Microsoft.Extensions.Logging;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Application.Constants;
using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Infrastructure.Messaging;

public sealed class LoggingOrderEventPublisher(ILogger<LoggingOrderEventPublisher> logger) : IOrderEventPublisher
{
    public Task PublishAsync(OrderDecision decision, CancellationToken cancellationToken)
    {
        logger.LogInformation(OrderIntakeMessages.OrderDecisionPublishedLog,
            decision.MessageId, decision.OrderId, decision.Status, decision.Reason);
        return Task.CompletedTask;
    }
}
