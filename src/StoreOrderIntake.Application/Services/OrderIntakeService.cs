using System.Globalization;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Application.Constants;
using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Application.Services;

public sealed class OrderIntakeService(
    IOrderRepository repository,
    IOrderDecisionEngine decisionEngine,
    IOrderEventPublisher eventPublisher,
    TimeProvider timeProvider) : IOrderIntakeService
{
    public async Task<OrderDecision> ProcessAsync(OrderMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        var now = timeProvider.GetUtcNow();
        if (string.IsNullOrWhiteSpace(message.MessageId) || string.IsNullOrWhiteSpace(message.OrderId))
        {
            return new OrderDecision(message.MessageId ?? string.Empty, message.OrderId ?? string.Empty, OrderDecisionStatus.Rejected,
                OrderIntakeMessages.MessageIdentityRequired, [], message.Version, now);
        }

        await using var transaction = await repository.BeginTransactionAsync(cancellationToken);
        var processedMessage = await repository.GetProcessedMessageAsync(message.MessageId, cancellationToken);
        if (processedMessage is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return new OrderDecision(
                processedMessage.MessageId,
                processedMessage.OrderId,
                processedMessage.Status,
                processedMessage.Reason,
                processedMessage.RejectionCodes,
                processedMessage.Version,
                processedMessage.DecidedAt);
        }

        var current = await repository.GetOrderAsync(message.OrderId, cancellationToken);
        var status = OrderDecisionStatus.Rejected;
        var reason = Validate(message);
        var rejectionCodes = new List<string>();
        if (reason is null && current is { Status: OrderStatus.Accepted } && message.Version <= current.Version)
        {
            status = OrderDecisionStatus.Stale;
            reason = string.Format(CultureInfo.InvariantCulture, OrderIntakeMessages.StaleOrderVersionFormat,
                message.Version, current.Version);
        }

        if (reason is null)
        {
            var acceptedOrders = await repository.GetAcceptedOrdersAsync(message.Payload.StoreId, message.Payload.ShipDate, cancellationToken);
            var failures = decisionEngine.GetFailures(message, acceptedOrders);
            rejectionCodes = failures.Select(failure => failure.Code).Distinct(StringComparer.Ordinal).ToList();
            reason = failures.Count == 0 ? null : string.Join("; ", failures.Select(failure => failure.Reason));
        }

        if (reason is null)
        {
            status = OrderDecisionStatus.Accepted;
        }

        var decision = new OrderDecision(message.MessageId, message.OrderId, status, reason, rejectionCodes, message.Version, now);
        var updateCurrentOrder = status == OrderDecisionStatus.Accepted || current is null;
        var payload = message.Payload;
        var items = payload?.Items;
        var totalQuantity = items?.Where(item => item is not null).Sum(item => (long)item!.Quantity) ?? 0;
        var order = new StoreOrder
        {
            OrderId = message.OrderId,
            StoreId = payload?.StoreId ?? string.Empty,
            Carrier = payload?.Carrier ?? string.Empty,
            ShipDate = payload?.ShipDate ?? default,
            Version = message.Version,
            ItemCount = items?.Count ?? 0,
            TotalQuantity = totalQuantity <= int.MaxValue ? (int)totalQuantity : 0,
            Status = status == OrderDecisionStatus.Accepted ? OrderStatus.Accepted : OrderStatus.Rejected,
            RejectionReason = reason,
            RejectionCodes = rejectionCodes,
            LastMessageId = message.MessageId,
            UpdatedAt = now
        };

        await repository.SaveDecisionAsync(message, decision, order, updateCurrentOrder, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (status == OrderDecisionStatus.Accepted)
        {
            await eventPublisher.PublishAsync(
                new OrderAcceptedEvent(message.OrderId, message.Payload!.StoreId, message.Payload.ShipDate), cancellationToken);
        }
        else if (status == OrderDecisionStatus.Rejected)
        {
            await eventPublisher.PublishAsync(
                new OrderRejectedEvent(message.OrderId, rejectionCodes), cancellationToken);
        }

        return decision;
    }

    private static string? Validate(OrderMessage message)
    {
        if (string.IsNullOrWhiteSpace(message.MessageId) || string.IsNullOrWhiteSpace(message.OrderId))
        {
            return OrderIntakeMessages.MessageIdentityRequired;
        }

        if (message.Version <= 0)
        {
            return OrderIntakeMessages.InvalidOrderVersion;
        }

        if (message.Type is not ("OrderCreated" or "OrderUpdated"))
        {
            return string.Format(CultureInfo.InvariantCulture, OrderIntakeMessages.UnsupportedOrderMessageTypeFormat, message.Type);
        }

        if (message.Payload is null || string.IsNullOrWhiteSpace(message.Payload.StoreId) || string.IsNullOrWhiteSpace(message.Payload.Carrier))
        {
            return OrderIntakeMessages.StoreCarrierAndPayloadRequired;
        }

        if (message.Payload.Items is null || message.Payload.Items.Count == 0)
        {
            return OrderIntakeMessages.AtLeastOneOrderItemRequired;
        }

        if (message.Payload.Items.Any(item => item is null || string.IsNullOrWhiteSpace(item.Sku) || item.Quantity <= 0))
        {
            return OrderIntakeMessages.InvalidOrderItem;
        }

        if (message.Payload.Items.Sum(item => (long)item.Quantity) > int.MaxValue)
        {
            return OrderIntakeMessages.TotalOrderQuantityExceeded;
        }

        return null;
    }
}
