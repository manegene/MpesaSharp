using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;

namespace MpesaSharp.Auth;

/// <summary>An OAuth access token and when it stops working.</summary>
/// <param name="Value">The bearer token.</param>
/// <param name="ExpiresAt">When Safaricom will stop accepting it.</param>
public sealed record MpesaAccessToken(string Value, DateTimeOffset ExpiresAt)
{
    /// <inheritdoc />
    public override string ToString() => $"MpesaAccessToken (expires {ExpiresAt:u})";
}

/// <summary>
/// Keeps access tokens between calls. Asking Safaricom for a new token cancels the previous one, so all
/// instances of an app that use the same consumer key must share a store.
/// </summary>
public interface IMpesaTokenStore
{
    /// <summary>Returns the stored token, or null.</summary>
    ValueTask<MpesaAccessToken?> GetAsync(string key, CancellationToken cancellationToken);

    /// <summary>Stores a token, replacing any earlier one.</summary>
    ValueTask SetAsync(string key, MpesaAccessToken token, CancellationToken cancellationToken);
}

/// <summary>The default store. Right for an app that runs as a single instance.</summary>
internal sealed class MemoryTokenStore : IMpesaTokenStore
{
    private readonly ConcurrentDictionary<string, MpesaAccessToken> _tokens = new();

    public ValueTask<MpesaAccessToken?> GetAsync(string key, CancellationToken cancellationToken) =>
        ValueTask.FromResult(_tokens.GetValueOrDefault(key));

    public ValueTask SetAsync(string key, MpesaAccessToken token, CancellationToken cancellationToken)
    {
        _tokens[key] = token;
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Shares tokens through the app's <see cref="IDistributedCache"/> (Redis, SQL Server and so on). If the cache
/// is down it falls back to memory, so a cache outage does not stop payments.
/// </summary>
internal sealed partial class DistributedTokenStore(IDistributedCache cache, ILogger<DistributedTokenStore> logger) : IMpesaTokenStore
{
    private readonly MemoryTokenStore _fallback = new();

    public async ValueTask<MpesaAccessToken?> GetAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var text = await cache.GetStringAsync(key, cancellationToken).ConfigureAwait(false);
            return text?.Split('|', 2) is [var seconds, var value]
                && long.TryParse(seconds, NumberStyles.None, CultureInfo.InvariantCulture, out var expires)
                    ? new MpesaAccessToken(value, DateTimeOffset.FromUnixTimeSeconds(expires))
                    : null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogCacheFailed(e);
            return await _fallback.GetAsync(key, cancellationToken).ConfigureAwait(false);
        }
    }

    public async ValueTask SetAsync(string key, MpesaAccessToken token, CancellationToken cancellationToken)
    {
        await _fallback.SetAsync(key, token, cancellationToken).ConfigureAwait(false);
        try
        {
            await cache.SetStringAsync(
                key,
                $"{token.ExpiresAt.ToUnixTimeSeconds()}|{token.Value}",
                new DistributedCacheEntryOptions { AbsoluteExpiration = token.ExpiresAt },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogCacheFailed(e);
        }
    }

    [LoggerMessage(LogLevel.Warning, "The distributed cache failed, so M-Pesa tokens are being kept in memory for now")]
    private partial void LogCacheFailed(Exception exception);
}
