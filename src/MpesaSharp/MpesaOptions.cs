namespace MpesaSharp;

/// <summary>Which Daraja environment to call.</summary>
public enum MpesaEnvironment
{
    /// <summary>Safaricom's test environment. No real money moves.</summary>
    Sandbox,

    /// <summary>The live environment. Real money moves.</summary>
    Production,
}

/// <summary>
/// The credentials and numbers for one Daraja app. You only need to fill in what the APIs you call use:
/// a missing value throws an <see cref="MpesaConfigurationException"/> that names the setting.
/// </summary>
public sealed class MpesaOptions
{
    /// <summary>Sandbox (the default) or Production.</summary>
    public MpesaEnvironment Environment { get; set; } = MpesaEnvironment.Sandbox;

    /// <summary>Consumer key of your app on the Daraja portal. Always required.</summary>
    public string? ConsumerKey { get; set; }

    /// <summary>Consumer secret of your app on the Daraja portal. Always required.</summary>
    public string? ConsumerSecret { get; set; }

    /// <summary>Your pay bill number. If you collect on a till, this is the store (head office) number.</summary>
    public string? ShortCode { get; set; }

    /// <summary>Your till number, if you collect on Buy Goods. When set, STK Push pays this till.</summary>
    public string? TillNumber { get; set; }

    /// <summary>The Lipa na M-Pesa passkey. Needed for STK Push and STK status queries.</summary>
    public string? Passkey { get; set; }

    /// <summary>The short code that sends B2C and Pochi payouts, if it is not <see cref="ShortCode"/>.</summary>
    public string? PayoutShortCode { get; set; }

    /// <summary>Username of the API operator created on the M-Pesa organisation portal.</summary>
    public string? InitiatorName { get; set; }

    /// <summary>
    /// The API operator's plain password. The library encrypts it with Safaricom's public certificate.
    /// Passwords expire after 90 days on Safaricom's side.
    /// </summary>
    public string? InitiatorPassword { get; set; }

    /// <summary>
    /// The already encrypted initiator password. Set this instead of <see cref="InitiatorPassword"/>
    /// if you would rather not keep the plain password in your configuration.
    /// </summary>
    public string? SecurityCredential { get; set; }

    /// <summary>Path to a Safaricom certificate that should replace the one bundled with this library.</summary>
    public string? CertificatePath { get; set; }

    /// <summary>Your business name as other merchants know it. Shown in B2B Express Checkout prompts.</summary>
    public string? PartnerName { get; set; }

    /// <summary>The app key that Bill Manager returned when you opted in. Needed for bulk invoices.</summary>
    public string? BillManagerAppKey { get; set; }

    /// <summary>How long to wait for Safaricom to answer one request. Defaults to 60 seconds.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Overrides the Safaricom host. Useful for pointing tests at a fake server.</summary>
    public Uri? BaseAddress { get; set; }

    internal Uri ResolveBaseAddress() => BaseAddress ?? new Uri(Environment is MpesaEnvironment.Production
        ? "https://api.safaricom.co.ke/"
        : "https://sandbox.safaricom.co.ke/");
}

/// <summary>
/// Where Safaricom should send payment results. The library builds every callback URL from these values,
/// and <c>MapMpesaCallbacks()</c> in MpesaSharp.AspNetCore listens on the same URLs.
/// </summary>
public sealed class MpesaCallbackOptions
{
    /// <summary>The public address of your app, for example <c>https://shop.example.com</c>.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>
    /// A long random string that only you know (at least 16 characters). Safaricom does not sign its callbacks,
    /// so a token derived from this secret is put in each URL. Requests without the right token are refused.
    /// </summary>
    public string? Secret { get; set; }

    /// <summary>
    /// Path under which callbacks are received. Safaricom refuses C2B URLs that contain words such as
    /// "mpesa", "safaricom", "exe", "cmd", "sql" or "query", so avoid those here.
    /// </summary>
    public string PathPrefix { get; set; } = "/payments/callbacks";

    /// <summary>
    /// Only accept callbacks from these addresses or CIDR ranges. Empty (the default) accepts any address
    /// that presents the right token.
    /// </summary>
    public IList<string> AllowedNetworks { get; } = [];
}
