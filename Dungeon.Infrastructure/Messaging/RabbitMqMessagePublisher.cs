using Dungeon.Application.Features.EncounterUseCase.ResolveEncounter;
using Dungeon.Domain.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Dungeon.Infrastructure.Messaging;

/// <summary>
/// Publishes the outbox rows to RabbitMQ with publisher confirms. Use cases never publish
/// directly: they save an <see cref="OutboxMessage"/> in their transaction (ADR-GLOB-005).
/// </summary>
public sealed class RabbitMqMessagePublisher(
    IOptions<RabbitMqOptions> options,
    ILogger<RabbitMqMessagePublisher> logger
)
{
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(15);

    public async Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(PublishTimeout);
        CancellationToken publishToken = timeout.Token;

        RabbitMqOptions settings = options.Value;
        ConnectionFactory factory = CreateConnectionFactory(settings);
        factory.AutomaticRecoveryEnabled = false;
        factory.RequestedConnectionTimeout = PublishTimeout;
        factory.HandshakeContinuationTimeout = PublishTimeout;
        factory.ContinuationTimeout = PublishTimeout;

        await using IConnection connection = await factory.CreateConnectionAsync(publishToken);
        await using IChannel channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(
                publisherConfirmationsEnabled: true,
                publisherConfirmationTrackingEnabled: true
            ),
            cancellationToken: publishToken
        );
        // The collection exchange has a wildcard binding for GameEventEnvelope only.
        string exchange =
            message.RoutingKey == CombatResolvedMessage.RoutingKey
                ? settings.ProgressionExchangeName
                : settings.ExchangeName;
        await DeclareExchangeAsync(channel, exchange, publishToken);

        string messageId = message.MessageId.ToString("D");
        var properties = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/x-protobuf",
            MessageId = messageId,
        };
        await channel.BasicPublishAsync(
            exchange,
            message.RoutingKey,
            mandatory: true,
            basicProperties: properties,
            body: message.Body,
            cancellationToken: publishToken
        );

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation(
                "Confirmed publication of {RoutingKey} with message {MessageId}",
                message.RoutingKey,
                messageId
            );
        }
    }

    private static ConnectionFactory CreateConnectionFactory(RabbitMqOptions settings) =>
        new()
        {
            HostName = settings.HostName,
            Port = settings.Port,
            VirtualHost = settings.VirtualHost,
            UserName = settings.UserName,
            Password = settings.Password,
        };

    private static Task DeclareExchangeAsync(
        IChannel channel,
        string exchangeName,
        CancellationToken cancellationToken
    ) =>
        channel.ExchangeDeclareAsync(
            exchangeName,
            ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken
        );
}
