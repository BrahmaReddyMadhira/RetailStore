using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;
using StoreOrderIntake.Api;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Domain.Orders;
using StoreOrderIntake.Infrastructure.Persistence;

namespace StoreOrderIntake.IntegrationTests;

public sealed class OrderApiTests : IClassFixture<OrderApiFactory>
{
    private readonly HttpClient _client;
    private readonly OrderApiFactory _factory;

    public OrderApiTests(OrderApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task PostOrderMessage_PersistsDecisionAndCanBeReadBack()
    {
        var message = new OrderMessage(
            "integration-001", "OrderCreated", "OI-100", 1,
            DateTimeOffset.Parse("2026-11-22T14:00:00Z"),
            new OrderPayload("101", "PARCEL", new DateOnly(2026, 11, 23), [new OrderItem("SKU-1", 2)]));

        var response = await _client.PostAsJsonAsync("/orders/messages", message);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var decision = await response.Content.ReadFromJsonAsync<OrderDecision>();
        decision.ShouldNotBeNull();
        decision.Status.ShouldBe(OrderDecisionStatus.Accepted);

        var persistedOrder = await _client.GetFromJsonAsync<StoreOrder>("/orders/OI-100");
        persistedOrder.ShouldNotBeNull();
        persistedOrder.TotalQuantity.ShouldBe(2);

        var duplicateResponse = await _client.PostAsJsonAsync("/orders/messages", message);
        duplicateResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var duplicateDecision = await duplicateResponse.Content.ReadFromJsonAsync<OrderDecision>();
        duplicateDecision.ShouldNotBeNull();
        duplicateDecision.Status.ShouldBe(OrderDecisionStatus.Duplicate);

        var staleMessage = message with { MessageId = "integration-stale", Version = 1 };
        var staleResponse = await _client.PostAsJsonAsync("/orders/messages", staleMessage);
        staleResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var staleDecision = await staleResponse.Content.ReadFromJsonAsync<OrderDecision>();
        staleDecision.ShouldNotBeNull();
        staleDecision.Status.ShouldBe(OrderDecisionStatus.Stale);

        var swaggerUiResponse = await _client.GetAsync("/swagger/index.html");
        swaggerUiResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var swaggerDocumentResponse = await _client.GetAsync("/swagger/v1/swagger.json");
        swaggerDocumentResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var swaggerDocument = await swaggerDocumentResponse.Content.ReadAsStringAsync();
        swaggerDocument.ShouldContain("/orders/messages");
        swaggerDocument.ShouldContain("/stores/{storeId}/capacity/{date}");
    }

    [Fact]
    public async Task GetStoreCapacity_ReturnsResolvedCapacityLoadAndCarrierDeadlines()
    {
        var shipDate = new DateOnly(2026, 12, 10);
        var message = new OrderMessage(
            $"capacity-read-{Guid.NewGuid():N}", "OrderCreated", $"CAPACITY-READ-{Guid.NewGuid():N}", 1,
            DateTimeOffset.Parse("2026-12-09T14:00:00Z"),
            new OrderPayload("245", "PARCEL", shipDate, [new OrderItem("SKU-1", 2)]));
        var intakeResponse = await _client.PostAsJsonAsync("/orders/messages", message);
        intakeResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted);

        var response = await _client.GetAsync($"/stores/245/capacity/{shipDate:yyyy-MM-dd}");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var capacity = await response.Content.ReadFromJsonAsync<StoreCapacityReadResponse>();

        capacity.ShouldNotBeNull();
        capacity.CapacitySource.ShouldBe("base");
        capacity.EffectiveFrom.ShouldBe(new DateOnly(2026, 11, 30));
        capacity.MaxOrders.ShouldBe(4);
        capacity.MaxItems.ShouldBe(10);
        capacity.CommittedOrders.ShouldBe(1);
        capacity.CommittedItems.ShouldBe(2);
        capacity.RemainingOrders.ShouldBe(3);
        capacity.RemainingItems.ShouldBe(8);
        capacity.Carriers.Count.ShouldBe(1);
        var parcel = capacity.Carriers.Single();
        parcel.CarrierCode.ShouldBe("PARCEL");
        parcel.Cutoff.Local.ShouldBe(new DateTime(2026, 12, 10, 11, 0, 0));
        parcel.Cutoff.Utc.ShouldBe(DateTimeOffset.Parse("2026-12-10T17:00:00Z"));
        parcel.StagingDeadline.Local.ShouldBe(new DateTime(2026, 12, 10, 11, 30, 0));
        parcel.StagingDeadline.Utc.ShouldBe(DateTimeOffset.Parse("2026-12-10T17:30:00Z"));
    }

