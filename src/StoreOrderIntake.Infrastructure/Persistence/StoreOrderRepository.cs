using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Infrastructure.Persistence;

public sealed class StoreOrderRepository(StoreOrderDbContext dbContext) : IOrderRepository
{
    public async Task<IOrderRepositoryTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        await dbContext.Database.OpenConnectionAsync(cancellationToken);
        var connection = (SqliteConnection)dbContext.Database.GetDbConnection();
        SqliteTransaction? sqliteTransaction = null;
        try
        {
            sqliteTransaction = connection.BeginTransaction(deferred: false);
            var efTransaction = await dbContext.Database.UseTransactionAsync(sqliteTransaction, cancellationToken)
                ?? throw new InvalidOperationException("EF Core did not enlist in the SQLite intake transaction.");
            return new RepositoryTransaction(dbContext, sqliteTransaction, efTransaction);
        }
        catch
        {
            if (sqliteTransaction is not null)
            {
                await sqliteTransaction.DisposeAsync();
            }

            await dbContext.Database.CloseConnectionAsync();
            throw;
        }
    }

    public Task<ProcessedMessage?> GetProcessedMessageAsync(string messageId, CancellationToken cancellationToken) =>
        dbContext.ProcessedMessages.AsNoTracking()
            .FirstOrDefaultAsync(message => message.MessageId == messageId, cancellationToken);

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
        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Order decisions must be saved inside an intake transaction.");
        }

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
            RejectionCodes = decision.RejectionCodes.ToList(),
            DecidedAt = decision.DecidedAt
        });

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private sealed class RepositoryTransaction(
        StoreOrderDbContext dbContext,
        SqliteTransaction sqliteTransaction,
        IDbContextTransaction efTransaction) : IOrderRepositoryTransaction
    {
        private bool _disposed;

        public Task CommitAsync(CancellationToken cancellationToken) => efTransaction.CommitAsync(cancellationToken);

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            await efTransaction.DisposeAsync();
            await sqliteTransaction.DisposeAsync();
            await dbContext.Database.CloseConnectionAsync();
        }
    }
}
