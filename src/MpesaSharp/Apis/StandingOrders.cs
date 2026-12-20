using System.Globalization;
using System.Text.Json.Nodes;
using MpesaSharp.Callbacks;
using MpesaSharp.Internal;

namespace MpesaSharp;

/// <summary>M-Pesa Ratiba: recurring payments that the customer approves once. Needs an agreement with Safaricom.</summary>
public interface IStandingOrderApi
{
    /// <summary>Asks a customer to approve a standing order. Their answer arrives on the standing order callback.</summary>
    Task<StandingOrderResponse> CreateAsync(StandingOrderRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// How often the customer is charged. The numbers are the codes sent to Safaricom, as listed on the Daraja portal in August 2026.
/// </summary>
/// <remarks>
/// Safaricom's 2025 documentation gave codes 4 to 8 other meanings (4 was monthly). Check the portal before you go live, because
/// a wrong code charges customers on the wrong schedule. To send some other code, cast it: <c>(StandingOrderFrequency)4</c>.
/// </remarks>
public enum StandingOrderFrequency
{
    /// <summary>Once.</summary>
    OneOff = 1,
    /// <summary>Every day.</summary>
    Daily = 2,
    /// <summary>Every week.</summary>
    Weekly = 3,
    /// <summary>Every two weeks.</summary>
    EveryTwoWeeks = 4,
    /// <summary>Every month.</summary>
    Monthly = 5,
    /// <summary>Every two months.</summary>
    EveryTwoMonths = 6,
    /// <summary>Every three months.</summary>
    Quarterly = 7,
    /// <summary>Every six months.</summary>
    HalfYearly = 8,
    /// <summary>Every year.</summary>
    Yearly = 9,
}

/// <summary>A standing order to set up.</summary>
public sealed record StandingOrderRequest
{
    /// <summary>A name that is unique for this customer. M-Pesa refuses a second order with the same name.</summary>
    public required string Name { get; init; }

    /// <summary>The customer's number, in any usual form.</summary>
    public required string PhoneNumber { get; init; }

    /// <summary>Whole shillings, taken each time.</summary>
    public required decimal Amount { get; init; }

    /// <summary>How often the customer is charged. Read the remarks on <see cref="StandingOrderFrequency"/>.</summary>
    public required StandingOrderFrequency Frequency { get; init; }

    /// <summary>First day.</summary>
    public required DateOnly StartDate { get; init; }

    /// <summary>Last day.</summary>
    public required DateOnly EndDate { get; init; }

    /// <summary>What the payments are for. At most 12 characters.</summary>
    public required string AccountReference { get; init; }

    /// <summary>A short note. Anything past 13 characters is cut off.</summary>
    public string? Description { get; init; }

    /// <summary>Your own unique id for this order. Made for you if left out.</summary>
    public string? RequestId { get; init; }

    /// <summary>
    /// Safaricom's transaction type, if you need another than the default. The default depends on whether a till is set up.
    /// </summary>
    public string? TransactionType { get; init; }

    /// <summary>Send the result here instead of to the URL built from the settings.</summary>
    public string? CallbackUrl { get; init; }
}

/// <summary>Safaricom accepted the request and is asking the customer.</summary>
/// <param name="RequestId">The id that was sent with the request.</param>
/// <param name="ResponseReferenceId">Safaricom's id, which the callback repeats.</param>
/// <param name="Description">Safaricom's message.</param>
public sealed record StandingOrderResponse(string RequestId, string ResponseReferenceId, string Description);

internal sealed class StandingOrderApi(Session session) : IStandingOrderApi
{
    public async Task<StandingOrderResponse> CreateAsync(StandingOrderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.EndDate < request.StartDate)
            throw new MpesaValidationException("A standing order cannot end before it starts.");

        var till = session.Options.TillNumber;
        var isTill = !string.IsNullOrWhiteSpace(till);
        var id = string.IsNullOrWhiteSpace(request.RequestId) ? Guid.NewGuid().ToString() : request.RequestId;

        var json = await session.SendAsync("standingorder/v1/createStandingOrderExternal", new JsonObject
        {
            ["StandingOrderName"] = Format.Required(request.Name, nameof(request.Name)),
            ["StartDate"] = request.StartDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            ["EndDate"] = request.EndDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            ["BusinessShortCode"] = isTill ? till : session.ShortCode,
            ["TransactionType"] = request.TransactionType
                ?? (isTill ? "Standing Order Pay Merchant External Third Party" : "Standing Order Pay Bill External Third Party"),
            ["ReceiverPartyIdentifierType"] = isTill ? "2" : "4",
            ["CustomStoId"] = id,
            ["Amount"] = Format.WholeAmount(request.Amount),
            ["PartyA"] = MpesaPhoneNumber.Normalize(request.PhoneNumber),
            ["CallBackURL"] = session.Callback(MpesaCallbackKind.StandingOrder, request.CallbackUrl),
            ["AccountReference"] = Format.Limited(request.AccountReference, nameof(request.AccountReference), 12),
            ["TransactionDesc"] = Format.Cut(request.Description, "Payment", 13),
            ["Frequency"] = ((int)request.Frequency).ToString(CultureInfo.InvariantCulture),
        }, CallKind.ChangesSomething, cancellationToken).ConfigureAwait(false);

        var header = json.Find("ResponseHeader") ?? json;
        var code = header.Text("responseCode");
        return code is null or "0" or "200"
            ? new StandingOrderResponse(id, header.Text("responseRefID") ?? "", header.Text("responseDescription") ?? "")
            : throw Replies.Refused("M-Pesa Ratiba", code, header.Text("responseDescription", "ResultDesc"), header);
    }
}
