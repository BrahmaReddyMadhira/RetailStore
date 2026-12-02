using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Application.Constants;
using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Infrastructure.Messaging;

public sealed class InMemoryOrderEventBus(ILogger<InMemoryOrderEventBus> logger) : IOrderEventPublisher, IOrderEventSubscriber
{
    private readonly object _lock = new();
    private readonly HashSet<Channel<OrderDecisionEvent>> _subscribers = [];

    public IOrderEventSubscription Subscribe()
    {
        var channel = Channel.CreateUnbounded<OrderDecisionEvent>(new UnboundedChannelOptions
        {
            AllowSynchronousContinuations = false,
            SingleReader = true,
            SingleWriter = false
        });

        lock (_lock)
        {
            _subscribers.Add(channel);
        }

        return new Subscription(this, channel);
    }

    public Task PublishAsync(OrderDecision decision, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var eventType = decision.Status switch
        {
            OrderDecisionStatus.Accepted => "OrderAccepted",
            OrderDecisionStatus.Rejected => "OrderRejected",
            _ => null
        };
        if (eventType is null)
        {
            return Task.CompletedTask;
        }

        var publishedEvent = new OrderDecisionEvent(eventType, decision);
        Channel<OrderDecisionEvent>[] subscribers;
        lock (_lock)
        {
            subscribers = _subscribers.ToArray();
        }

        foreach (var subscriber in subscribers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            subscriber.Writer.TryWrite(publishedEvent);
        }

        logger.LogInformation(OrderIntakeMessages.OrderDecisionPublishedLog,
            decision.MessageId, decision.OrderId, decision.Status, decision.Reason);
        return Task.CompletedTask;
    }

    private void RemoveSubscriber(Channel<OrderDecisionEvent> channel)
    {
        lock (_lock)
        {
            _subscribers.Remove(channel);
        }

        channel.Writer.TryComplete();
    }

    private sealed class Subscription(InMemoryOrderEventBus bus, Channel<OrderDecisionEvent> channel) : IOrderEventSubscription
    {
        private bool _disposed;

        public async IAsyncEnumerable<OrderDecisionEvent> ReadAllAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await foreach (var publishedEvent in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return publishedEvent;
            }
        }

        public ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                bus.RemoveSubscriber(channel);
            }

            return ValueTask.CompletedTask;
        }
    }
}
