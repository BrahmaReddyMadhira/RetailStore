using Shouldly;
using StoreOrderIntake.Infrastructure.Messaging;

namespace StoreOrderIntake.UnitTests;

public sealed class OrderMessageSourceTests
{
    [Fact]
    public async Task ReadAsync_MapsFixtureQtyFieldToOrderQuantity()
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path,
                "[{\"messageId\":\"m-1\",\"type\":\"OrderCreated\",\"orderId\":\"o-1\",\"version\":1,\"sentAt\":\"2026-11-22T14:00:00Z\",\"payload\":{\"storeId\":\"101\",\"carrier\":\"PARCEL\",\"shipDate\":\"2026-11-23\",\"items\":[{\"sku\":\"SKU-1\",\"qty\":2}]}}]");

            var messages = await new JsonOrderMessageSource(path).ReadAsync(CancellationToken.None);

            messages.Single().Payload.Items.Single().Quantity.ShouldBe(2);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
