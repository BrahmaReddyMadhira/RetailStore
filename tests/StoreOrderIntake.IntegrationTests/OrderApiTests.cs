using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Domain.Orders;
using StoreOrderIntake.Infrastructure.Persistence;

namespace StoreOrderIntake.IntegrationTests;

public sealed class OrderApiTests : IClassFixture<OrderApiFactory>
{
    private readonly HttpClient _client;

    public OrderApiTests(OrderApiFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task PostOrderMessage_PersistsDecisionAndCanBeReadBack()
    {
        var message = new OrderMessage(
            "integration-001", "OrderCreated", "OI-100", 1,
            DateTimeOffset.Parse("2026-11-22T14:00:00Z"),
            new OrderPayload("101", "PARCEL", new DateOnly(2026, 11, 23), [new OrderItem("SKU-1", 2)]));

        var response = await _client.PostAsJsonAsync("/orders/messages", message);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var decision = await response.Content.ReadFromJsonAsync<OrderDecision>();
        Assert.Equal(OrderDecisionStatus.Accepted, decision?.Status);

        var persistedOrder = await _client.GetFromJsonAsync<StoreOrder>("/orders/OI-100");
        Assert.Equal(2, persistedOrder?.TotalQuantity);

        var duplicateResponse = await _client.PostAsJsonAsync("/orders/messages", message);
        Assert.Equal(HttpStatusCode.OK, duplicateResponse.StatusCode);
        var duplicateDecision = await duplicateResponse.Content.ReadFromJsonAsync<OrderDecision>();
        Assert.Equal(OrderDecisionStatus.Duplicate, duplicateDecision?.Status);

        var staleMessage = message with { MessageId = "integration-stale", Version = 1 };
        var staleResponse = await _client.PostAsJsonAsync("/orders/messages", staleMessage);
        Assert.Equal(HttpStatusCode.OK, staleResponse.StatusCode);
        var staleDecision = await staleResponse.Content.ReadFromJsonAsync<OrderDecision>();
        Assert.Equal(OrderDecisionStatus.Stale, staleDecision?.Status);

        var swaggerUiResponse = await _client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, swaggerUiResponse.StatusCode);
        var swaggerDocumentResponse = await _client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, swaggerDocumentResponse.StatusCode);
        Assert.Contains("/orders/messages", await swaggerDocumentResponse.Content.ReadAsStringAsync());
    }
}

public sealed class EmptyOrderMessageSource : IOrderMessageSource
{
    public Task<IReadOnlyList<OrderMessage>> ReadAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<OrderMessage>>([]);
}

public sealed class OrderApiFactory : WebApplicationFactory<Program>
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"StoreOrderIntakeTests-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<StoreOrderDbContext>>();
            services.AddDbContext<StoreOrderDbContext>(options => options.UseSqlite($"Data Source={_databasePath};Pooling=False"));
            services.RemoveAll<IOrderMessageSource>();
            services.AddSingleton<IOrderMessageSource, EmptyOrderMessageSource>();
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(_databasePath))
            {
                File.Delete(_databasePath);
            }
        }
    }
}
