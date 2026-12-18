using System.IO.Compression;
using Dungeon.Application.Services;
using Dungeon.Presentation.Extensions.LogExtension;
using Dungeon.Presentation.Grpc.Interceptors;
using Dungeon.Presentation.Hubs;
using Dungeon.Presentation.Middleware;
using Microsoft.AspNetCore.ResponseCompression;
using Serilog;
using Serilog.Templates;
using StackExchange.Redis;

namespace Dungeon.Presentation.Extensions;

public static class BuilderExtension
{
    private const string ConsoleJsonTemplate =
        """
            { {
                timestamp: @t,
                level: level,
                service: 'dungeon-backend',
                origin: 'backend',
                message: @m,
                properties: Rest(),
                exception: if @x is not null then {
                    type: TypeOf(@x),
                    message: Inspect(@x).Message,
                    stack: Inspect(@x).StackTrace
                } else undefined()
            } }
            """ + "\n";

    /// <summary>
    /// Lets a frontend dev server on another port call the service directly. Browsers
    /// normally reach services through the API Gateway, which owns CORS (ADR-GLOB-003):
    /// the policy is only applied in Development, for the origins in Cors:AllowedOrigins.
    /// </summary>
    public const string LocalFrontendsCorsPolicy = "LocalFrontends";

    public static WebApplicationBuilder ConfigureApi(this WebApplicationBuilder builder)
    {
        string[] allowedOrigins = builder
            .Configuration.GetSection("Cors:AllowedOrigins")
            .Get<string[]>()
            ?? [];
        builder.Services.AddCors(options =>
            options.AddPolicy(LocalFrontendsCorsPolicy, policy =>
                policy
                    .WithOrigins(allowedOrigins)
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    // The SignalR client negotiates with credentials by default.
                    .AllowCredentials()
                    .WithExposedHeaders("X-Correlation-Id")
            )
        );

        // A dungeon floor is ~13 KB of JSON, mostly repeated wall and void characters:
        // compressed, it weighs under 2 KB. Responses hold no secret next to attacker-controlled
        // input, so compressing over HTTPS does not open a BREACH-style leak.
        builder.Services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat([
                "application/problem+json",
            ]);
        });
        // Optimal instead of the default Fastest: 30% smaller for well under a millisecond.
        builder.Services.Configure<BrotliCompressionProviderOptions>(options =>
            options.Level = CompressionLevel.Optimal
        );
        builder.Services.Configure<GzipCompressionProviderOptions>(options =>
            options.Level = CompressionLevel.Optimal
        );

        builder.Services.AddControllers();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddOpenApi();
        builder.Services.AddHealthChecks();
        builder.Services.AddGrpc(options =>
        {
            options.Interceptors.Add<CorrelationIdInterceptor>();
            options.Interceptors.Add<GrpcExceptionInterceptor>();
        });
        var signalR = builder.Services.AddSignalR();
        // The gate countdown is also played by a timer; off for tests, which play it by hand.
        if (builder.Configuration.GetValue("GateTimer:Enabled", true))
            builder.Services.AddHostedService<GateTimerWorker>();
        string? redisConnectionString = builder.Configuration.GetConnectionString("Redis");
        if (!string.IsNullOrWhiteSpace(redisConnectionString))
        {
            signalR.AddStackExchangeRedis(redisConnectionString, options =>
                options.Configuration.ChannelPrefix = RedisChannel.Literal(
                    "lantern:dungeon:signalr"
                )
            );
        }
        builder.Services.Configure<DungeonHubOptions>(
            builder.Configuration.GetSection(DungeonHubOptions.SectionName)
        );
        DungeonHubOptions hubOptions = builder
            .Configuration.GetSection(DungeonHubOptions.SectionName)
            .Get<DungeonHubOptions>()
            ?? new DungeonHubOptions();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hubOptions.ReconnectionGraceSeconds);
        builder.Services.AddSingleton(
            new PresenceRules(TimeSpan.FromSeconds(hubOptions.ReconnectionGraceSeconds))
        );

        ConfigureLogger(builder);

        builder.Services.AddTransient<ExceptionHandlingMiddleware>();
        builder.Services.AddTransient<CorrelationIdInterceptor>();
        builder.Services.AddTransient<GrpcExceptionInterceptor>();
        builder.Services.AddHttpClient();

        return builder;
    }

    public static void EnsureRedisBackplaneConfigured(this WebApplication app)
    {
        if (
            app.Environment.IsProduction()
            && string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString("Redis"))
        )
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Redis is required in Production for the SignalR backplane."
            );
        }
    }

    private static void ConfigureLogger(WebApplicationBuilder builder)
    {
        builder.Host.UseSerilog(
            (context, loggerConfiguration) =>
            {
                loggerConfiguration
                    .ReadFrom.Configuration(context.Configuration)
                    .Enrich.FromLogContext()
                    .Enrich.With<LowercaseLevelEnricher>()
                    .Enrich.With<SensitiveDataEnricher>()
                    .Destructure.With<IgnoreLoggingDestructuringPolicy>()
                    .WriteTo.Console(new ExpressionTemplate(ConsoleJsonTemplate));
            },
            preserveStaticLogger: true
        );
    }
}
