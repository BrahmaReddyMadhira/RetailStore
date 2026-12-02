using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using StoreOrderIntake.Application.Services;
using StoreOrderIntake.Domain.Configuration;
using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.UnitTests;

public sealed class OrderDecisionTests
{
    private static readonly CapacityConfiguration Configuration = new()
    {
        Stores =
        [
            new StoreCapacityConfiguration
            {
                StoreId = "101",
                TimeZone = "America/Detroit",
                Carriers = ["PARCEL", "LASTMILE"],
                BaseSchedules =
                [
                    new BaseSchedule
                    {
                        EffectiveFrom = new DateOnly(2026, 1, 5),
                        Days = Enum.GetValues<DayOfWeek>().ToDictionary(day => day, _ => new DailyCapacity { MaxOrders = 3, MaxItems = 12 })
                    }
                ],
                Overrides = [new CapacityOverride { Date = new DateOnly(2026, 11, 27), MaxOrders = 5, MaxItems = 20, Reason = "Holiday" }],
                ShutOffs = [new CapacityShutOff { Date = new DateOnly(2026, 11, 24), Reason = "Weather" }]
            }
        ],
        Carriers =
        [
            new CarrierConfiguration
            {
                CarrierCode = "PARCEL",
                PickupWindow = new PickupWindow { Start = new TimeOnly(12, 0), End = new TimeOnly(15, 0) },
                FulfillmentBufferMinutes = 60,
                StagingBufferMinutes = 30,
                BlackoutDates = [new DateOnly(2026, 11, 26)]
            }
        ]
    };

    [Fact]
    public void CapacityResolver_ShutOffTakesPrecedenceOverOverride()
    {
        var config = new CapacityConfiguration
        {
            Stores =
            [
                new StoreCapacityConfiguration
                {
                    StoreId = "101", TimeZone = "America/Detroit", Carriers = ["PARCEL"],
                    BaseSchedules = [],
                    Overrides = [new CapacityOverride { Date = new DateOnly(2026, 11, 24), MaxOrders = 20, MaxItems = 60, Reason = "Promo" }],
                    ShutOffs = [new CapacityShutOff { Date = new DateOnly(2026, 11, 24), Reason = "Ice" }]
                }
            ]
        };

        var result = new CapacityResolver(config, NullLogger<CapacityResolver>.Instance).Resolve("101", new DateOnly(2026, 11, 24));

        result.IsAvailable.ShouldBeFalse();
        result.Reason.ShouldContain("Ice");
    }

    [Fact]
    public void OrderDecisionEngine_RejectsOrderBeyondDailyCapacity()
    {
        var engine = CreateEngine();
        var accepted = Enumerable.Range(1, 3).Select(index => new StoreOrder
        {
            OrderId = $"O-{index}", StoreId = "101", Carrier = "PARCEL", ShipDate = new DateOnly(2026, 11, 23),
            Version = 1, ItemCount = 1, TotalQuantity = 1, Status = OrderStatus.Accepted,
            LastMessageId = $"m-{index}", UpdatedAt = DateTimeOffset.UtcNow
        }).ToArray();

        var failures = engine.GetFailures(Message("O-4", "m-4", "2026-11-23", "2026-11-22T14:00:00Z"), accepted);

        failures.Select(failure => failure.Code).ShouldContain(OrderRejectionCodes.NoOrderCapacity);
        failures.Select(failure => failure.Code).ShouldNotContain(OrderRejectionCodes.NoItemCapacity);
    }

