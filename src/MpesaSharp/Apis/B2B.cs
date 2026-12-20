using System.Text.Json.Nodes;
using MpesaSharp.Callbacks;
using MpesaSharp.Internal;

namespace MpesaSharp;

/// <summary>Business to business: pay other pay bills and tills, or ask another merchant to pay you.</summary>
public interface IB2BApi
{
    /// <summary>Pays another business's pay bill number.</summary>
    Task<MpesaAcknowledgement> PayBillAsync(BusinessPaymentRequest request, CancellationToken cancellationToken = default);

    /// <summary>Pays another business's till.</summary>
    Task<MpesaAcknowledgement> BuyGoodsAsync(BusinessPaymentRequest request, CancellationToken cancellationToken = default);

    /// <summary>Loads money into a B2C short code so that it can pay out.</summary>
    Task<MpesaAcknowledgement> TopUpPayoutAccountAsync(BusinessPaymentRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves your own money from the working account to the utility account, which is the one payouts leave from.
    /// Safaricom has to allow your short code to do this first: ask apisupport@safaricom.co.ke.
    /// </summary>
    Task<MpesaAcknowledgement> MoveWorkingToUtilityAsync(decimal amount, string? remarks = null, CancellationToken cancellationToken = default);

    /// <summary>B2B Express Checkout: prompts another merchant's till operator to pay your pay bill.</summary>
    /// <returns>The id of the request, which the callback repeats.</returns>
    Task<string> RequestPaymentFromTillAsync(TillPaymentPrompt request, CancellationToken cancellationToken = default);
}

/// <summary>A payment to another business.</summary>
public sealed record BusinessPaymentRequest
{
    /// <summary>The short code that receives the money.</summary>
    public required string ToShortCode { get; init; }

    /// <summary>How much to pay, in shillings.</summary>
    public required decimal Amount { get; init; }

    /// <summary>The account number at the receiving business. At most 13 characters.</summary>
    public required string AccountReference { get; init; }

    /// <summary>A note about the payment, up to 100 characters.</summary>
    public string? Remarks { get; init; }

    /// <summary>The customer you are paying for, if any.</summary>
    public string? OnBehalfOfPhoneNumber { get; init; }

    /// <summary>Send the result here instead of to the URL built from the settings.</summary>
    public string? ResultUrl { get; init; }

    /// <summary>Send timeouts here instead of to the URL built from the settings.</summary>
    public string? TimeoutUrl { get; init; }
}

/// <summary>A prompt that asks another merchant to pay from their till.</summary>
public sealed record TillPaymentPrompt
{
    /// <summary>The till that should pay.</summary>
    public required string FromTillNumber { get; init; }

    /// <summary>How much to ask for, in shillings.</summary>
    public required decimal Amount { get; init; }

    /// <summary>What it is for. Shown in the prompt.</summary>
    public required string PaymentReference { get; init; }

    /// <summary>Your own unique id for this request. Made for you if left out.</summary>
    public string? RequestId { get; init; }

    /// <summary>Send the result here instead of to the URL built from the settings.</summary>
    public string? CallbackUrl { get; init; }
}

internal sealed class B2BApi(Session session) : IB2BApi
{
    public Task<MpesaAcknowledgement> PayBillAsync(BusinessPaymentRequest request, CancellationToken cancellationToken) =>
        PayAsync("BusinessPayBill", request, cancellationToken);

    public Task<MpesaAcknowledgement> BuyGoodsAsync(BusinessPaymentRequest request, CancellationToken cancellationToken) =>
        PayAsync("BusinessBuyGoods", request, cancellationToken);

    public Task<MpesaAcknowledgement> TopUpPayoutAccountAsync(BusinessPaymentRequest request, CancellationToken cancellationToken) =>
        PayAsync("BusinessPayToBulk", request, cancellationToken);

    public Task<MpesaAcknowledgement> MoveWorkingToUtilityAsync(decimal amount, string? remarks, CancellationToken cancellationToken) =>
        PayAsync("BusinessTransferFromMMFToUtility", new BusinessPaymentRequest
        {
            ToShortCode = session.ShortCode,
            Amount = amount,
            AccountReference = "Transfer",
            Remarks = remarks,
        }, cancellationToken);

    public async Task<string> RequestPaymentFromTillAsync(TillPaymentPrompt request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var id = string.IsNullOrWhiteSpace(request.RequestId) ? Guid.NewGuid().ToString() : request.RequestId;

        // This API has its own conventions: camelCase names, no initiator and a code/status answer.
        var json = await session.SendAsync("v1/ussdpush/get-msisdn", new JsonObject
        {
            ["primaryShortCode"] = Format.Required(request.FromTillNumber, nameof(request.FromTillNumber)),
            ["receiverShortCode"] = session.ShortCode,
            ["amount"] = Format.Amount(request.Amount),
            ["paymentRef"] = Format.Required(request.PaymentReference, nameof(request.PaymentReference)),
            ["callbackUrl"] = session.Callback(MpesaCallbackKind.B2BExpress, request.CallbackUrl),
            ["partnerName"] = session.Need(session.Options.PartnerName, nameof(MpesaOptions.PartnerName)),
            ["RequestRefID"] = id,
        }, CallKind.ChangesSomething, cancellationToken).ConfigureAwait(false);

        return json.Text("code") is null or "0"
            ? id
            : throw Replies.Refused("B2B Express Checkout", json.Text("code"), json.Text("status"), json);
    }

    private Task<MpesaAcknowledgement> PayAsync(string command, BusinessPaymentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = session.InitiatorBody(command);
        // Only type 4 (organisation short code) is allowed here, for tills as well.
        body["SenderIdentifierType"] = "4";
        body["RecieverIdentifierType"] = "4";
        body["Amount"] = Format.Amount(request.Amount);
        body["PartyA"] = session.ShortCode;
        body["PartyB"] = Format.Required(request.ToShortCode, nameof(request.ToShortCode));
        body["AccountReference"] = Format.Limited(request.AccountReference, nameof(request.AccountReference), 13);
        if (request.OnBehalfOfPhoneNumber is { } phone)
            body["Requester"] = MpesaPhoneNumber.Normalize(phone);
        body["Remarks"] = Format.Cut(request.Remarks, "Payment", 100);
        body["QueueTimeOutURL"] = session.Callback(MpesaCallbackKind.B2B, request.TimeoutUrl, timeout: true);
        body["ResultURL"] = session.Callback(MpesaCallbackKind.B2B, request.ResultUrl);
        return session.SendAsyncRequestAsync("mpesa/b2b/v1/paymentrequest", body, CallKind.ChangesSomething, cancellationToken);
    }
}
