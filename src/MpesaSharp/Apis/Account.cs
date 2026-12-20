using System.Text.Json.Nodes;
using MpesaSharp.Callbacks;
using MpesaSharp.Internal;

namespace MpesaSharp;

/// <summary>Look at your own account: balances, the state of a transaction, reversals and tax payments.</summary>
/// <remarks>Each call only starts the work. The answer arrives on the matching callback.</remarks>
public interface IAccountApi
{
    /// <summary>Asks for your balances. They arrive on the account balance callback.</summary>
    /// <param name="shortCode">Which of your short codes to ask about. Defaults to the main one.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task<MpesaAcknowledgement> RequestBalanceAsync(string? shortCode = null, CancellationToken cancellationToken = default);

    /// <summary>Asks about a transaction by its M-Pesa receipt, for example <c>NEF61H8J60</c>.</summary>
    /// <param name="receipt">The receipt.</param>
    /// <param name="shortCode">The short code that was part of the transaction. Defaults to the main one.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task<MpesaAcknowledgement> QueryTransactionAsync(
        string receipt, string? shortCode = null, CancellationToken cancellationToken = default);

    /// <summary>Asks about a transaction by the originator conversation id, for when you never got a receipt.</summary>
    /// <param name="originatorConversationId">The id that was sent or returned with the request.</param>
    /// <param name="shortCode">The short code that was part of the transaction. Defaults to the main one.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task<MpesaAcknowledgement> QueryTransactionByConversationAsync(
        string originatorConversationId, string? shortCode = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives a customer's payment back. Works for payments you received (C2B and STK Push), not for payouts you sent.
    /// </summary>
    /// <param name="receipt">The M-Pesa receipt of the payment.</param>
    /// <param name="amount">How much to give back, in shillings.</param>
    /// <param name="remarks">Why, up to 100 characters.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task<MpesaAcknowledgement> ReverseAsync(
        string receipt, decimal amount, string? remarks = null, CancellationToken cancellationToken = default);

    /// <summary>Pays tax to KRA from your short code.</summary>
    /// <param name="paymentRegistrationNumber">The PRN that KRA issued for this payment.</param>
    /// <param name="amount">The exact amount on the PRN, in shillings.</param>
    /// <param name="remarks">A note, up to 100 characters.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task<MpesaAcknowledgement> PayTaxAsync(
        string paymentRegistrationNumber, decimal amount, string? remarks = null, CancellationToken cancellationToken = default);
}

internal sealed class AccountApi(Session session) : IAccountApi
{
    /// <summary>The only receiving short code that the tax remittance API accepts.</summary>
    private const string KraShortCode = "572572";

    public Task<MpesaAcknowledgement> RequestBalanceAsync(string? shortCode, CancellationToken cancellationToken)
    {
        var body = session.InitiatorBody("AccountBalance");
        body["PartyA"] = shortCode ?? session.ShortCode;
        body["IdentifierType"] = "4";
        body["Remarks"] = "Balance";
        AddUrls(body, MpesaCallbackKind.AccountBalance);
        return session.SendAsyncRequestAsync("mpesa/accountbalance/v1/query", body, CallKind.ReadOnly, cancellationToken);
    }

    public Task<MpesaAcknowledgement> QueryTransactionAsync(string receipt, string? shortCode, CancellationToken cancellationToken) =>
        QueryAsync("TransactionID", Format.Required(receipt, nameof(receipt)), shortCode, cancellationToken);

    public Task<MpesaAcknowledgement> QueryTransactionByConversationAsync(
        string originatorConversationId, string? shortCode, CancellationToken cancellationToken) =>
        QueryAsync("OriginalConversationID", Format.Required(originatorConversationId, nameof(originatorConversationId)), shortCode, cancellationToken);

    public Task<MpesaAcknowledgement> ReverseAsync(string receipt, decimal amount, string? remarks, CancellationToken cancellationToken)
    {
        var body = session.InitiatorBody("TransactionReversal");
        body["TransactionID"] = Format.Required(receipt, nameof(receipt));
        body["Amount"] = Format.Amount(amount);
        body["ReceiverParty"] = session.ShortCode;
        // Reversals alone use 11 here. Any other value is refused.
        body["RecieverIdentifierType"] = "11";
        body["Remarks"] = Format.Cut(remarks, "Reversal", 100);
        AddUrls(body, MpesaCallbackKind.Reversal);
        return session.SendAsyncRequestAsync("mpesa/reversal/v1/request", body, CallKind.ChangesSomething, cancellationToken);
    }

    public Task<MpesaAcknowledgement> PayTaxAsync(
        string paymentRegistrationNumber, decimal amount, string? remarks, CancellationToken cancellationToken)
    {
        var body = session.InitiatorBody("PayTaxToKRA");
        body["SenderIdentifierType"] = "4";
        body["RecieverIdentifierType"] = "4";
        body["Amount"] = Format.Amount(amount);
        body["PartyA"] = session.ShortCode;
        body["PartyB"] = KraShortCode;
        body["AccountReference"] = Format.Required(paymentRegistrationNumber, nameof(paymentRegistrationNumber));
        body["Remarks"] = Format.Cut(remarks, "Tax payment", 100);
        AddUrls(body, MpesaCallbackKind.Tax);
        return session.SendAsyncRequestAsync("mpesa/b2b/v1/remittax", body, CallKind.ChangesSomething, cancellationToken);
    }

    private Task<MpesaAcknowledgement> QueryAsync(string idField, string id, string? shortCode, CancellationToken cancellationToken)
    {
        var body = session.InitiatorBody("TransactionStatusQuery");
        body[idField] = id;
        body["PartyA"] = shortCode ?? session.ShortCode;
        body["IdentifierType"] = "4";
        body["Remarks"] = "Status";
        // One "s" on this API, two on B2C.
        body["Occasion"] = "Status";
        AddUrls(body, MpesaCallbackKind.TransactionStatus);
        return session.SendAsyncRequestAsync("mpesa/transactionstatus/v1/query", body, CallKind.ReadOnly, cancellationToken);
    }

    private void AddUrls(JsonObject body, MpesaCallbackKind kind)
    {
        body["QueueTimeOutURL"] = session.Callback(kind, timeout: true);
        body["ResultURL"] = session.Callback(kind);
    }
}
