using Dungeon.Application.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Dungeon.Infrastructure.Messaging;

public static class MessagingServiceRegistration
{
    public static IServiceCollection AddMessaging(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        RabbitMqOptions options = configuration
            .GetSection(RabbitMqOptions.SectionName)
            .Get<RabbitMqOptions>()
            ?? new RabbitMqOptions();
        Validate(options);
        services.AddSingleton(Options.Create(options));

        if (!options.Enabled)
            return services.AddSingleton<IMessagePublisher, NoOpMessagePublisher>();

        return services
            .AddSingleton<RabbitMqMessagePublisher>()
            .AddSingleton<IMessagePublisher>(provider =>
                provider.GetRequiredService<RabbitMqMessagePublisher>()
            )
            .AddScoped<OutboxDispatcher>()
            .AddHostedService<OutboxPublisherWorker>();
    }

    private static void Validate(RabbitMqOptions options)
    {
        // Refuse to start rather than fall back on a default password: a deployment that
        // forgot its secret must fail at once, not connect with well-known credentials.
        if (options.Enabled && string.IsNullOrWhiteSpace(options.Password))
        {
            throw new InvalidOperationException("RabbitMq:Password is required when enabled.");
        }

        if (options.Port is < 1 or > 65535)
        {
            throw new InvalidOperationException("RabbitMq:Port must be between 1 and 65535.");
        }

        if (
            string.IsNullOrWhiteSpace(options.HostName)
            || string.IsNullOrWhiteSpace(options.ExchangeName)
            || string.IsNullOrWhiteSpace(options.ProgressionExchangeName)
        )
        {
            throw new InvalidOperationException(
                "RabbitMq:HostName, RabbitMq:ExchangeName and RabbitMq:ProgressionExchangeName are required."
            );
        }
    }
}
