namespace Dungeon.Application.Ports;

/// <summary>
/// Another service did not answer. What it was asked may still have been done: the caller
/// retries with the same command id.
/// </summary>
public sealed class ServiceUnavailableException(string service, Exception? innerException = null)
    : Exception($"{service} is unavailable. Try again in a moment.", innerException);
