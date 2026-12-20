using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace VyshMarket.Messaging;

public interface IMessagePublisher
{
    Task PublishAsync(string routingKey, Guid messageId, string payload, CancellationToken cancellationToken);
}

public sealed class RabbitMqPublisher : IMessagePublisher, IDisposable
{
    private readonly IOptions<RabbitMqOptions> _options;
    private readonly ILogger<RabbitMqPublisher> _logger;
    private readonly object _sync = new();
    private IConnection? _connection;
    private IModel? _channel;

    public RabbitMqPublisher(IOptions<RabbitMqOptions> options, ILogger<RabbitMqPublisher> logger)
    {
        _options = options;
        _logger = logger;
    }

    public Task PublishAsync(string routingKey, Guid messageId, string payload, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var body = Encoding.UTF8.GetBytes(payload);

        lock (_sync)
        {
            EnsureChannel();
            var properties = _channel!.CreateBasicProperties();
            properties.Persistent = true;
            properties.MessageId = messageId.ToString();
            properties.ContentType = "application/json";
            properties.Type = routingKey;
            properties.DeliveryMode = 2;

            _channel.BasicPublish(_options.Value.Exchange, routingKey, properties, body);
            if (!_channel.WaitForConfirms(TimeSpan.FromSeconds(10)))
                throw new InvalidOperationException($"Брокер не подтвердил сообщение {messageId}.");
        }

        _logger.LogInformation("Опубликовано {RoutingKey} {MessageId}", routingKey, messageId);
        return Task.CompletedTask;
    }

    private void EnsureChannel()
    {
        if (_channel is { IsOpen: true })
            return;

        _channel?.Dispose();
        _connection?.Dispose();

        var options = _options.Value;
        var factory = new ConnectionFactory
        {
            HostName = options.Host,
            Port = options.Port,
            UserName = options.User,
            Password = options.Password,
            DispatchConsumersAsync = true,
            AutomaticRecoveryEnabled = false
        };

        _connection = factory.CreateConnection();
        _channel = _connection.CreateModel();
        _channel.ConfirmSelect();
        _channel.ExchangeDeclare(options.Exchange, ExchangeType.Topic, durable: true, autoDelete: false);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _channel?.Dispose();
            _connection?.Dispose();
        }
    }
}
