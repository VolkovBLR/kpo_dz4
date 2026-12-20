using System.Text.Json;

namespace VyshMarket.Contracts;

public static class RoutingKeys
{
    public const string OrderPaymentRequested = "order.payment.requested";
    public const string OrderPaymentCompleted = "order.payment.completed";
}

public static class OrderStatuses
{
    public const string New = "NEW";
    public const string Finished = "FINISHED";
    public const string Cancelled = "CANCELLED";
}

public static class PaymentReasons
{
    public const string AccountNotFound = "AccountNotFound";
    public const string InsufficientFunds = "InsufficientFunds";
}

public static class LedgerKinds
{
    public const string Credit = "credit";
    public const string Debit = "debit";
}

public sealed record ApiError(string Error);

public sealed record OrderPaymentRequested(Guid MessageId, Guid OrderId, Guid UserId, long AmountCents);

public sealed record OrderPaymentCompleted(
    Guid MessageId,
    Guid OrderId,
    Guid UserId,
    bool Success,
    string? Reason);

public static class Money
{
    public const long MaxCents = 100_000_000_00L;

    public static bool TryToCents(decimal amount, out long cents)
    {
        cents = 0;
        if (amount <= 0 || amount > MaxCents / 100m)
            return false;

        if (decimal.Round(amount, 2, MidpointRounding.AwayFromZero) != amount)
            return false;

        cents = decimal.ToInt64(amount * 100m);
        return cents > 0;
    }

    public static decimal ToDecimal(long cents) => cents / 100m;
}

public static class JsonText
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, Options)
        ?? throw new JsonException("Пустое тело сообщения.");
}
