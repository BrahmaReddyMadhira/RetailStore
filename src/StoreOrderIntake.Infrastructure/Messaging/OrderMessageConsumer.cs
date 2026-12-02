using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Application.Constants;

namespace StoreOrderIntake.Infrastructure.Messaging;

public sealed class OrderMessageConsumer(
    IServiceScopeFactory scopeFactory,
    ILogger<OrderMessageConsumer> logger,
    TimeSpan pollInterval) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        do
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var source = scope.ServiceProvider.GetRequiredService<IOrderMessageSource>();
            var intakeService = scope.ServiceProvider.GetRequiredService<IOrderIntakeService>();
            var messages = await source.ReadAsync(stoppingToken);
            foreach (var message in messages)
            {
                var decision = await intakeService.ProcessAsync(message, stoppingToken);
                logger.LogInformation(OrderIntakeMessages.OrderConsumedLog, message.MessageId, decision.Status);
            }

            await Task.Delay(pollInterval, stoppingToken);
        }
        while (!stoppingToken.IsCancellationRequested);
    }
}
