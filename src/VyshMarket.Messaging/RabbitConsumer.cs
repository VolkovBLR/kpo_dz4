using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace VyshMarket.Messaging;

public interface IQueueHandler
{
    string QueueName { get; }
    string RoutingKey { get; }
    Task HandleAsync(IServiceProvider services, string payload, CancellationToken cancellationToken);
}

public sealed class RabbitConsumer : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IReadOnlyCollection<IQueueHandler> _handlers;
    private readonly IOptions<RabbitMqOptions> _options;
    private readonly ILogger<RabbitConsumer> _logger;

    public RabbitConsumer(
        IServiceScopeFactory scopeFactory,
        IEnumerable<IQueueHandler> handlers,
        IOptions<RabbitMqOptions> options,
        ILogger<RabbitConsumer> logger)
    {
        _scopeFactory = scopeFactory;
        _handlers = handlers.ToArray();
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_handlers.Count == 0)
        {
            _logger.LogWarning("Нет обработчиков очередей");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Потребитель RabbitMQ переподключается");
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
    }

    private async Task ConsumeAsync(CancellationToken cancellationToken)
    {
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

        using var connection = factory.CreateConnection();
        var channels = new List<IModel>();
        try
        {
            foreach (var handler in _handlers)
            {
                var channel = connection.CreateModel();
                channels.Add(channel);
                channel.ExchangeDeclare(options.Exchange, ExchangeType.Topic, durable: true, autoDelete: false);
                channel.QueueDeclare(handler.QueueName, durable: true, exclusive: false, autoDelete: false);
                channel.QueueBind(handler.QueueName, options.Exchange, handler.RoutingKey);
                channel.BasicQos(0, 1, false);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.Received += (_, delivery) => OnReceivedAsync(channel, handler, delivery, cancellationToken);
                channel.BasicConsume(handler.QueueName, autoAck: false, consumer);
                _logger.LogInformation("Слушаем очередь {Queue}", handler.QueueName);
            }

            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = cancellationToken.Register(() => done.TrySetResult());
            connection.ConnectionShutdown += (_, _) => done.TrySetResult();
            await done.Task.WaitAsync(cancellationToken);
        }
        finally
        {
            foreach (var channel in channels)
            {
                try
                {
                    if (channel.IsOpen)
                        channel.Close();
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Канал уже закрыт");
                }

                channel.Dispose();
            }
        }
    }

    private async Task OnReceivedAsync(IModel channel, IQueueHandler handler, BasicDeliverEventArgs delivery, CancellationToken cancellationToken)
    {
        try
        {
            var payload = Encoding.UTF8.GetString(delivery.Body.Span);
            await using var scope = _scopeFactory.CreateAsyncScope();
            await handler.HandleAsync(scope.ServiceProvider, payload, cancellationToken);
            lock (channel)
                channel.BasicAck(delivery.DeliveryTag, false);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Сообщение {RoutingKey} отброшено: некорректный JSON", handler.RoutingKey);
            lock (channel)
                channel.BasicAck(delivery.DeliveryTag, false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Ошибка обработки {RoutingKey}, сообщение вернётся в очередь", handler.RoutingKey);
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            lock (channel)
                channel.BasicNack(delivery.DeliveryTag, false, requeue: true);
        }
    }
}
