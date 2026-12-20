using VyshMarket.Contracts;
using VyshMarket.Orders.Data;

namespace VyshMarket.Orders.Orders;

public sealed record CreateOrderRequest(decimal Amount, string Description);

public sealed record OrderResponse(
    Guid Id,
    Guid UserId,
    decimal Amount,
    string Description,
    string Status,
    DateTime CreatedAt);

public static class OrderEndpoints
{
    public static void MapOrderEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/orders");

        group.MapPost("", async (CreateOrderRequest? body, HttpRequest request, OrderService orders, CancellationToken cancellationToken) =>
        {
            if (UserHeaders.Read(request) is not Guid userId)
                return UserHeaders.Missing();

            if (body is null || !Money.TryToCents(body.Amount, out var cents))
                return Results.BadRequest(new ApiError("Сумма должна быть больше нуля и содержать не больше двух знаков после запятой."));

            var description = body.Description?.Trim() ?? "";
            if (description.Length is 0 or > 500)
                return Results.BadRequest(new ApiError("Описание заказа обязательно и не длиннее 500 символов."));

            var order = await orders.CreateAsync(userId, cents, description, cancellationToken);
            return Results.Accepted($"/api/orders/{order.Id}", ToResponse(order));
        });

        group.MapGet("", async (HttpRequest request, OrderService orders, CancellationToken cancellationToken) =>
        {
            if (UserHeaders.Read(request) is not Guid userId)
                return UserHeaders.Missing();

            var ordersList = await orders.ListAsync(userId, cancellationToken);
            return Results.Ok(ordersList.Select(ToResponse).ToArray());
        });

        group.MapGet("/{id:guid}", async (Guid id, HttpRequest request, OrderService orders, CancellationToken cancellationToken) =>
        {
            if (UserHeaders.Read(request) is not Guid userId)
                return UserHeaders.Missing();

            var order = await orders.FindAsync(userId, id, cancellationToken);
            return order is null ? Results.NotFound(new ApiError("Заказ не найден.")) : Results.Ok(ToResponse(order));
        });
    }

    public static OrderResponse ToResponse(Order order) =>
        new(order.Id, order.UserId, Money.ToDecimal(order.AmountCents), order.Description, order.Status, order.CreatedAt);
}

public static class UserHeaders
{
    public static Guid? Read(HttpRequest request)
    {
        var raw = request.Headers["X-User-Id"].FirstOrDefault()
                  ?? request.Headers["user_id"].FirstOrDefault();
        return Guid.TryParse(raw, out var userId) ? userId : null;
    }

    public static IResult Missing() =>
        Results.BadRequest(new ApiError("Заголовок X-User-Id обязателен и должен быть GUID."));
}
