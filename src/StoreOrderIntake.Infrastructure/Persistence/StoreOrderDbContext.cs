using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Infrastructure.Persistence;

public sealed class StoreOrderDbContext(DbContextOptions<StoreOrderDbContext> options) : DbContext(options)
{
    private static readonly ValueComparer<List<string>> RejectionCodesComparer = new(
        (left, right) => left!.SequenceEqual(right!),
        value => value.Aggregate(0, (hash, code) => HashCode.Combine(hash, code.GetHashCode())),
        value => value.ToList());

    public DbSet<StoreOrder> Orders => Set<StoreOrder>();
    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StoreOrder>(entity =>
        {
            entity.ToTable("Orders");
            entity.HasKey(order => order.OrderId);
            entity.Property(order => order.OrderId).HasMaxLength(100);
            entity.Property(order => order.StoreId).IsRequired().HasMaxLength(50);
            entity.Property(order => order.Carrier).IsRequired().HasMaxLength(50);
            entity.Property(order => order.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(order => order.RejectionReason).HasMaxLength(500);
            entity.Property(order => order.RejectionCodes)
                .HasConversion(codes => JsonSerializer.Serialize(codes, (JsonSerializerOptions?)null),
                    json => JsonSerializer.Deserialize<List<string>>(json, (JsonSerializerOptions?)null) ?? new List<string>())
                .HasColumnType("TEXT")
                .Metadata.SetValueComparer(RejectionCodesComparer);
            entity.Property(order => order.LastMessageId).IsRequired().HasMaxLength(100);
            entity.HasIndex(order => new { order.StoreId, order.ShipDate, order.Status });
        });

        modelBuilder.Entity<ProcessedMessage>(entity =>
        {
            entity.ToTable("ProcessedMessages");
            entity.HasKey(message => message.MessageId);
            entity.Property(message => message.MessageId).HasMaxLength(100);
            entity.Property(message => message.OrderId).IsRequired().HasMaxLength(100);
            entity.Property(message => message.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(message => message.Reason).HasMaxLength(500);
            entity.Property(message => message.RejectionCodes)
                .HasConversion(codes => JsonSerializer.Serialize(codes, (JsonSerializerOptions?)null),
                    json => JsonSerializer.Deserialize<List<string>>(json, (JsonSerializerOptions?)null) ?? new List<string>())
                .HasColumnType("TEXT")
                .Metadata.SetValueComparer(RejectionCodesComparer);
        });
    }
}
