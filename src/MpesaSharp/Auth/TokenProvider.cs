using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using MpesaSharp.Internal;

namespace MpesaSharp.Auth;

/// <summary>Hands out tokens, making sure that concurrent callers cause one token request rather than many.</summary>
internal sealed class TokenProvider(IMpesaTokenStore store, TimeProvider time)
{
    /// <summary>Tokens are replaced a little early so that none expires on its way to Safaricom.</summary>
    private static readonly TimeSpan SafetyMargin = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();

    /// <param name="options">The app whose token is wanted.</param>
    /// <param name="rejected">A token that Safaricom just refused, so it must not be returned again.</param>
    /// <param name="fetch">Asks Safaricom for a new token.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public async Task<string> GetAsync(
        MpesaOptions options,
        string? rejected,
        Func<CancellationToken, Task<(string Token, TimeSpan Lifetime)>> fetch,
        CancellationToken cancellationToken)
    {
        var key = KeyFor(options);
        if (await FindUsableAsync().ConfigureAwait(false) is { } token)
            return token;

        var gate = _locks.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Another caller, or another server sharing the store, may have refreshed it while this one waited.
            if (await FindUsableAsync().ConfigureAwait(false) is { } refreshed)
                return refreshed;

            var (value, lifetime) = await fetch(cancellationToken).ConfigureAwait(false);
            await store.SetAsync(key, new MpesaAccessToken(value, time.GetUtcNow() + lifetime), cancellationToken).ConfigureAwait(false);
            return value;
        }
        finally
        {
            gate.Release();
        }

        async ValueTask<string?> FindUsableAsync() =>
            await store.GetAsync(key, cancellationToken).ConfigureAwait(false) is { } found
            && found.Value != rejected
            && found.ExpiresAt - SafetyMargin > time.GetUtcNow()
                ? found.Value
                : null;
    }

    /// <summary>
    /// The secret is part of the hash so that a client set up with a wrong secret can never pick up
    /// the token of one set up with the right secret.
    /// </summary>
    private static string KeyFor(MpesaOptions options)
    {
        var identity = $"{options.ResolveBaseAddress()}|{options.ConsumerKey}|{options.ConsumerSecret}";
        return "mpesasharp:token:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }
}