    [Fact]
    public async Task GetStoreCapacity_ReturnsOverrideShutOffAndUnknownStoreResponses()
    {
        var overrideResponse = await _client.GetFromJsonAsync<StoreCapacityReadResponse>("/stores/101/capacity/2026-11-27");
        overrideResponse.ShouldNotBeNull();
        overrideResponse.CapacitySource.ShouldBe("override");
        overrideResponse.MaxOrders.ShouldBe(5);
        overrideResponse.CapacityReason.ShouldBe("Black Friday staffing");

        var shutOffResponse = await _client.GetFromJsonAsync<StoreCapacityReadResponse>("/stores/245/capacity/2026-11-24");
        shutOffResponse.ShouldNotBeNull();
        shutOffResponse.CapacitySource.ShouldBe("shut-off");
        shutOffResponse.MaxOrders.ShouldBe(0);
        shutOffResponse.MaxItems.ShouldBe(0);

        var unknownStore = await _client.GetAsync("/stores/unknown/capacity/2026-11-27");
        unknownStore.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ConcurrentOrderSubmissions_DoNotExceedStoreCapacity()
    {
        var messages = Enumerable.Range(1, 12)
            .Select(index => new OrderMessage(
                $"concurrent-message-{Guid.NewGuid():N}", "OrderCreated", $"CONCURRENT-{Guid.NewGuid():N}-{index}", 1,
                DateTimeOffset.Parse("2026-12-07T14:00:00Z"),
                new OrderPayload("245", "PARCEL", new DateOnly(2026, 12, 8), [new OrderItem("SKU-1", 1)])))
            .ToArray();

        var responses = await Task.WhenAll(messages.Select(message => _client.PostAsJsonAsync("/orders/messages", message)));
        var decisions = await Task.WhenAll(responses.Select(response => response.Content.ReadFromJsonAsync<OrderDecision>()));

        responses.Count(response => response.StatusCode == HttpStatusCode.Accepted).ShouldBe(4);
        responses.Count(response => response.StatusCode == HttpStatusCode.UnprocessableEntity).ShouldBe(8);
        decisions.Count(decision => decision?.Status == OrderDecisionStatus.Accepted).ShouldBe(4);
        decisions.Count(decision => decision?.Status == OrderDecisionStatus.Rejected).ShouldBe(8);
    }

    [Fact]
    public async Task PostingOrders_EnforcesCapacityAndPersistsAcceptedAndRejectedStates()
    {
        var orderIds = Enumerable.Range(1, 4)
            .Select(index => $"E2E-{Guid.NewGuid():N}-{index}")
            .ToArray();

        var rejectedMessageId = string.Empty;
        for (var index = 0; index < orderIds.Length; index++)
        {
            var messageId = $"e2e-{Guid.NewGuid():N}";
            if (index == orderIds.Length - 1)
            {
                rejectedMessageId = messageId;
            }

            var message = new OrderMessage(
                messageId, "OrderCreated", orderIds[index], 1,
                DateTimeOffset.Parse("2026-11-29T14:00:00Z"),
                new OrderPayload("101", "PARCEL", new DateOnly(2026, 11, 30), [new OrderItem("SKU-1", 1)]));

            var response = await _client.PostAsJsonAsync("/orders/messages", message);
            var expectedStatus = index < 3 ? HttpStatusCode.Accepted : HttpStatusCode.UnprocessableEntity;
            response.StatusCode.ShouldBe(expectedStatus);

            var decision = await response.Content.ReadFromJsonAsync<OrderDecision>();
            decision.ShouldNotBeNull();
            decision.Status.ShouldBe(index < 3 ? OrderDecisionStatus.Accepted : OrderDecisionStatus.Rejected);
            if (index == 3)
            {
                decision.RejectionCodes.ShouldContain(OrderRejectionCodes.NoOrderCapacity);
            }
        }

        var acceptedOrder = await _client.GetFromJsonAsync<StoreOrder>($"/orders/{orderIds[0]}");
        acceptedOrder.ShouldNotBeNull();
        acceptedOrder.Status.ShouldBe(OrderStatus.Accepted);

        var rejectedOrder = await _client.GetFromJsonAsync<StoreOrder>($"/orders/{orderIds[3]}");
        rejectedOrder.ShouldNotBeNull();
        rejectedOrder.Status.ShouldBe(OrderStatus.Rejected);
        var rejectionReason = rejectedOrder.RejectionReason;
        rejectionReason.ShouldNotBeNull();
        rejectionReason.ShouldContain("order capacity");
        rejectedOrder.RejectionCodes.ShouldContain(OrderRejectionCodes.NoOrderCapacity);

        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<StoreOrderDbContext>();
        var processedMessage = await dbContext.ProcessedMessages.SingleAsync(message => message.MessageId == rejectedMessageId);
        processedMessage.RejectionCodes.ShouldContain(OrderRejectionCodes.NoOrderCapacity);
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
