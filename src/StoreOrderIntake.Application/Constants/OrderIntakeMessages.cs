namespace StoreOrderIntake.Application.Constants;

public static class OrderIntakeMessages
{
    public const string HealthyStatus = "healthy";
    public const string MessageIdentityRequired = "Message ID and order ID are required.";
    public const string DuplicateMessage = "Message was already processed.";
    public const string InvalidOrderVersion = "Order version must be greater than zero.";
    public const string UnsupportedOrderMessageTypeFormat = "Unsupported order message type '{0}'.";
    public const string StoreCarrierAndPayloadRequired = "Store ID, carrier, and order payload are required.";
    public const string AtLeastOneOrderItemRequired = "At least one order item is required.";
    public const string InvalidOrderItem = "Each order item must have a SKU and a positive quantity.";
    public const string TotalOrderQuantityExceeded = "The total item quantity exceeds the supported limit.";
    public const string StaleOrderVersionFormat = "Version {0} is not newer than the current order version {1}.";

    public const string UnknownStoreFormat = "Unknown store '{0}'.";
    public const string CarrierNotEnabledForStoreFormat = "CARRIER_UNAVAILABLE: carrier '{0}' is not enabled for store '{1}'.";
    public const string CarrierRulesMissingFormat = "CARRIER_UNAVAILABLE: carrier '{0}' has no rule configuration.";
    public const string CarrierBlackoutFormat = "CARRIER_UNAVAILABLE: carrier '{0}' is unavailable on {1:yyyy-MM-dd}.";
    public const string InvalidCarrierConfigurationFormat = "Carrier '{0}' has invalid pickup window or buffer configuration.";
    public const string ShipDateBeforeReceivedDateFormat = "PAST_CUTOFF: ship date {0:yyyy-MM-dd} is before the message received date at store '{1}'.";
    public const string PickupCutoffExceededFormat = "PAST_CUTOFF: order cannot be fulfilled and staged before the {0:HH:mm} pickup cutoff for carrier '{1}'.";

    public const string CapacityUnavailable = "Store capacity is unavailable.";
    public const string OrderCapacityReachedFormat = "NO_ORDER_CAPACITY: store '{0}' is at its order capacity for {1:yyyy-MM-dd}.";
    public const string ItemCapacityReachedFormat = "NO_ITEM_CAPACITY: store '{0}' is at its item capacity for {1:yyyy-MM-dd}.";
    public const string StoreShutOffFormat = "STORE_SHUT_OFF: store is shut off on {0:yyyy-MM-dd}: {1}";
    public const string NoCapacityScheduleFormat = "No capacity schedule is configured for {0:yyyy-MM-dd}.";
    public const string InvalidCapacityFormat = "Capacity for store '{0}' on {1:yyyy-MM-dd} cannot be negative.";

    public const string EmptyCapacityConfigurationFormat = "Capacity configuration '{0}' is empty.";
    public const string IncompleteCapacityConfigurationFormat = "Capacity configuration '{0}' must define at least one store and one carrier.";
    public const string InvalidConsumerEnabled = "OrderConsumer:Enabled must be 'true' or 'false'.";
    public const string InvalidConsumerPollInterval = "OrderConsumer:PollSeconds must be a positive integer.";
    public const string InvalidConsumerConcurrency = "OrderConsumer:MaxConcurrency must be a positive integer.";
    public const string EmptyOrderMessageFileFormat = "Order message file '{0}' contains no JSON array.";

    public const string CapacityLookupUnknownStoreLog = "Capacity lookup rejected unknown store {StoreId} for {ShipDate}.";
    public const string CapacityUnavailableLog = "Capacity unavailable for store {StoreId} on {ShipDate}: {Reason}";
    public const string CapacityOverrideUsedLog = "Using capacity override for store {StoreId} on {ShipDate}: {MaxOrders} orders and {MaxItems} items ({Reason}).";
    public const string CapacityScheduleMissingLog = "Capacity unavailable for store {StoreId} on {ShipDate}: no effective daily schedule.";
    public const string CapacityScheduleUsedLog = "Using schedule effective {EffectiveFrom} for store {StoreId} on {ShipDate}: {MaxOrders} orders and {MaxItems} items.";
    public const string OrderConsumedLog = "Consumed order message {MessageId} with decision {Status}";
    public const string OrderDecisionPublishedLog = "Order decision published: {MessageId} {OrderId} {Status} {Reason}";
}
