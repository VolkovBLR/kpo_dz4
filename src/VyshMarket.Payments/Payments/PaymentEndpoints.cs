using VyshMarket.Contracts;
using VyshMarket.Payments.Data;

namespace VyshMarket.Payments.Payments;

public sealed record TopUpRequest(decimal Amount);

public sealed record BalanceResponse(Guid AccountId, Guid UserId, decimal Balance);

public static class PaymentEndpoints
{
    public static void MapPaymentEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/payments");

        group.MapPost("/accounts", async (HttpRequest request, AccountService accounts, CancellationToken cancellationToken) =>
        {
            if (UserHeaders.Read(request) is not Guid userId)
                return UserHeaders.Missing();

            var account = await accounts.CreateAsync(userId, cancellationToken);
            return account is null
                ? Results.Conflict(new ApiError("У пользователя уже есть счёт."))
                : Results.Created("/api/payments/accounts/balance", ToBalance(account));
        });

        group.MapPost("/accounts/topup", async (TopUpRequest? body, HttpRequest request, AccountService accounts, CancellationToken cancellationToken) =>
        {
            if (UserHeaders.Read(request) is not Guid userId)
                return UserHeaders.Missing();

            if (body is null || !Money.TryToCents(body.Amount, out var cents))
                return Results.BadRequest(new ApiError("Сумма пополнения должна быть больше нуля и содержать не больше двух знаков после запятой."));

            var account = await accounts.TopUpAsync(userId, cents, cancellationToken);
            return account is null
                ? Results.NotFound(new ApiError("Счёт не найден. Сначала создайте его."))
                : Results.Ok(ToBalance(account));
        });

        group.MapGet("/accounts/balance", async (HttpRequest request, AccountService accounts, CancellationToken cancellationToken) =>
        {
            if (UserHeaders.Read(request) is not Guid userId)
                return UserHeaders.Missing();

            var account = await accounts.FindAsync(userId, cancellationToken);
            return account is null
                ? Results.NotFound(new ApiError("Счёт не найден."))
                : Results.Ok(ToBalance(account));
        });
    }

    public static BalanceResponse ToBalance(Account account) =>
        new(account.Id, account.UserId, Money.ToDecimal(account.BalanceCents));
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
