using System.Text;
using System.Text.Json.Nodes;
using MpesaSharp.Callbacks;
using MpesaSharp.Internal;

namespace MpesaSharp;

/// <summary>M-Pesa Express, better known as STK Push: prompts a customer's phone for their PIN.</summary>
public interface IStkApi
{
    /// <summary>Sends a payment prompt to a customer's phone.</summary>
    /// <returns>Ids to store. Whether the customer paid arrives later on the STK callback.</returns>
    Task<StkPushResponse> PushAsync(StkPushRequest request, CancellationToken cancellationToken = default);

    /// <summary>Asks what happened to a prompt. Use it when a callback has not arrived.</summary>
    Task<StkStatus> QueryAsync(string checkoutRequestId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Keeps asking until the customer has paid, refused or run out of time, or until <paramref name="timeout"/> (90 seconds
    /// by default) has passed. Meant for tills and command-line tools. Web apps should rely on the callback.
    /// </summary>
    /// <returns>The last known status. It is still <see cref="StkOutcome.Pending"/> if time ran out.</returns>
    Task<StkStatus> WaitForResultAsync(string checkoutRequestId, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
}

/// <summary>A payment prompt.</summary>
public sealed record StkPushRequest
{
    /// <summary>The customer's number, in any usual form.</summary>
    public required string PhoneNumber { get; init; }

    /// <summary>Whole shillings.</summary>
    public required decimal Amount { get; init; }

    /// <summary>What the payment is for, such as an invoice number. Shown to the customer. At most 12 characters.</summary>
    public required string AccountReference { get; init; }

    /// <summary>A short note. Anything past 13 characters is cut off.</summary>
    public string? Description { get; init; }

    /// <summary>Pay this till instead of the one in the settings.</summary>
    public string? TillNumber { get; init; }

    /// <summary>Send the result here instead of to the URL built from the settings.</summary>
    public string? CallbackUrl { get; init; }
}

/// <summary>Safaricom accepted the prompt.</summary>
public sealed record StkPushResponse
{
    /// <summary>Identifies this prompt. Store it with your order: the callback carries the same id.</summary>
    public required string CheckoutRequestId { get; init; }

    /// <summary>Safaricom's id for the request.</summary>
    public required string MerchantRequestId { get; init; }

    /// <summary>A message you can show to the customer.</summary>
    public required string CustomerMessage { get; init; }
}

/// <summary>What became of a payment prompt.</summary>
public enum StkOutcome
{
    /// <summary>The customer has not answered yet.</summary>
    Pending,
    /// <summary>The customer paid.</summary>
    Paid,
    /// <summary>The customer pressed cancel.</summary>
    Cancelled,
    /// <summary>The customer does not have enough money.</summary>
    InsufficientBalance,
    /// <summary>The customer typed a wrong PIN.</summary>
    WrongPin,
    /// <summary>The phone was off, or the customer did not answer in time.</summary>
    NoResponse,
    /// <summary>Another M-Pesa session is open on the customer's phone. Wait a minute before trying again.</summary>
    CustomerBusy,
    /// <summary>Anything else. See the result code and description.</summary>
    Failed,
}

/// <summary>The answer to a status query.</summary>
public sealed record StkStatus
{
    /// <summary>The prompt that was asked about.</summary>
    public required string CheckoutRequestId { get; init; }

    /// <summary>What happened.</summary>
    public required StkOutcome Outcome { get; init; }

    /// <summary>Safaricom's result code, if there is one yet.</summary>
    public string? ResultCode { get; init; }

    /// <summary>Safaricom's description.</summary>
    public string? Description { get; init; }

    /// <summary>True when the customer paid.</summary>
    public bool IsPaid => Outcome is StkOutcome.Paid;
}

internal sealed class StkApi(Session session) : IStkApi
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    public async Task<StkPushResponse> PushAsync(StkPushRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var shortCode = session.ShortCode;
        var till = request.TillNumber ?? session.Options.TillNumber;
        var isTill = !string.IsNullOrWhiteSpace(till);
        var phone = MpesaPhoneNumber.Normalize(request.PhoneNumber);
        var timestamp = Format.Timestamp(session.Now);

        var json = await session.SendAsync("mpesa/stkpush/v1/processrequest", new JsonObject
        {
            ["BusinessShortCode"] = shortCode,
            ["Password"] = Password(shortCode, timestamp),
            ["Timestamp"] = timestamp,
            ["TransactionType"] = isTill ? "CustomerBuyGoodsOnline" : "CustomerPayBillOnline",
            ["Amount"] = Format.WholeAmount(request.Amount),
            ["PartyA"] = phone,
            ["PartyB"] = isTill ? till : shortCode,
            ["PhoneNumber"] = phone,
            ["CallBackURL"] = session.Callback(MpesaCallbackKind.Stk, request.CallbackUrl),
            ["AccountReference"] = Format.Limited(request.AccountReference, nameof(request.AccountReference), 12),
            ["TransactionDesc"] = Format.Cut(request.Description, "Payment", 13),
        }, CallKind.ChangesSomething, cancellationToken).ConfigureAwait(false);

        MpesaAcknowledgement.EnsureAccepted(json);
        return new StkPushResponse
        {
            CheckoutRequestId = json.Text("CheckoutRequestID") ?? "",
            MerchantRequestId = json.Text("MerchantRequestID") ?? "",
            CustomerMessage = json.Text("CustomerMessage") ?? "",
        };
    }

    public async Task<StkStatus> QueryAsync(string checkoutRequestId, CancellationToken cancellationToken)
    {
        var shortCode = session.ShortCode;
        var timestamp = Format.Timestamp(session.Now);
        try
        {
            var json = await session.SendAsync("mpesa/stkpushquery/v1/query", new JsonObject
            {
                ["BusinessShortCode"] = shortCode,
                ["Password"] = Password(shortCode, timestamp),
                ["Timestamp"] = timestamp,
                ["CheckoutRequestID"] = Format.Required(checkoutRequestId, nameof(checkoutRequestId)),
            }, CallKind.ReadOnly, cancellationToken).ConfigureAwait(false);

            MpesaAcknowledgement.EnsureAccepted(json);
            var code = json.Text("ResultCode");
            return new StkStatus
            {
                CheckoutRequestId = checkoutRequestId,
                Outcome = OutcomeOf(code),
                ResultCode = code,
                Description = json.Text("ResultDesc"),
            };
        }
        catch (MpesaApiException e) when (e.Message.Contains("being processed", StringComparison.OrdinalIgnoreCase))
        {
            // Safaricom reports "the customer has not answered yet" as an HTTP 500.
            return new StkStatus { CheckoutRequestId = checkoutRequestId, Outcome = StkOutcome.Pending, Description = "Waiting for the customer" };
        }
    }

    public async Task<StkStatus> WaitForResultAsync(string checkoutRequestId, TimeSpan? timeout, CancellationToken cancellationToken)
    {
        var deadline = session.Now + (timeout ?? TimeSpan.FromSeconds(90));
        while (true)
        {
            await Task.Delay(PollInterval, session.Time, cancellationToken).ConfigureAwait(false);
            var isLastTry = session.Now + PollInterval > deadline;
            try
            {
                var status = await QueryAsync(checkoutRequestId, cancellationToken).ConfigureAwait(false);
                if (status.Outcome is not StkOutcome.Pending || isLastTry)
                    return status;
            }
            catch (MpesaException e) when (e.CanRetry && !isLastTry)
            {
                // A network problem says nothing about the payment, so keep waiting.
            }
        }
    }

    private string Password(string shortCode, string timestamp) => Convert.ToBase64String(
        Encoding.UTF8.GetBytes(shortCode + session.Need(session.Options.Passkey, nameof(MpesaOptions.Passkey)) + timestamp));

    internal static StkOutcome OutcomeOf(string? resultCode) => resultCode switch
    {
        null or "" or "4999" => StkOutcome.Pending,
        "0" => StkOutcome.Paid,
        "1" => StkOutcome.InsufficientBalance,
        "1032" => StkOutcome.Cancelled,
        "2001" => StkOutcome.WrongPin,
        "1037" or "1019" or "1031" => StkOutcome.NoResponse,
        "1001" => StkOutcome.CustomerBusy,
        _ => StkOutcome.Failed,
    };
}
