using System.Security.Cryptography;
using System.Text;

namespace MpesaSharp.Callbacks;

/// <summary>The kinds of message Safaricom sends back.</summary>
public enum MpesaCallbackKind
{
    /// <summary>Outcome of an STK Push.</summary>
    Stk,
    /// <summary>Safaricom asks whether to accept a pay bill or till payment.</summary>
    C2BValidation,
    /// <summary>A pay bill or till payment was completed.</summary>
    C2BConfirmation,
    /// <summary>Outcome of a B2C or Pochi payout.</summary>
    Payout,
    /// <summary>Outcome of a B2B payment.</summary>
    B2B,
    /// <summary>Outcome of a tax payment to KRA.</summary>
    Tax,
    /// <summary>Your account balances.</summary>
    AccountBalance,
    /// <summary>Details of a transaction you asked about.</summary>
    TransactionStatus,
    /// <summary>Outcome of a reversal.</summary>
    Reversal,
    /// <summary>Outcome of a B2B Express Checkout prompt.</summary>
    B2BExpress,
    /// <summary>Outcome of a Ratiba standing order request.</summary>
    StandingOrder,
    /// <summary>A payment pushed by Bill Manager.</summary>
    BillManager,
    /// <summary>Notifications for the Pull Transactions API.</summary>
    PullTransactions,
}

/// <summary>Builds and checks callback URLs of the form <c>{base}{prefix}/{client}/{token}/{kind}</c>.</summary>
public sealed class MpesaCallbackUrls(MpesaCallbackOptions options)
{
    private static readonly string[] WordsSafaricomRefuses = ["m-pesa", "mpesa", "safaricom", "exec", "exe", "cmd", "sql", "query"];

    /// <summary>The URL Safaricom should post this kind of callback to.</summary>
    /// <param name="clientName">The client that makes the request.</param>
    /// <param name="kind">What will be posted.</param>
    /// <param name="timeout">True for the queue timeout URL of the same API.</param>
    public string Build(string clientName, MpesaCallbackKind kind, bool timeout = false)
    {
        if (string.IsNullOrWhiteSpace(options.BaseUrl))
        {
            throw new MpesaConfigurationException(
                "No callback URL is set up. Set Mpesa:Callbacks:BaseUrl to the public address of your app, or pass a URL on the request.");
        }

        return $"{options.BaseUrl.TrimEnd('/')}{Prefix}/{clientName}/{TokenFor(clientName)}/{Segment(kind)}{(timeout ? "/timeout" : "")}";
    }

    /// <summary>The token that proves a callback came through a URL this app handed out.</summary>
    public string TokenFor(string clientName)
    {
        if (options.Secret is not { Length: >= 16 } secret)
        {
            throw new MpesaConfigurationException(
                "Set Mpesa:Callbacks:Secret to a random string of at least 16 characters. It keeps strangers from faking payment callbacks.");
        }

        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(clientName));
        return Convert.ToHexStringLower(hash.AsSpan(0, 16));
    }

    /// <summary>Checks a token in constant time.</summary>
    public bool IsValid(string clientName, string? token) =>
        token is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(TokenFor(clientName)), Encoding.UTF8.GetBytes(token));

    internal string Prefix => "/" + options.PathPrefix.Trim('/');

    internal static string Segment(MpesaCallbackKind kind) => kind switch
    {
        MpesaCallbackKind.Stk => "stk",
        MpesaCallbackKind.C2BValidation => "c2b/validation",
        MpesaCallbackKind.C2BConfirmation => "c2b/confirmation",
        MpesaCallbackKind.Payout => "payout",
        MpesaCallbackKind.B2B => "b2b",
        MpesaCallbackKind.Tax => "tax",
        MpesaCallbackKind.AccountBalance => "balance",
        MpesaCallbackKind.TransactionStatus => "transaction",
        MpesaCallbackKind.Reversal => "reversal",
        MpesaCallbackKind.B2BExpress => "b2b-checkout",
        MpesaCallbackKind.StandingOrder => "standing-order",
        MpesaCallbackKind.BillManager => "bill-manager",
        MpesaCallbackKind.PullTransactions => "pull",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>C2B registration is hard to undo in production, so a URL Safaricom would refuse is caught first.</summary>
    internal static string CheckForC2B(string url) =>
        WordsSafaricomRefuses.FirstOrDefault(word => url.Contains(word, StringComparison.OrdinalIgnoreCase)) is { } word
            ? throw new MpesaValidationException($"Safaricom refuses C2B URLs that contain '{word}': {url}")
            : url;
}
