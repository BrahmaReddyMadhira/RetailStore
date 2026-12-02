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
    public void CapacityResolver_UsesLatestScheduleEffectiveOnOrBeforeShipDate()
    {
        var firstEffectiveFrom = new DateOnly(2026, 1, 5);
        var secondEffectiveFrom = new DateOnly(2026, 11, 30);
        var configuration = new CapacityConfiguration
        {
            Stores =
            [
                new StoreCapacityConfiguration
                {
                    StoreId = "schedule-test",
                    TimeZone = "America/Detroit",
                    BaseSchedules =
                    [
                        new BaseSchedule
                        {
                            EffectiveFrom = firstEffectiveFrom,
                            Days = Enum.GetValues<DayOfWeek>().ToDictionary(
                                day => day, _ => new DailyCapacity { MaxOrders = 10, MaxItems = 40 })
                        },
                        new BaseSchedule
                        {
                            EffectiveFrom = secondEffectiveFrom,
                            Days = Enum.GetValues<DayOfWeek>().ToDictionary(
                                day => day, _ => new DailyCapacity { MaxOrders = 4, MaxItems = 12 })
                        }
                    ]
                }
            ]
        };
        var resolver = new CapacityResolver(configuration, NullLogger<CapacityResolver>.Instance);

        var beforeSecondSchedule = resolver.Resolve("schedule-test", new DateOnly(2026, 11, 29));
        beforeSecondSchedule.MaxOrders.ShouldBe(10);
        beforeSecondSchedule.MaxItems.ShouldBe(40);
        beforeSecondSchedule.EffectiveFrom.ShouldBe(firstEffectiveFrom);

        var onSecondScheduleEffectiveDate = resolver.Resolve("schedule-test", secondEffectiveFrom);
        onSecondScheduleEffectiveDate.MaxOrders.ShouldBe(4);
        onSecondScheduleEffectiveDate.MaxItems.ShouldBe(12);
        onSecondScheduleEffectiveDate.EffectiveFrom.ShouldBe(secondEffectiveFrom);

        var afterSecondSchedule = resolver.Resolve("schedule-test", new DateOnly(2026, 12, 1));
        afterSecondSchedule.MaxOrders.ShouldBe(4);
        afterSecondSchedule.MaxItems.ShouldBe(12);
        afterSecondSchedule.EffectiveFrom.ShouldBe(secondEffectiveFrom);
    }

    [Fact]
    public void CapacityResolver_UsesDateOverrideInsteadOfBaseScheduleValues()
    {
        var overrideDate = new DateOnly(2026, 11, 27);
        var configuration = new CapacityConfiguration
        {
            Stores =
            [
                new StoreCapacityConfiguration
                {
                    StoreId = "override-test",
                    TimeZone = "America/Detroit",
                    BaseSchedules =
                    [
                        new BaseSchedule
                        {
                            EffectiveFrom = new DateOnly(2026, 1, 5),
                            Days = Enum.GetValues<DayOfWeek>().ToDictionary(
                                day => day, _ => new DailyCapacity { MaxOrders = 3, MaxItems = 12 })
                        }
                    ],
                    Overrides =
                    [
                        new CapacityOverride
                        {
                            Date = overrideDate,
                            MaxOrders = 5,
                            MaxItems = 20,
                            Reason = "Special operating day"
                        }
                    ]
                }
            ]
        };

        var result = new CapacityResolver(configuration, NullLogger<CapacityResolver>.Instance)
            .Resolve("override-test", overrideDate);

        result.IsAvailable.ShouldBeTrue();
        result.Source.ShouldBe("override");
        result.MaxOrders.ShouldBe(5);
        result.MaxItems.ShouldBe(20);
        result.MaxOrders.ShouldNotBe(3);
        result.MaxItems.ShouldNotBe(12);
        result.Reason.ShouldBe("Special operating day");
    }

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
        result.MaxOrders.ShouldBe(0);
        result.MaxItems.ShouldBe(0);
        result.Source.ShouldBe("shut-off");
        result.RejectionCode.ShouldBe(OrderRejectionCodes.StoreShutOff);
        var reason = result.Reason;
        reason.ShouldNotBeNull();
        reason.ShouldContain(OrderRejectionCodes.StoreShutOff);
        reason.ShouldContain("Ice");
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
        failures.Single(failure => failure.Code == OrderRejectionCodes.NoOrderCapacity)
            .Reason.ShouldContain(OrderRejectionCodes.NoOrderCapacity);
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
        failures.Single(failure => failure.Code == OrderRejectionCodes.NoItemCapacity)
            .Reason.ShouldContain(OrderRejectionCodes.NoItemCapacity);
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
        failures.Single(failure => failure.Code == OrderRejectionCodes.StoreShutOff)
            .Reason.ShouldContain(OrderRejectionCodes.StoreShutOff);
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
    public void CarrierRuleEngine_RejectsCarrierNotAssignedToStore()
    {
        var failures = new CarrierRuleEngine(Configuration).GetFailures(
            Message("O-1", "m-unassigned", "2026-11-25", "2026-11-24T14:00:00Z") with
            {
                Payload = new OrderPayload("101", "UNASSIGNED", new DateOnly(2026, 11, 25), [new OrderItem("SKU", 1)])
            });

        failures.Select(failure => failure.Code).ShouldContain(OrderRejectionCodes.CarrierUnavailable);
        failures.Any(failure => failure.Reason.Contains(OrderRejectionCodes.CarrierUnavailable, StringComparison.Ordinal))
            .ShouldBeTrue();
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
        failures.Single(failure => failure.Code == OrderRejectionCodes.PastCutoff)
            .Reason.ShouldContain(OrderRejectionCodes.PastCutoff);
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
