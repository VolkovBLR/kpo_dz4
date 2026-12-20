using VyshMarket.Contracts;
using VyshMarket.Messaging;
using VyshMarket.Payments.Payments;

namespace VyshMarket.Payments.Messaging;

public sealed class PaymentRequestedHandler : IQueueHandler
{
    public string QueueName => QueueNames.PaymentRequests;
    public string RoutingKey => RoutingKeys.OrderPaymentRequested;

    public async Task HandleAsync(IServiceProvider services, string payload, CancellationToken cancellationToken)
    {
        var request = JsonText.Deserialize<OrderPaymentRequested>(payload);
        var processor = services.GetRequiredService<PaymentRequestProcessor>();
        await processor.HandleAsync(request, cancellationToken);
    }
}
