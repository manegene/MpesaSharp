using System.Text.Json;
using MpesaSharp.Callbacks;

namespace MpesaSharp.AspNetCore;

/// <summary>
/// Derive from this and override the methods for the callbacks you use. Register it with
/// <c>AddMpesa(...).AddCallbackHandler&lt;MyHandler&gt;()</c>. It is created for each request, so you can inject a DbContext.
/// </summary>
/// <remarks>
/// Safaricom can send the same callback more than once, so check whether you already handled it, for example with a unique
/// index on the receipt. Answer quickly and do slow work in the background. If a method throws, Safaricom gets an HTTP 500.
/// </remarks>
public abstract class MpesaCallbackHandler
{
    /// <summary>The outcome of an STK Push.</summary>
    public virtual Task OnStkAsync(StkCallback callback, MpesaCallbackContext context, CancellationToken cancellationToken) => Ignored(context);

    /// <summary>
    /// Asks whether to accept a payment. You have about 8 seconds. Accepts everything unless you override it. Safaricom only
    /// calls this if validation is switched on for your short code.
    /// </summary>
    public virtual Task<C2BValidation> OnC2BValidationAsync(C2BPayment payment, MpesaCallbackContext context, CancellationToken cancellationToken) =>
        Task.FromResult(C2BValidation.Accept());

    /// <summary>A customer paid your pay bill or till.</summary>
    public virtual Task OnC2BConfirmationAsync(C2BPayment payment, MpesaCallbackContext context, CancellationToken cancellationToken) => Ignored(context);

    /// <summary>The outcome of a B2C or Pochi payout.</summary>
    public virtual Task OnPayoutAsync(PayoutResult result, MpesaCallbackContext context, CancellationToken cancellationToken) => Ignored(context);

    /// <summary>The outcome of a B2B payment.</summary>
    public virtual Task OnBusinessPaymentAsync(BusinessPaymentResult result, MpesaCallbackContext context, CancellationToken cancellationToken) => Ignored(context);

    /// <summary>The outcome of a tax payment.</summary>
    public virtual Task OnTaxPaymentAsync(BusinessPaymentResult result, MpesaCallbackContext context, CancellationToken cancellationToken) => Ignored(context);

    /// <summary>The balances you asked for.</summary>
    public virtual Task OnAccountBalanceAsync(AccountBalanceResult result, MpesaCallbackContext context, CancellationToken cancellationToken) => Ignored(context);

    /// <summary>The transaction you asked about.</summary>
    public virtual Task OnTransactionStatusAsync(TransactionStatusResult result, MpesaCallbackContext context, CancellationToken cancellationToken) => Ignored(context);

    /// <summary>The outcome of a reversal.</summary>
    public virtual Task OnReversalAsync(ReversalResult result, MpesaCallbackContext context, CancellationToken cancellationToken) => Ignored(context);

    /// <summary>The outcome of a B2B Express Checkout prompt.</summary>
    public virtual Task OnTillPaymentAsync(TillPaymentCallback callback, MpesaCallbackContext context, CancellationToken cancellationToken) => Ignored(context);

    /// <summary>The outcome of a Ratiba standing order request.</summary>
    public virtual Task OnStandingOrderAsync(StandingOrderCallback callback, MpesaCallbackContext context, CancellationToken cancellationToken) => Ignored(context);

    /// <summary>A payment pushed by Bill Manager.</summary>
    public virtual Task OnBillPaymentAsync(BillPayment payment, MpesaCallbackContext context, CancellationToken cancellationToken) => Ignored(context);

    /// <summary>
    /// M-Pesa took too long over a request, so its outcome is not known. Query the transaction status before you do it again.
    /// <see cref="MpesaCallbackContext.Kind"/> tells which API it was.
    /// </summary>
    public virtual Task OnTimeoutAsync(MpesaCallbackContext context, CancellationToken cancellationToken) => Ignored(context);

    /// <summary>A notification from the Pull Transactions API. Read it from <see cref="MpesaCallbackContext.Json"/>.</summary>
    public virtual Task OnPullTransactionsAsync(MpesaCallbackContext context, CancellationToken cancellationToken) => Ignored(context);

    private static Task Ignored(MpesaCallbackContext context)
    {
        context.WasIgnored = true;
        return Task.CompletedTask;
    }
}

/// <summary>Where a callback came from.</summary>
public sealed class MpesaCallbackContext
{
    internal MpesaCallbackContext(string clientName, MpesaCallbackKind kind, JsonElement json) =>
        (ClientName, Kind, Json) = (clientName, kind, json);

    /// <summary>The name of the client that made the request, for example the id of a shop.</summary>
    public string ClientName { get; }

    /// <summary>Which API the callback belongs to.</summary>
    public MpesaCallbackKind Kind { get; }

    /// <summary>The callback exactly as Safaricom sent it. Worth storing with the payment.</summary>
    public JsonElement Json { get; }

    /// <summary>Set by the methods that are not overridden, so that lost callbacks show up in the log.</summary>
    internal bool WasIgnored { get; set; }
}
