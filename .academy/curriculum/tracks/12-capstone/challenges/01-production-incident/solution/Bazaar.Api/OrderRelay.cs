using System.Diagnostics;
using Npgsql;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

sealed class OrderRelay(OrderStatusStore orders, IConfiguration configuration, ILogger<OrderRelay> logger) : BackgroundService
{
    private static readonly ActivitySource Tracing = new("Bazaar.Api");
    private readonly ConnectionFactory broker = new()
    {
        Uri = new Uri(configuration.GetConnectionString("messaging")
            ?? throw new InvalidOperationException("The order broker is not configured.")),
        RequestedConnectionTimeout = TimeSpan.FromSeconds(1),
        AutomaticRecoveryEnabled = false,
    };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await orders.NextPublicationAsync(stoppingToken) is { } pending)
                {
                    ActivityContext.TryParse(pending.TraceParent, pending.TraceState, isRemote: true, out var parent);
                    using var activity = Tracing.StartActivity("order publish", ActivityKind.Producer, parent);
                    if (await TryPublishAsync(new(pending.OrderId, pending.ProductId, pending.Quantity), stoppingToken))
                    {
                        await orders.MarkPublishedAsync(pending.OrderId, stoppingToken);
                        continue;
                    }
                }
            }
            catch (NpgsqlException ex) when (ex.IsTransient && !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Couldn't read or update the order outbox; will retry");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(300), stoppingToken);
        }
    }

    public async Task<bool> TryPublishAsync(OrderEndpoints.OrderPlaced order, CancellationToken ct)
    {
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct);
        attempt.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            await using var connection = await broker.CreateConnectionAsync(attempt.Token);
            await OrderEndpoints.PublishAsync(connection, order, attempt.Token);
            return true;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is IOException or BrokerUnreachableException or OperationInterruptedException or PublishException or OperationCanceledException)
        {
            logger.LogWarning("Order {OrderId} was not confirmed ({Reason})", order.OrderId, ex.GetType().Name);
            return false;
        }
    }
}
