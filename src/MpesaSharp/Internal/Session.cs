using System.Text.Json;
using System.Text.Json.Nodes;
using MpesaSharp.Auth;
using MpesaSharp.Callbacks;

namespace MpesaSharp.Internal;

/// <summary>Everything the API classes of one client share.</summary>
internal sealed class Session(string name, MpesaOptions options, MpesaCallbackUrls callbacks, Transport transport, TimeProvider time)
{
    private string? _credential;

    public string Name => name;
    public MpesaOptions Options => options;
    public DateTimeOffset Now => time.GetUtcNow();
    public TimeProvider Time => time;

    public string ShortCode => Need(options.ShortCode, nameof(MpesaOptions.ShortCode));
    public string PayoutShortCode => options.PayoutShortCode ?? Need(options.ShortCode, nameof(MpesaOptions.ShortCode));
    public string Initiator => Need(options.InitiatorName, nameof(MpesaOptions.InitiatorName));

    public string Credential => _credential ??= !string.IsNullOrWhiteSpace(options.SecurityCredential)
        ? options.SecurityCredential
        : SecurityCredential.Encrypt(
            Need(options.InitiatorPassword, $"{nameof(MpesaOptions.InitiatorPassword)} (or {nameof(MpesaOptions.SecurityCredential)})"),
            options.Environment,
            options.CertificatePath);

    public string Need(string? value, string setting) => string.IsNullOrWhiteSpace(value)
        ? throw new MpesaConfigurationException($"This call needs {setting}, but it is not set for the M-Pesa client '{name}'.")
        : value.Trim();

    public string Callback(MpesaCallbackKind kind, string? overrideUrl = null, bool timeout = false) =>
        string.IsNullOrWhiteSpace(overrideUrl) ? callbacks.Build(name, kind, timeout) : overrideUrl;

    public Task<JsonElement> SendAsync(
        string path, JsonNode body, CallKind kind, CancellationToken cancellationToken, (string, string)? header = null) =>
        transport.PostAsync(options, path, body, kind, header, cancellationToken);

    /// <summary>Sends a request whose result comes later by callback, and reads the acknowledgement.</summary>
    public async Task<MpesaAcknowledgement> SendAsyncRequestAsync(
        string path, JsonObject body, CallKind kind, CancellationToken cancellationToken) =>
        MpesaAcknowledgement.Read(await SendAsync(path, body, kind, cancellationToken).ConfigureAwait(false));

    /// <summary>The fields that every initiator-based API starts with.</summary>
    public JsonObject InitiatorBody(string commandId) => new()
    {
        ["Initiator"] = Initiator,
        ["SecurityCredential"] = Credential,
        ["CommandID"] = commandId,
    };
}
