using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Application.Constants;
using StoreOrderIntake.Domain.Configuration;
using StoreOrderIntake.Infrastructure.Messaging;
using StoreOrderIntake.Infrastructure.Persistence;

namespace StoreOrderIntake.Infrastructure;

public static class InfrastructureRegistration
{
    public static IServiceCollection AddStoreOrderInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var configPath = configuration["CapacityConfigurationPath"] ?? Path.Combine(AppContext.BaseDirectory, "data", "capacity-config.json");
        var capacityConfiguration = JsonSerializer.Deserialize<CapacityConfiguration>(File.ReadAllText(configPath), new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        }) ?? throw new InvalidDataException(string.Format(CultureInfo.InvariantCulture,
            OrderIntakeMessages.EmptyCapacityConfigurationFormat, configPath));

        if (capacityConfiguration.Stores.Count == 0 || capacityConfiguration.Carriers.Count == 0)
        {
            throw new InvalidDataException(string.Format(CultureInfo.InvariantCulture,
                OrderIntakeMessages.IncompleteCapacityConfigurationFormat, configPath));
        }

        services.AddSingleton(capacityConfiguration);
        var dataDirectory = FindDataDirectory();
        var connectionString = configuration.GetConnectionString("Orders")
            ?? "Data Source=store-orders.db";
        var sqliteConnection = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connectionString);
        if (!string.IsNullOrWhiteSpace(sqliteConnection.DataSource)
            && !string.Equals(sqliteConnection.DataSource, ":memory:", StringComparison.OrdinalIgnoreCase)
            && !Path.IsPathRooted(sqliteConnection.DataSource))
        {
            sqliteConnection.DataSource = Path.GetFullPath(Path.Combine(dataDirectory, sqliteConnection.DataSource));
        }

        if (!string.Equals(sqliteConnection.DataSource, ":memory:", StringComparison.OrdinalIgnoreCase))
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(sqliteConnection.DataSource));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        services.AddDbContext<StoreOrderDbContext>(options => options.UseSqlite(sqliteConnection.ToString()));
        services.AddScoped<IOrderRepository, StoreOrderRepository>();
        services.AddSingleton<InMemoryOrderEventBus>();
        services.AddSingleton<IOrderEventPublisher>(provider => provider.GetRequiredService<InMemoryOrderEventBus>());
        services.AddSingleton<IOrderEventSubscriber>(provider => provider.GetRequiredService<InMemoryOrderEventBus>());
        services.AddSingleton<IOrderMessageSource>(_ => new JsonOrderMessageSource(
            configuration["OrderMessagesPath"] ?? Path.Combine(AppContext.BaseDirectory, "data", "order-messages.json")));
        var enabledValue = configuration["OrderConsumer:Enabled"];
        if (enabledValue is not null && !bool.TryParse(enabledValue, out _))
        {
            throw new InvalidDataException(OrderIntakeMessages.InvalidConsumerEnabled);
        }

        if (!bool.TryParse(enabledValue, out var consumerEnabled) || consumerEnabled)
        {
            if (!int.TryParse(configuration["OrderConsumer:PollSeconds"] ?? "30", out var pollSeconds) || pollSeconds <= 0)
            {
                throw new InvalidDataException(OrderIntakeMessages.InvalidConsumerPollInterval);
            }

            if (!int.TryParse(configuration["OrderConsumer:MaxConcurrency"] ?? "4", out var maximumConcurrency)
                || maximumConcurrency <= 0)
            {
                throw new InvalidDataException(OrderIntakeMessages.InvalidConsumerConcurrency);
            }

            services.AddHostedService(provider => new OrderMessageConsumer(
                provider.GetRequiredService<IServiceScopeFactory>(),
                provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<OrderMessageConsumer>>(),
                TimeSpan.FromSeconds(pollSeconds),
                maximumConcurrency));
        }

        return services;
    }

    private static string FindDataDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "StoreOrderIntake.sln")))
            {
                return Path.Combine(directory.FullName, "data");
            }
        }

        return Path.Combine(AppContext.BaseDirectory, "data");
    }
}
