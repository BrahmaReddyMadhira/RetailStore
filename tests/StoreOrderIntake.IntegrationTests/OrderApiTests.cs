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
        duplicateResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var duplicateDecision = await duplicateResponse.Content.ReadFromJsonAsync<OrderDecision>();
        duplicateDecision.ShouldNotBeNull();
        duplicateDecision.MessageId.ShouldBe(decision.MessageId);
        duplicateDecision.OrderId.ShouldBe(decision.OrderId);
        duplicateDecision.Status.ShouldBe(decision.Status);
        duplicateDecision.Version.ShouldBe(decision.Version);
        duplicateDecision.DecidedAt.ShouldBe(decision.DecidedAt);
        duplicateDecision.Reason.ShouldBe(decision.Reason);
        duplicateDecision.RejectionCodes.ShouldBe(decision.RejectionCodes);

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
    public async Task OrderEvents_ArePublishedToSseSubscribers()
    {
        using var cancellationSource = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/events/orders");
        using var eventResponse = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationSource.Token);
        eventResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        eventResponse.Content.Headers.ContentType?.MediaType.ShouldBe("text/event-stream");

        var acceptedOrderId = $"EVENT-ACCEPTED-{Guid.NewGuid():N}";
        var acceptedMessage = new OrderMessage(
            $"event-accepted-{Guid.NewGuid():N}", "OrderCreated", acceptedOrderId, 1,
            DateTimeOffset.Parse("2026-12-13T14:00:00Z"),
            new OrderPayload("101", "PARCEL", new DateOnly(2026, 12, 14), [new OrderItem("SKU-1", 1)]));
        var acceptedResponse = await _client.PostAsJsonAsync("/orders/messages", acceptedMessage, cancellationSource.Token);
        acceptedResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var repeatedAcceptedResponse = await _client.PostAsJsonAsync("/orders/messages", acceptedMessage, cancellationSource.Token);
        repeatedAcceptedResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted);

        var rejectedOrderId = $"EVENT-REJECTED-{Guid.NewGuid():N}";
        var rejectedMessage = acceptedMessage with
        {
            MessageId = $"event-rejected-{Guid.NewGuid():N}",
            OrderId = rejectedOrderId,
            SentAt = DateTimeOffset.Parse("2026-12-14T16:01:00Z")
        };
        var rejectedResponse = await _client.PostAsJsonAsync("/orders/messages", rejectedMessage, cancellationSource.Token);
        rejectedResponse.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        var observedEvents = await ReadEventsAsync(eventResponse, 2, cancellationSource.Token);
        observedEvents.Count.ShouldBe(2);
        observedEvents[0].EventType.ShouldBe("OrderAccepted");
        observedEvents[0].Data.GetProperty("eventType").GetString().ShouldBe("OrderAccepted");
        observedEvents[0].Data.GetProperty("orderId").GetString().ShouldBe(acceptedOrderId);
        observedEvents[0].Data.GetProperty("storeId").GetString().ShouldBe("101");
        observedEvents[0].Data.GetProperty("shipDate").GetString().ShouldBe("2026-12-14");

        observedEvents[1].EventType.ShouldBe("OrderRejected");
        observedEvents[1].Data.GetProperty("eventType").GetString().ShouldBe("OrderRejected");
        observedEvents[1].Data.GetProperty("orderId").GetString().ShouldBe(rejectedOrderId);
        observedEvents[1].Data.GetProperty("reasons").EnumerateArray()
            .Select(reason => reason.GetString())
            .ShouldContain(OrderRejectionCodes.PastCutoff);
    }

    [Fact]
    public async Task RejectedFirstMessage_DoesNotAdvanceAuthoritativeOrderVersion()
    {
        var orderId = $"RETRY-VERSION-{Guid.NewGuid():N}";
        var rejectedMessage = new OrderMessage(
            $"invalid-first-{Guid.NewGuid():N}", "OrderCreated", orderId, 7,
            DateTimeOffset.Parse("2026-12-13T14:00:00Z"),
            new OrderPayload("101", "PARCEL", new DateOnly(2026, 12, 14), [new OrderItem("SKU-1", 0)]));

        var rejectedResponse = await _client.PostAsJsonAsync("/orders/messages", rejectedMessage);
        rejectedResponse.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var rejectedDecision = await rejectedResponse.Content.ReadFromJsonAsync<OrderDecision>();
        rejectedDecision.ShouldNotBeNull();
        rejectedDecision.Status.ShouldBe(OrderDecisionStatus.Rejected);

        var correctedMessage = rejectedMessage with
        {
            MessageId = $"corrected-{Guid.NewGuid():N}",
            Payload = rejectedMessage.Payload with { Items = [new OrderItem("SKU-1", 1)] }
        };
        var acceptedResponse = await _client.PostAsJsonAsync("/orders/messages", correctedMessage);
        acceptedResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var acceptedDecision = await acceptedResponse.Content.ReadFromJsonAsync<OrderDecision>();
        acceptedDecision.ShouldNotBeNull();
        acceptedDecision.Status.ShouldBe(OrderDecisionStatus.Accepted);

        var storedOrder = await _client.GetFromJsonAsync<StoreOrder>($"/orders/{orderId}");
        storedOrder.ShouldNotBeNull();
        storedOrder.Status.ShouldBe(OrderStatus.Accepted);
        storedOrder.Version.ShouldBe(7);
    }

    [Fact]
    public async Task OutOfOrderVersions_DoNotOverwriteTheNewestAcceptedOrderOrDoubleCommitLoad()
    {
        var orderId = $"OUT-OF-ORDER-{Guid.NewGuid():N}";
        var shipDate = new DateOnly(2027, 1, 8);
        var newerMessage = new OrderMessage(
            $"newer-version-{Guid.NewGuid():N}", "OrderUpdated", orderId, 2,
            DateTimeOffset.Parse("2027-01-07T14:00:00Z"),
            new OrderPayload("245", "PARCEL", shipDate, [new OrderItem("SKU-NEW", 4)]));
        var newerResponse = await _client.PostAsJsonAsync("/orders/messages", newerMessage);
        newerResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted);

        var olderMessage = newerMessage with
        {
            MessageId = $"older-version-{Guid.NewGuid():N}",
            Version = 1,
            Payload = newerMessage.Payload with { Items = [new OrderItem("SKU-OLD", 2)] }
        };
        var olderResponse = await _client.PostAsJsonAsync("/orders/messages", olderMessage);
        olderResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var olderDecision = await olderResponse.Content.ReadFromJsonAsync<OrderDecision>();
        olderDecision.ShouldNotBeNull();
        olderDecision.Status.ShouldBe(OrderDecisionStatus.Stale);

        var storedOrder = await _client.GetFromJsonAsync<StoreOrder>($"/orders/{orderId}");
        storedOrder.ShouldNotBeNull();
        storedOrder.Version.ShouldBe(2);
        storedOrder.TotalQuantity.ShouldBe(4);
        storedOrder.ItemCount.ShouldBe(1);

        var capacity = await _client.GetFromJsonAsync<StoreCapacityReadResponse>(
            $"/stores/245/capacity/{shipDate:yyyy-MM-dd}");
        capacity.ShouldNotBeNull();
        capacity.Committed.Orders.ShouldBe(1);
        capacity.Committed.Items.ShouldBe(4);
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
        var responseJson = await response.Content.ReadAsStringAsync();
        using var document = System.Text.Json.JsonDocument.Parse(responseJson);
        var root = document.RootElement;
        root.GetProperty("storeId").GetString().ShouldBe("245");
        root.GetProperty("date").GetString().ShouldBe("2026-12-10");
        root.GetProperty("capacity").GetProperty("maxOrders").GetInt32().ShouldBe(4);
        root.GetProperty("capacity").GetProperty("maxItems").GetInt32().ShouldBe(10);
        root.GetProperty("source").GetProperty("type").GetString().ShouldBe("BASE");
        root.GetProperty("committed").GetProperty("orders").GetInt32().ShouldBe(1);
        root.GetProperty("committed").GetProperty("items").GetInt64().ShouldBe(2);
        root.GetProperty("remaining").GetProperty("orders").GetInt64().ShouldBe(3);
        root.GetProperty("remaining").GetProperty("items").GetInt64().ShouldBe(8);
        var carrierJson = root.GetProperty("carriers").EnumerateArray().Single();
        carrierJson.GetProperty("carrier").GetString().ShouldBe("PARCEL");
        carrierJson.GetProperty("cutoffLocal").GetString().ShouldBe("2026-12-10T11:00:00");
        carrierJson.GetProperty("cutoffUtc").GetString().ShouldBe("2026-12-10T17:00:00Z");
        carrierJson.GetProperty("stagingLocal").GetString().ShouldBe("2026-12-10T11:30:00");
        carrierJson.GetProperty("stagingUtc").GetString().ShouldBe("2026-12-10T17:30:00Z");

        var capacity = await response.Content.ReadFromJsonAsync<StoreCapacityReadResponse>();
        capacity.ShouldNotBeNull();
        capacity.Source.EffectiveFrom.ShouldBe(new DateOnly(2026, 11, 30));
        capacity.Carriers.Count.ShouldBe(1);
        var parcel = capacity.Carriers.Single();
        parcel.CutoffLocal.ShouldBe(new DateTime(2026, 12, 10, 11, 0, 0));
        parcel.CutoffUtc.ShouldBe(DateTime.Parse("2026-12-10T17:00:00Z").ToUniversalTime());
        parcel.StagingLocal.ShouldBe(new DateTime(2026, 12, 10, 11, 30, 0));
        parcel.StagingUtc.ShouldBe(DateTime.Parse("2026-12-10T17:30:00Z").ToUniversalTime());
    }

    [Fact]
    public async Task CapacityConsumption_AcceptedOrderIncrementsCountAndRejectedOrderDoesNotChangeLoad()
    {
        var shipDate = new DateOnly(2027, 1, 7);
        var capacityUrl = $"/stores/245/capacity/{shipDate:yyyy-MM-dd}";
        var initialCapacity = await _client.GetFromJsonAsync<StoreCapacityReadResponse>(capacityUrl);
        initialCapacity.ShouldNotBeNull();
        initialCapacity.Committed.Orders.ShouldBe(0);
        initialCapacity.Committed.Items.ShouldBe(0);

        var acceptedMessage = new OrderMessage(
            $"load-accepted-{Guid.NewGuid():N}", "OrderCreated", $"LOAD-ACCEPTED-{Guid.NewGuid():N}", 1,
            DateTimeOffset.Parse("2027-01-06T14:00:00Z"),
            new OrderPayload("245", "PARCEL", shipDate,
                [new OrderItem("SKU-1", 2), new OrderItem("SKU-2", 3)]));
        var acceptedResponse = await _client.PostAsJsonAsync("/orders/messages", acceptedMessage);
        acceptedResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted);

        var capacityAfterAcceptance = await _client.GetFromJsonAsync<StoreCapacityReadResponse>(capacityUrl);
        capacityAfterAcceptance.ShouldNotBeNull();
        capacityAfterAcceptance.Committed.Orders.ShouldBe(1);
        capacityAfterAcceptance.Committed.Items.ShouldBe(5);

        var rejectedMessage = new OrderMessage(
            $"load-rejected-{Guid.NewGuid():N}", "OrderCreated", $"LOAD-REJECTED-{Guid.NewGuid():N}", 1,
            DateTimeOffset.Parse("2027-01-06T14:00:00Z"),
            new OrderPayload("245", "PARCEL", shipDate, [new OrderItem("SKU-1", 9)]));
        var rejectedResponse = await _client.PostAsJsonAsync("/orders/messages", rejectedMessage);
        rejectedResponse.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var rejectedDecision = await rejectedResponse.Content.ReadFromJsonAsync<OrderDecision>();
        rejectedDecision.ShouldNotBeNull();
        rejectedDecision.Status.ShouldBe(OrderDecisionStatus.Rejected);
        rejectedDecision.RejectionCodes.ShouldContain(OrderRejectionCodes.NoItemCapacity);
        var rejectionReason = rejectedDecision.Reason;
        rejectionReason.ShouldNotBeNull();
        rejectionReason.ShouldContain(OrderRejectionCodes.NoItemCapacity);

        var capacityAfterRejection = await _client.GetFromJsonAsync<StoreCapacityReadResponse>(capacityUrl);
        capacityAfterRejection.ShouldNotBeNull();
        capacityAfterRejection.Committed.Orders.ShouldBe(1);
        capacityAfterRejection.Committed.Items.ShouldBe(5);
        capacityAfterRejection.Remaining.ShouldBe(capacityAfterAcceptance.Remaining);
    }

    [Fact]
    public async Task GetStoreCapacity_ReturnsOverrideShutOffAndUnknownStoreResponses()
    {
        var overrideResponse = await _client.GetFromJsonAsync<StoreCapacityReadResponse>("/stores/101/capacity/2026-11-27");
        overrideResponse.ShouldNotBeNull();
        overrideResponse.Source.Type.ShouldBe("OVERRIDE");
        overrideResponse.Capacity.MaxOrders.ShouldBe(5);
        overrideResponse.Source.Reason.ShouldBe("Black Friday staffing");

        var shutOffResponse = await _client.GetFromJsonAsync<StoreCapacityReadResponse>("/stores/245/capacity/2026-11-24");
        shutOffResponse.ShouldNotBeNull();
        shutOffResponse.Source.Type.ShouldBe("SHUT_OFF");
        shutOffResponse.Capacity.MaxOrders.ShouldBe(0);
        shutOffResponse.Capacity.MaxItems.ShouldBe(0);
        var shutOffCapacityReason = shutOffResponse.Source.Reason;
        shutOffCapacityReason.ShouldNotBeNull();
        shutOffCapacityReason.ShouldContain(OrderRejectionCodes.StoreShutOff);

        var shutOffOrder = new OrderMessage(
            $"shut-off-order-{Guid.NewGuid():N}", "OrderCreated", $"SHUT-OFF-{Guid.NewGuid():N}", 1,
            DateTimeOffset.Parse("2026-11-23T15:00:00Z"),
            new OrderPayload("245", "PARCEL", new DateOnly(2026, 11, 24), [new OrderItem("SKU-1", 1)]));
        var shutOffOrderResponse = await _client.PostAsJsonAsync("/orders/messages", shutOffOrder);
        shutOffOrderResponse.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var shutOffDecision = await shutOffOrderResponse.Content.ReadFromJsonAsync<OrderDecision>();
        shutOffDecision.ShouldNotBeNull();
        shutOffDecision.RejectionCodes.ShouldContain(OrderRejectionCodes.StoreShutOff);
        var shutOffRejectionReason = shutOffDecision.Reason;
        shutOffRejectionReason.ShouldNotBeNull();
        shutOffRejectionReason.ShouldContain(OrderRejectionCodes.StoreShutOff);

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
    public async Task ConcurrentDuplicateSubmissions_AreProcessedExactlyOnce()
    {
        var message = new OrderMessage(
            $"duplicate-race-{Guid.NewGuid():N}", "OrderCreated", $"DUPLICATE-RACE-{Guid.NewGuid():N}", 1,
            DateTimeOffset.Parse("2026-12-15T14:00:00Z"),
            new OrderPayload("245", "PARCEL", new DateOnly(2026, 12, 16), [new OrderItem("SKU-1", 1)]));

        var responses = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => _client.PostAsJsonAsync("/orders/messages", message)));
        var decisions = await Task.WhenAll(responses.Select(response => response.Content.ReadFromJsonAsync<OrderDecision>()));

        responses.Count(response => response.StatusCode == HttpStatusCode.Accepted).ShouldBe(10);
        decisions.Count(decision => decision?.Status == OrderDecisionStatus.Accepted).ShouldBe(10);
        decisions.Select(decision => decision?.DecidedAt).Distinct().Count().ShouldBe(1);
        decisions.Select(decision => decision?.MessageId).Distinct().ShouldBe([message.MessageId]);

        var capacity = await _client.GetFromJsonAsync<StoreCapacityReadResponse>("/stores/245/capacity/2026-12-16");
        capacity.ShouldNotBeNull();
        capacity.Committed.Orders.ShouldBe(1);
        capacity.Committed.Items.ShouldBe(1);

        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<StoreOrderDbContext>();
        (await dbContext.ProcessedMessages.CountAsync(processed => processed.MessageId == message.MessageId)).ShouldBe(1);
    }

    [Fact]
    public async Task PostOrderMessage_RejectsOrderAfterStoreLocalCutoff()
    {
        var message = new OrderMessage(
            $"past-cutoff-{Guid.NewGuid():N}", "OrderCreated", $"PAST-CUTOFF-{Guid.NewGuid():N}", 1,
            DateTimeOffset.Parse("2026-11-24T16:01:00Z"),
            new OrderPayload("101", "PARCEL", new DateOnly(2026, 11, 24), [new OrderItem("SKU-1", 1)]));

        var response = await _client.PostAsJsonAsync("/orders/messages", message);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var decision = await response.Content.ReadFromJsonAsync<OrderDecision>();
        decision.ShouldNotBeNull();
        decision.Status.ShouldBe(OrderDecisionStatus.Rejected);
        decision.RejectionCodes.ShouldContain(OrderRejectionCodes.PastCutoff);
        var reason = decision.Reason;
        reason.ShouldNotBeNull();
        reason.ShouldContain(OrderRejectionCodes.PastCutoff);
    }

    [Fact]
    public async Task PostOrderMessage_RejectsCarrierBlackoutDate()
    {
        var message = new OrderMessage(
            $"carrier-blackout-{Guid.NewGuid():N}", "OrderCreated", $"CARRIER-BLACKOUT-{Guid.NewGuid():N}", 1,
            DateTimeOffset.Parse("2026-11-25T14:00:00Z"),
            new OrderPayload("101", "PARCEL", new DateOnly(2026, 11, 26), [new OrderItem("SKU-1", 1)]));

        var response = await _client.PostAsJsonAsync("/orders/messages", message);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var decision = await response.Content.ReadFromJsonAsync<OrderDecision>();
        decision.ShouldNotBeNull();
        decision.Status.ShouldBe(OrderDecisionStatus.Rejected);
        decision.RejectionCodes.ShouldContain(OrderRejectionCodes.CarrierUnavailable);
        var reason = decision.Reason;
        reason.ShouldNotBeNull();
        reason.ShouldContain(OrderRejectionCodes.CarrierUnavailable);
        reason.ShouldContain("unavailable");
    }

    [Fact]
    public async Task PostOrderMessage_RejectsCarrierNotAssignedToStore()
    {
        var message = new OrderMessage(
            $"unassigned-carrier-{Guid.NewGuid():N}", "OrderCreated", $"UNASSIGNED-CARRIER-{Guid.NewGuid():N}", 1,
            DateTimeOffset.Parse("2026-12-14T14:00:00Z"),
            new OrderPayload("245", "LASTMILE", new DateOnly(2026, 12, 15), [new OrderItem("SKU-1", 1)]));

        var response = await _client.PostAsJsonAsync("/orders/messages", message);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var decision = await response.Content.ReadFromJsonAsync<OrderDecision>();
        decision.ShouldNotBeNull();
        decision.Status.ShouldBe(OrderDecisionStatus.Rejected);
        decision.RejectionCodes.ShouldContain(OrderRejectionCodes.CarrierUnavailable);
        var rejectionReason = decision.Reason;
        rejectionReason.ShouldNotBeNull();
        rejectionReason.ShouldContain(OrderRejectionCodes.CarrierUnavailable);
    }

    [Fact]
    public async Task PostOrderMessage_ReturnsAllApplicableRejectionCodes()
    {
        var message = new OrderMessage(
            $"multi-reason-{Guid.NewGuid():N}", "OrderCreated", $"MULTI-REASON-{Guid.NewGuid():N}", 1,
            DateTimeOffset.Parse("2026-12-13T18:00:00Z"),
            new OrderPayload("245", "PARCEL", new DateOnly(2026, 12, 13), [new OrderItem("SKU-1", 1)]));

        var response = await _client.PostAsJsonAsync("/orders/messages", message);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var responseBody = await response.Content.ReadAsStringAsync();
        using var responseJson = System.Text.Json.JsonDocument.Parse(responseBody);
        responseJson.RootElement.GetProperty("decision").GetString().ShouldBe("Rejected");
        var responseReasons = responseJson.RootElement.GetProperty("reasons").EnumerateArray()
            .Select(reason => reason.GetString())
            .ToArray();
        responseReasons.ShouldContain(OrderRejectionCodes.NoOrderCapacity);
        responseReasons.ShouldContain(OrderRejectionCodes.NoItemCapacity);
        responseReasons.ShouldContain(OrderRejectionCodes.PastCutoff);

        var decision = System.Text.Json.JsonSerializer.Deserialize<OrderDecision>(
            responseBody, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        decision.ShouldNotBeNull();
        decision.Status.ShouldBe(OrderDecisionStatus.Rejected);
        decision.RejectionCodes.ShouldContain(OrderRejectionCodes.NoOrderCapacity);
        decision.RejectionCodes.ShouldContain(OrderRejectionCodes.NoItemCapacity);
        decision.RejectionCodes.ShouldContain(OrderRejectionCodes.PastCutoff);
        var rejectionReason = decision.Reason;
        rejectionReason.ShouldNotBeNull();
        rejectionReason.ShouldContain("order capacity");
        rejectionReason.ShouldContain("item capacity");
        rejectionReason.ShouldContain(OrderRejectionCodes.NoItemCapacity);
        rejectionReason.ShouldContain("cutoff");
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
                var orderCapacityReason = decision.Reason;
                orderCapacityReason.ShouldNotBeNull();
                orderCapacityReason.ShouldContain(OrderRejectionCodes.NoOrderCapacity);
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
        rejectionReason.ShouldContain(OrderRejectionCodes.NoOrderCapacity);
        rejectedOrder.RejectionCodes.ShouldContain(OrderRejectionCodes.NoOrderCapacity);

        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<StoreOrderDbContext>();
        var processedMessage = await dbContext.ProcessedMessages.SingleAsync(message => message.MessageId == rejectedMessageId);
        processedMessage.RejectionCodes.ShouldContain(OrderRejectionCodes.NoOrderCapacity);
    }

    private static async Task<List<(string EventType, System.Text.Json.JsonElement Data)>> ReadEventsAsync(
        HttpResponseMessage response,
        int expectedCount,
        CancellationToken cancellationToken)
    {
        var observed = new List<(string EventType, System.Text.Json.JsonElement Data)>();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var eventType = string.Empty;
        while (observed.Count < expectedCount)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                break;
            }

            if (line.StartsWith("event: ", StringComparison.Ordinal))
            {
                eventType = line[7..];
            }
            else if (line.StartsWith("data: ", StringComparison.Ordinal))
            {
                using var eventJson = System.Text.Json.JsonDocument.Parse(line[6..]);
                observed.Add((eventType, eventJson.RootElement.Clone()));
            }
        }

        return observed;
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
