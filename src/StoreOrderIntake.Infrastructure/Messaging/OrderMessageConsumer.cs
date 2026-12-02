using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Application.Constants;

namespace StoreOrderIntake.Infrastructure.Messaging;

public sealed class OrderMessageConsumer(
    IServiceScopeFactory scopeFactory,
    ILogger<OrderMessageConsumer> logger,
    TimeSpan pollInterval,
    int maximumConcurrency) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        do
        {
            await using var sourceScope = scopeFactory.CreateAsyncScope();
            var source = sourceScope.ServiceProvider.GetRequiredService<IOrderMessageSource>();
            var messages = await source.ReadAsync(stoppingToken);
            var orderGroups = messages.GroupBy(message => message.OrderId, StringComparer.OrdinalIgnoreCase);
            await Parallel.ForEachAsync(orderGroups, new ParallelOptions
            {
                CancellationToken = stoppingToken,
                MaxDegreeOfParallelism = maximumConcurrency
            }, async (orderMessages, cancellationToken) =>
            {
                await using var messageScope = scopeFactory.CreateAsyncScope();
                var intakeService = messageScope.ServiceProvider.GetRequiredService<IOrderIntakeService>();
                foreach (var message in orderMessages)
                {
                    var decision = await intakeService.ProcessAsync(message, cancellationToken);
                    logger.LogInformation(OrderIntakeMessages.OrderConsumedLog, message.MessageId, decision.Status);
                }
            });

            await Task.Delay(pollInterval, stoppingToken);
        }
        while (!stoppingToken.IsCancellationRequested);
    }
}
