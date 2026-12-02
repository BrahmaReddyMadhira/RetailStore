namespace StoreOrderIntake.Application.Abstractions;

public interface IOrderRepositoryTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}
