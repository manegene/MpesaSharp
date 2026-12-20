using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MpesaSharp.Internal;

namespace MpesaSharp;

/// <summary>Lipa na Bonga: let customers pay with Bonga points.</summary>
public interface IBongaApi
{
    /// <summary>Works out what a number of points is worth.</summary>
    Task<BongaQuote> QuoteAsync(int points, CancellationToken cancellationToken = default);

    /// <summary>
    /// Asks a customer to pay with points. There is no callback of its own: the money arrives as an ordinary
    /// C2B payment on your confirmation URL.
    /// </summary>
    /// <param name="phoneNumber">The customer's number.</param>
    /// <param name="quote">What <see cref="QuoteAsync"/> returned.</param>
    /// <param name="accountNumber">The account number the payment is for.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task RedeemAsync(string phoneNumber, BongaQuote quote, string accountNumber, CancellationToken cancellationToken = default);
}

/// <summary>What some points are worth.</summary>
/// <param name="Points">How many points.</param>
/// <param name="Amount">Their value in shillings.</param>
/// <param name="Rate">Shillings per point.</param>
public sealed record BongaQuote(int Points, decimal Amount, decimal Rate);

internal sealed class BongaApi(Session session) : IBongaApi
{
    public async Task<BongaQuote> QuoteAsync(int points, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(points);
        var json = Check(await session.SendAsync("v1/lipa/na/bonga/calculate-points", new JsonObject
        {
            ["points"] = points.ToString(CultureInfo.InvariantCulture),
        }, CallKind.ReadOnly, cancellationToken).ConfigureAwait(false));

        return json.Find("body") is { } body && body.Number("amount") is { } amount && body.Number("rate") is { } rate
            ? new BongaQuote(points, amount, rate)
            : throw Replies.Refused("Lipa na Bonga", null, "the answer had no amount or rate in it", json);
    }

    public async Task RedeemAsync(string phoneNumber, BongaQuote quote, string accountNumber, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(quote);
        Check(await session.SendAsync("v1/lipa/na/bonga/redeem-paybill", new JsonObject
        {
            ["msisdn"] = MpesaPhoneNumber.Normalize(phoneNumber),
            ["amount"] = Format.Amount(quote.Amount),
            ["bongaPoints"] = quote.Points.ToString(CultureInfo.InvariantCulture),
            ["conversionRate"] = quote.Rate.ToString(CultureInfo.InvariantCulture),
            ["shortCode"] = session.ShortCode,
            ["accountNumber"] = Format.Required(accountNumber, nameof(accountNumber)),
        }, CallKind.ChangesSomething, cancellationToken).ConfigureAwait(false));
    }

    private static JsonElement Check(JsonElement json)
    {
        // The portal shows 200 in its example and 6000 in its table of codes. Both mean success.
        var header = json.Find("header") ?? json;
        var code = header.Text("responseCode");
        return code is null or "200" or "6000"
            ? json
            : throw Replies.Refused("Lipa na Bonga", code, header.Text("customerMessage", "responseMessage"), header);
    }
}
