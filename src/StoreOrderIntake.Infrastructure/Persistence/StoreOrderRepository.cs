using Microsoft.EntityFrameworkCore;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Infrastructure.Persistence;

public sealed class StoreOrderRepository(StoreOrderDbContext dbContext) : IOrderRepository
{
    public Task<bool> IsMessageProcessedAsync(string messageId, CancellationToken cancellationToken) =>
        dbContext.ProcessedMessages.AnyAsync(message => message.MessageId == messageId, cancellationToken);

    public Task<StoreOrder?> GetOrderAsync(string orderId, CancellationToken cancellationToken) =>
        dbContext.Orders.AsNoTracking().FirstOrDefaultAsync(order => order.OrderId == orderId, cancellationToken);

    public async Task<IReadOnlyList<StoreOrder>> GetAcceptedOrdersAsync(string storeId, DateOnly shipDate, CancellationToken cancellationToken) =>
        await dbContext.Orders.AsNoTracking()
            .Where(order => order.StoreId == storeId && order.ShipDate == shipDate && order.Status == OrderStatus.Accepted)
            .ToListAsync(cancellationToken);

    public async Task SaveDecisionAsync(
        OrderMessage message,
        OrderDecision decision,
        StoreOrder order,
        bool replaceCurrentOrder,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        if (replaceCurrentOrder)
        {
            var current = await dbContext.Orders.FindAsync([order.OrderId], cancellationToken);
            if (current is null)
            {
                dbContext.Orders.Add(order);
            }
            else
            {
                dbContext.Entry(current).CurrentValues.SetValues(order);
            }
        }

        dbContext.ProcessedMessages.Add(new ProcessedMessage
        {
            MessageId = decision.MessageId,
            OrderId = decision.OrderId,
            Version = decision.Version,
            Status = decision.Status,
            Reason = decision.Reason,
            DecidedAt = decision.DecidedAt
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
