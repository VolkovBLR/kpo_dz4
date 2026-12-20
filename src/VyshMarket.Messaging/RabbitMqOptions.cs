namespace VyshMarket.Messaging;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string User { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string Exchange { get; set; } = "vyshmarket";
}

public static class QueueNames
{
    public const string PaymentRequests = "payments.order-payment-requested";
    public const string PaymentResults = "orders.payment-completed";
}
