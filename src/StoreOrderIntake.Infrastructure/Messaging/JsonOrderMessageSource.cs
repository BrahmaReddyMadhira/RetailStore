using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Application.Constants;
using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Infrastructure.Messaging;

public sealed class JsonOrderMessageSource(string filePath) : IOrderMessageSource
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<IReadOnlyList<OrderMessage>> ReadAsync(CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(filePath);
        return await JsonSerializer.DeserializeAsync<List<OrderMessage>>(stream, SerializerOptions, cancellationToken)
            ?? throw new InvalidDataException(string.Format(CultureInfo.InvariantCulture,
                OrderIntakeMessages.EmptyOrderMessageFileFormat, filePath));
    }
}
