using System.Text.Json;
using StoreOrderIntake.Application.Abstractions;

namespace StoreOrderIntake.Api;

public static class OrderEventEndpoints
{
    public static IEndpointRouteBuilder MapOrderEventEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/events/orders", async (
            HttpContext context,
            IOrderEventSubscriber eventSubscriber,
            CancellationToken cancellationToken) =>
        {
            await using var subscription = eventSubscriber.Subscribe();
            context.Response.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers["X-Accel-Buffering"] = "no";
            await context.Response.StartAsync(cancellationToken);
            await context.Response.WriteAsync(": connected\n\n", cancellationToken);
            await context.Response.Body.FlushAsync(cancellationToken);

            await foreach (var publishedEvent in subscription.ReadAllAsync(cancellationToken))
            {
                var eventData = JsonSerializer.Serialize(publishedEvent, publishedEvent.GetType());
                await context.Response.WriteAsync($"event: {publishedEvent.EventType}\ndata: {eventData}\n\n", cancellationToken);
                await context.Response.Body.FlushAsync(cancellationToken);
            }
        });

        return endpoints;
    }
}
