using System.Text.Json;
using System.Text.Json.Nodes;
using MpesaSharp.Auth;
using MpesaSharp.Callbacks;
using MpesaSharp.Internal;
using Microsoft.Extensions.Options;

namespace MpesaSharp;

/// <summary>Talks to M-Pesa for one Daraja app. Safe to use from many threads at once.</summary>
public interface IMpesaClient
{
    /// <summary>The name this client was set up under. It is part of its callback URLs.</summary>
    string Name { get; }

    /// <summary>STK Push: prompt a customer to pay.</summary>
    IStkApi Stk { get; }
    /// <summary>Payments customers make to your pay bill or till themselves.</summary>
    IC2BApi C2B { get; }
    /// <summary>Send money to people.</summary>
    IB2CApi B2C { get; }
    /// <summary>Pay other businesses.</summary>
    IB2BApi B2B { get; }
    /// <summary>Balances, transaction status, reversals and tax.</summary>
    IAccountApi Account { get; }
    /// <summary>QR codes.</summary>
    IQrApi Qr { get; }
    /// <summary>M-Pesa Ratiba standing orders.</summary>
    IStandingOrderApi StandingOrders { get; }
    /// <summary>Fetch recent payments, to catch any you missed.</summary>
    IPullTransactionsApi PullTransactions { get; }
    /// <summary>Invoices by SMS.</summary>
    IBillManagerApi BillManager { get; }
    /// <summary>Pay with Bonga points.</summary>
    IBongaApi Bonga { get; }
    /// <summary>Number, ID and SIM swap checks.</summary>
    IIdentityApi Identity { get; }

    /// <summary>
    /// Calls a Daraja endpoint this library does not cover yet. It is signed in and fails the same way as the rest,
    /// and is never retried for you.
    /// </summary>
    /// <param name="path">The path after the host, such as <c>mpesa/new-api/v1/request</c>.</param>
    /// <param name="body">The JSON to send.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task<JsonElement> PostAsync(string path, JsonNode body, CancellationToken cancellationToken = default);
}

/// <summary>Gives you clients when you work with more than one short code or Daraja app.</summary>
public interface IMpesaClientFactory
{
    /// <summary>The name that <c>AddMpesa</c> gives to the main client.</summary>
    const string DefaultName = "default";

    /// <summary>Returns a client that was set up at startup.</summary>
    IMpesaClient Get(string name = DefaultName);

    /// <summary>
    /// Makes a client from settings you loaded yourself, for example one per shop from your database. This is cheap, so
    /// make one whenever you need it. Tokens are still shared between clients that use the same consumer key.
    /// </summary>
    /// <param name="name">Letters, digits, '-' and '_'. Callbacks carry this name, so use the shop's id.</param>
    /// <param name="options">The settings.</param>
    IMpesaClient Create(string name, MpesaOptions options);
}

internal sealed class MpesaClient(Session session) : IMpesaClient
{
    public string Name => session.Name;
    public IStkApi Stk { get; } = new StkApi(session);
    public IC2BApi C2B { get; } = new C2BApi(session);
    public IB2CApi B2C { get; } = new B2CApi(session);
    public IB2BApi B2B { get; } = new B2BApi(session);
    public IAccountApi Account { get; } = new AccountApi(session);
    public IQrApi Qr { get; } = new QrApi(session);
    public IStandingOrderApi StandingOrders { get; } = new StandingOrderApi(session);
    public IPullTransactionsApi PullTransactions { get; } = new PullTransactionsApi(session);
    public IBillManagerApi BillManager { get; } = new BillManagerApi(session);
    public IBongaApi Bonga { get; } = new BongaApi(session);
    public IIdentityApi Identity { get; } = new IdentityApi(session);

    public Task<JsonElement> PostAsync(string path, JsonNode body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        // An absolute URL would carry the access token to some other host.
        if (path.Contains("://", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
            throw new MpesaValidationException("Give only the path, without the host.");

        return session.SendAsync(path.TrimStart('/'), body, CallKind.ChangesSomething, cancellationToken);
    }
}

internal sealed class MpesaClientFactory(
    IOptionsMonitor<MpesaOptions> options,
    MpesaCallbackUrls callbacks,
    Transport transport,
    TimeProvider time) : IMpesaClientFactory
{
    public IMpesaClient Get(string name) => Create(name, options.Get(name));

    public IMpesaClient Create(string name, MpesaOptions settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (name is not { Length: > 0 and <= 64 } || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new MpesaConfigurationException($"'{name}' cannot be used as a client name. Use up to 64 letters, digits, '-' or '_'.");

        if (string.IsNullOrWhiteSpace(settings.ConsumerKey) || string.IsNullOrWhiteSpace(settings.ConsumerSecret))
            throw new MpesaConfigurationException($"The M-Pesa client '{name}' has no ConsumerKey or ConsumerSecret. Was it set up with AddMpesa or AddClient?");

        return new MpesaClient(new Session(name, settings, callbacks, transport, time));
    }
}
