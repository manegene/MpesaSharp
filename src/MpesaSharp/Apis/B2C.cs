using System.Text.Json.Nodes;
using MpesaSharp.Callbacks;
using MpesaSharp.Internal;

namespace MpesaSharp;

/// <summary>Business to customer: send money to people. The money leaves your utility account.</summary>
/// <remarks>Payouts cannot be undone with the reversal API.</remarks>
public interface IB2CApi
{
    /// <summary>Sends money to a customer, for example a refund, a withdrawal or a salary.</summary>
    /// <returns>An acknowledgement. Whether the money arrived comes later on the payout callback.</returns>
    /// <exception cref="MpesaOutcomeUnknownException">No clear answer came back, so the money may have been sent.</exception>
    Task<MpesaAcknowledgement> SendAsync(PayoutRequest request, CancellationToken cancellationToken = default);

    /// <summary>Sends money to someone's Pochi la Biashara business wallet. <see cref="PayoutRequest.Type"/> is ignored.</summary>
    /// <exception cref="MpesaOutcomeUnknownException">No clear answer came back, so the money may have been sent.</exception>
    Task<MpesaAcknowledgement> SendToPochiAsync(PayoutRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Why money is being sent.</summary>
public enum PayoutType
{
    /// <summary>An ordinary payment, such as a refund or withdrawal.</summary>
    Business,
    /// <summary>A salary. The receiver must be a registered M-Pesa customer.</summary>
    Salary,
    /// <summary>A prize or promotion. M-Pesa words the customer's message accordingly.</summary>
    Promotion,
}

/// <summary>A payout to a phone.</summary>
public sealed record PayoutRequest
{
    /// <summary>The receiver's number, in any usual form.</summary>
    public required string PhoneNumber { get; init; }

    /// <summary>How much to send, in shillings.</summary>
    public required decimal Amount { get; init; }

    /// <summary>A note about the payment, up to 100 characters.</summary>
    public string? Remarks { get; init; }

    /// <summary>An optional second note, up to 100 characters.</summary>
    public string? Occasion { get; init; }

    /// <summary>Why the money is being sent.</summary>
    public PayoutType Type { get; init; } = PayoutType.Business;

    /// <summary>
    /// Your own unique id for this payout, such as the key of the row in your database. Safaricom refuses a second
    /// payout with the same id, so always set it: it is what makes sending again safe. If it is left out, a new one is
    /// made for each call.
    /// </summary>
    public string? OriginatorConversationId { get; init; }

    /// <summary>Send the result here instead of to the URL built from the settings.</summary>
    public string? ResultUrl { get; init; }

    /// <summary>Send timeouts here instead of to the URL built from the settings.</summary>
    public string? TimeoutUrl { get; init; }
}

internal sealed class B2CApi(Session session) : IB2CApi
{
    public Task<MpesaAcknowledgement> SendAsync(PayoutRequest request, CancellationToken cancellationToken) =>
        PayAsync("mpesa/b2c/v3/paymentrequest", request, request?.Type switch
        {
            PayoutType.Salary => "SalaryPayment",
            PayoutType.Promotion => "PromotionPayment",
            _ => "BusinessPayment",
        }, cancellationToken);

    public Task<MpesaAcknowledgement> SendToPochiAsync(PayoutRequest request, CancellationToken cancellationToken) =>
        PayAsync("mpesa/b2pochi/v1/paymentrequest", request, "BusinessPayToPochi", cancellationToken);

    private async Task<MpesaAcknowledgement> PayAsync(string path, PayoutRequest request, string command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var id = string.IsNullOrWhiteSpace(request.OriginatorConversationId) ? Guid.CreateVersion7().ToString() : request.OriginatorConversationId;
        try
        {
            return await session.SendAsyncRequestAsync(path, new JsonObject
            {
                ["OriginatorConversationID"] = id,
                ["InitiatorName"] = session.Initiator,
                ["SecurityCredential"] = session.Credential,
                ["CommandID"] = command,
                ["Amount"] = Format.Amount(request.Amount),
                ["PartyA"] = session.PayoutShortCode,
                ["PartyB"] = MpesaPhoneNumber.Normalize(request.PhoneNumber),
                ["Remarks"] = Format.Cut(request.Remarks, "Payment", 100),
                ["QueueTimeOutURL"] = session.Callback(MpesaCallbackKind.Payout, request.TimeoutUrl, timeout: true),
                ["ResultURL"] = session.Callback(MpesaCallbackKind.Payout, request.ResultUrl),
                // Safaricom's spelling.
                ["Occassion"] = Format.Cut(request.Occasion, "", 100),
            }, CallKind.ChangesSomething, cancellationToken).ConfigureAwait(false);
        }
        catch (MpesaOutcomeUnknownException e)
        {
            // Hand the id back so that the caller can look the payout up, even if the library made the id.
            throw new MpesaOutcomeUnknownException(e.Message, id, e.InnerException);
        }
    }
}
