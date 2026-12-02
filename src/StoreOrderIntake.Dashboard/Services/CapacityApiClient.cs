using System.Net;
using System.Net.Http.Json;
using StoreOrderIntake.Dashboard.Models;

namespace StoreOrderIntake.Dashboard.Services;

public sealed class CapacityApiClient(HttpClient httpClient)
{
    public async Task<StoreCapacityResponse> GetStoreCapacityAsync(
        string storeId,
        DateOnly date,
        CancellationToken cancellationToken = default)
    {
        var path = $"stores/{Uri.EscapeDataString(storeId)}/capacity/{date:yyyy-MM-dd}";
        using var response = await httpClient.GetAsync(path, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new InvalidOperationException($"Store '{storeId}' was not found in the capacity configuration.");
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<StoreCapacityResponse>(cancellationToken)
            ?? throw new InvalidDataException("The capacity API returned an empty response.");
    }
}
