using Grpc.Core;
using Grpc.Core.Interceptors;
using Serilog.Context;

namespace Dungeon.Presentation.Grpc.Interceptors;

/// <summary>
/// Preserves the caller's correlation ID, and its causation ID when one is sent, and makes
/// them available to structured gRPC logs (ADR-GLOB-009).
/// </summary>
public sealed class CorrelationIdInterceptor : Interceptor
{
    private const string CorrelationIdHeader = "x-correlation-id";
    private const string CausationIdHeader = "x-causation-id";

    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request,
        ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation
    )
    {
        string correlationId = GetHeader(context.RequestHeaders, CorrelationIdHeader)
            ?? Guid.NewGuid().ToString();
        context.ResponseTrailers.Add(CorrelationIdHeader, correlationId);

        // The message that caused this call, when the caller is reacting to one.
        string? causationId = GetHeader(context.RequestHeaders, CausationIdHeader);
        if (causationId is not null)
        {
            context.ResponseTrailers.Add(CausationIdHeader, causationId);
        }

        using (LogContext.PushProperty("CorrelationId", correlationId))
        using (LogContext.PushProperty("CausationId", causationId))
        {
            return await continuation(request, context);
        }
    }

    private static string? GetHeader(Metadata headers, string key)
    {
        string? value = headers.GetValue(key);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
