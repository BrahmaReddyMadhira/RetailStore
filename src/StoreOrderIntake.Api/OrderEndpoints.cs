using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Application.Constants;
using StoreOrderIntake.Domain.Orders;

namespace StoreOrderIntake.Api;

public static class OrderEndpoints
{
    public static IEndpointRouteBuilder MapOrderEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/orders/messages", async (
            OrderMessage message,
            IOrderIntakeService intakeService,
            CancellationToken cancellationToken) =>
        {
            var decision = await intakeService.ProcessAsync(message, cancellationToken);
            var statusCode = decision.Status switch
            {
                OrderDecisionStatus.Accepted => StatusCodes.Status202Accepted,
                OrderDecisionStatus.Rejected => StatusCodes.Status422UnprocessableEntity,
                _ => StatusCodes.Status200OK
            };
            return Results.Json(decision, statusCode: statusCode);
        });

        endpoints.MapGet("/orders/{orderId}", async (
            string orderId,
            IOrderRepository repository,
            CancellationToken cancellationToken) =>
        {
            var order = await repository.GetOrderAsync(orderId, cancellationToken);
            return Results.Json(order, statusCode: order is null ? StatusCodes.Status404NotFound : StatusCodes.Status200OK);
        });

        endpoints.MapGet("/health", () => Results.Ok(new { status = OrderIntakeMessages.HealthyStatus }));
        endpoints.MapCapacityReadEndpoints();
        endpoints.MapOrderEventEndpoints();
        return endpoints;
    }
}