    [Fact]
    public void OrderDecisionEngine_ReportsAllCapacityAndCarrierFailures()
    {
        var engine = CreateEngine();
        var accepted = Enumerable.Range(1, 3).Select(index => new StoreOrder
        {
            OrderId = $"O-{index}", StoreId = "101", Carrier = "PARCEL", ShipDate = new DateOnly(2026, 11, 23),
            Version = 1, ItemCount = 1, TotalQuantity = 4, Status = OrderStatus.Accepted,
            LastMessageId = $"m-{index}", UpdatedAt = DateTimeOffset.UtcNow
        }).ToArray();

        var failures = engine.GetFailures(Message("O-4", "m-4", "2026-11-23", "2026-11-23T18:00:00Z"), accepted);
        var codes = failures.Select(failure => failure.Code).ToArray();

        codes.ShouldContain(OrderRejectionCodes.NoOrderCapacity);
        codes.ShouldContain(OrderRejectionCodes.NoItemCapacity);
        codes.ShouldContain(OrderRejectionCodes.PastCutoff);
    }

    [Fact]
    public void OrderDecisionEngine_UsesStoreShutOffCodeWithoutCapacityCodes()
    {
        var failures = CreateEngine().GetFailures(
            Message("O-1", "m-1", "2026-11-24", "2026-11-24T15:00:00Z"), []);
        var codes = failures.Select(failure => failure.Code).ToArray();

        codes.ShouldContain(OrderRejectionCodes.StoreShutOff);
        codes.ShouldNotContain(OrderRejectionCodes.NoOrderCapacity);
        codes.ShouldNotContain(OrderRejectionCodes.NoItemCapacity);
    }

    [Fact]
    public void OrderDecisionEngine_ExcludesCurrentOrderWhenEvaluatingAnUpdate()
    {
        var engine = CreateEngine();
        var current = new StoreOrder
        {
            OrderId = "O-1", StoreId = "101", Carrier = "PARCEL", ShipDate = new DateOnly(2026, 11, 23),
            Version = 1, ItemCount = 1, TotalQuantity = 10, Status = OrderStatus.Accepted,
            LastMessageId = "m-1", UpdatedAt = DateTimeOffset.UtcNow
        };

        var failures = engine.GetFailures(Message("O-1", "m-2", "2026-11-23", "2026-11-22T14:00:00Z", 12), [current]);

        failures.ShouldBeEmpty();
    }

    [Fact]
    public void CarrierRuleEngine_RejectsBlackoutDate()
    {
        var failures = new CarrierRuleEngine(Configuration).GetFailures(
            Message("O-1", "m-1", "2026-11-26", "2026-11-25T14:00:00Z"));

        failures.Select(failure => failure.Code).ShouldContain(OrderRejectionCodes.CarrierUnavailable);
    }

    [Fact]
    public void CarrierRuleEngine_AcceptsSameDayOrderBeforeFulfillmentCutoffEvenInsideStagingBuffer()
    {
        var failures = new CarrierRuleEngine(Configuration).GetFailures(
            Message("O-1", "m-1", "2026-11-24", "2026-11-24T15:45:00Z"));

        failures.ShouldBeEmpty();
    }

    [Fact]
    public void CarrierRuleEngine_AcceptsOrderExactlyAtFulfillmentCutoff()
    {
        var failures = new CarrierRuleEngine(Configuration).GetFailures(
            Message("O-1", "m-1", "2026-11-24", "2026-11-24T16:00:00Z"));

        failures.ShouldBeEmpty();
    }

    [Fact]
    public void CarrierRuleEngine_RejectsOrderAfterFulfillmentCutoff()
    {
        var failures = new CarrierRuleEngine(Configuration).GetFailures(
            Message("O-1", "m-1", "2026-11-24", "2026-11-24T16:01:00Z"));

        failures.Select(failure => failure.Code).ShouldContain(OrderRejectionCodes.PastCutoff);
    }

    private static OrderDecisionEngine CreateEngine() =>
        new(new CarrierRuleEngine(Configuration), new CapacityResolver(Configuration, NullLogger<CapacityResolver>.Instance));

    private static OrderMessage Message(string orderId, string messageId, string shipDate, string sentAt, int quantity = 1) => new(
        messageId,
        "OrderCreated",
        orderId,
        1,
        DateTimeOffset.Parse(sentAt),
        new OrderPayload("101", "PARCEL", DateOnly.Parse(shipDate), [new OrderItem("SKU", quantity)]));
}
