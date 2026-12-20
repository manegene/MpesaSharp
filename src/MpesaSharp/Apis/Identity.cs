using System.Globalization;
using System.Text.Json.Nodes;
using MpesaSharp.Internal;

namespace MpesaSharp;

/// <summary>
/// Checks on who is behind a phone number. Safaricom charges for these and switches them on per app after an agreement:
/// ask apisupport@safaricom.co.ke.
/// </summary>
public interface IIdentityApi
{
    /// <summary>Checks whether a number is registered to an ID document.</summary>
    /// <returns>True when they match.</returns>
    Task<bool> NumberMatchesIdAsync(
        string phoneNumber, IdDocumentType documentType, string documentNumber, CancellationToken cancellationToken = default);

    /// <summary>Finds out when a SIM was last swapped. Safaricom only reports the last three months.</summary>
    Task<SimSwap> GetLastSimSwapAsync(string phoneNumber, CancellationToken cancellationToken = default);

    /// <summary>The IMSI API: the last swap, the registration date and a hash of the SIM's identity.</summary>
    Task<SimDetails> GetSimDetailsAsync(string phoneNumber, CancellationToken cancellationToken = default);

    /// <summary>B2C Hakikisha: looks up the masked name on a number, so that you can check it before a payout.</summary>
    /// <remarks>
    /// Safaricom does not publish this API's format. This follows another open source library and has not been tried
    /// against the real API.
    /// </remarks>
    Task<RegisteredName> GetRegisteredNameAsync(string phoneNumber, CancellationToken cancellationToken = default);
}

/// <summary>An ID document.</summary>
public enum IdDocumentType
{
    /// <summary>National ID card.</summary>
    NationalId = 1,
    /// <summary>Military ID.</summary>
    MilitaryId = 2,
    /// <summary>Passport.</summary>
    Passport = 5,
}

/// <summary>The last swap of a SIM.</summary>
/// <param name="LastSwapDate">When it was, or null if there was none in the last three months.</param>
public sealed record SimSwap(DateTimeOffset? LastSwapDate)
{
    /// <summary>True if the SIM was swapped in the last three months.</summary>
    public bool SwappedRecently => LastSwapDate is not null;
}

/// <summary>What the IMSI API knows about a SIM.</summary>
/// <param name="HashedImsi">A hash that changes when the SIM changes.</param>
/// <param name="LastSwapDate">When it was last swapped, or null if not in the last three months.</param>
/// <param name="Registered">The registration date, or Safaricom's message when the number is older than it reports.</param>
public sealed record SimDetails(string? HashedImsi, DateTimeOffset? LastSwapDate, string? Registered);

/// <summary>The masked name on an M-Pesa account.</summary>
/// <param name="FirstName">First name.</param>
/// <param name="MiddleName">Middle name.</param>
/// <param name="LastName">Last name.</param>
public sealed record RegisteredName(string? FirstName, string? MiddleName, string? LastName)
{
    /// <inheritdoc />
    public override string ToString() =>
        string.Join(' ', new[] { FirstName, MiddleName, LastName }.Where(n => !string.IsNullOrWhiteSpace(n)));
}

internal sealed class IdentityApi(Session session) : IIdentityApi
{
    public async Task<bool> NumberMatchesIdAsync(
        string phoneNumber, IdDocumentType documentType, string documentNumber, CancellationToken cancellationToken)
    {
        var json = await session.SendAsync("v1/KYC-validation/validateID", new JsonObject
        {
            ["requestRefID"] = Guid.NewGuid().ToString(),
            ["shortCode"] = session.ShortCode,
            ["msisdn"] = MpesaPhoneNumber.Normalize(phoneNumber),
            ["idType"] = ((int)documentType).ToString("00", CultureInfo.InvariantCulture),
            ["idNumber"] = Format.Required(documentNumber, nameof(documentNumber)),
        }, CallKind.ReadOnly, cancellationToken).ConfigureAwait(false);

        // Anything but these two codes is a failed check, which must not pass for "no match".
        return json.Text("responseCode") switch
        {
            "4000" => true,
            "4001" => false,
            var code => throw Replies.Refused("Mobile Number Validation", code, json.Text("responseMessage"), json),
        };
    }

    public async Task<SimSwap> GetLastSimSwapAsync(string phoneNumber, CancellationToken cancellationToken)
    {
        var json = await CheckAtiAsync("imsi/v2/checkATI", phoneNumber, cancellationToken).ConfigureAwait(false);
        return new SimSwap(SwapDate(json.Text("lastSwapDate")));
    }

    public async Task<SimDetails> GetSimDetailsAsync(string phoneNumber, CancellationToken cancellationToken)
    {
        var json = await CheckAtiAsync("imsi/v1/checkATI", phoneNumber, cancellationToken).ConfigureAwait(false);
        return new SimDetails(json.Text("imsi"), SwapDate(json.Text("lastSwapDate")), json.Text("msisdnRegistrationDate"));
    }

    public async Task<RegisteredName> GetRegisteredNameAsync(string phoneNumber, CancellationToken cancellationToken)
    {
        var json = await session.SendAsync("mpesa/b2c/hakikisha/v1/hakikisha", new JsonObject
        {
            ["header"] = new JsonObject
            {
                ["requestID"] = Guid.NewGuid().ToString(),
                ["timestamp"] = session.Now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            },
            ["body"] = new JsonObject
            {
                ["msisdn"] = MpesaPhoneNumber.Normalize(phoneNumber),
                ["shortcode"] = session.PayoutShortCode,
            },
        }, CallKind.ReadOnly, cancellationToken).ConfigureAwait(false);

        var header = json.Find("header") ?? json;
        return header.Text("status") is "200" && json.Find("body") is { } body
            ? new RegisteredName(body.Text("firstName"), body.Text("middleName"), body.Text("lastName"))
            : throw Replies.Refused("B2C Hakikisha", header.Text("status"), header.Text("message"), header);
    }

    private async Task<System.Text.Json.JsonElement> CheckAtiAsync(string path, string phoneNumber, CancellationToken cancellationToken)
    {
        var json = await session.SendAsync(path, new JsonObject
        {
            ["customerNumber"] = MpesaPhoneNumber.Normalize(phoneNumber),
        }, CallKind.ReadOnly, cancellationToken).ConfigureAwait(false);

        return json.Text("responseCode") is "200"
            ? json
            : throw Replies.Refused("SIM check", json.Text("responseCode"), json.Text("responseDesc"), json);
    }

    /// <summary>Safaricom writes "no swap in the last three months" as 1 January 1900.</summary>
    private static DateTimeOffset? SwapDate(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? null
            : Format.ParseDate(text) is { } date
                ? date.Year <= 1900 ? null : date
                : throw new MpesaConnectionException($"Safaricom sent a swap date that could not be read: '{text}'.");
}
