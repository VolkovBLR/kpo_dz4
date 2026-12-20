using VyshMarket.Contracts;
using VyshMarket.Messaging;
using VyshMarket.Orders.Orders;

namespace VyshMarket.Orders.Messaging;

public sealed class PaymentResultHandler : IQueueHandler
{
    public string QueueName => QueueNames.PaymentResults;
    public string RoutingKey => RoutingKeys.OrderPaymentCompleted;

    public async Task HandleAsync(IServiceProvider services, string payload, CancellationToken cancellationToken)
    {
        var result = JsonText.Deserialize<OrderPaymentCompleted>(payload);
        var orders = services.GetRequiredService<OrderService>();
        await orders.ApplyPaymentResultAsync(result, cancellationToken);
    }
}
