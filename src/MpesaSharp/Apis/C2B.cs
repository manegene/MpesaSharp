using System.Text.Json.Nodes;
using MpesaSharp.Callbacks;
using MpesaSharp.Internal;

namespace MpesaSharp;

/// <summary>Customer to business: be told about payments customers make to your pay bill or till themselves.</summary>
public interface IC2BApi
{
    /// <summary>
    /// Tells Safaricom where to send pay bill and till payments. In production this works once: to change the URLs
    /// later, delete them on the Daraja portal under Self Services, URL Management.
    /// </summary>
    /// <param name="whenUnreachable">What M-Pesa does with a payment when your validation URL does not answer.</param>
    /// <param name="confirmationUrl">Overrides the confirmation URL built from the settings.</param>
    /// <param name="validationUrl">Overrides the validation URL built from the settings.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task<MpesaAcknowledgement> RegisterUrlsAsync(
        C2BDefaultAction whenUnreachable = C2BDefaultAction.Complete,
        string? confirmationUrl = null,
        string? validationUrl = null,
        CancellationToken cancellationToken = default);

    /// <summary>Pretends to be a customer paying you. Sandbox only.</summary>
    /// <param name="phoneNumber">The pretend customer.</param>
    /// <param name="amount">Whole shillings.</param>
    /// <param name="accountNumber">The account number typed in. Leave it out for a till payment.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task<MpesaAcknowledgement> SimulateAsync(
        string phoneNumber, decimal amount, string? accountNumber = null, CancellationToken cancellationToken = default);
}

/// <summary>What M-Pesa does when it cannot reach your validation URL.</summary>
public enum C2BDefaultAction
{
    /// <summary>Let the payment through.</summary>
    Complete,
    /// <summary>Cancel the payment.</summary>
    Cancel,
}

internal sealed class C2BApi(Session session) : IC2BApi
{
    public Task<MpesaAcknowledgement> RegisterUrlsAsync(
        C2BDefaultAction whenUnreachable, string? confirmationUrl, string? validationUrl, CancellationToken cancellationToken) =>
        session.SendAsyncRequestAsync("mpesa/c2b/v2/registerurl", new JsonObject
        {
            ["ShortCode"] = session.ShortCode,
            ["ResponseType"] = whenUnreachable is C2BDefaultAction.Complete ? "Completed" : "Cancelled",
            ["ConfirmationURL"] = MpesaCallbackUrls.CheckForC2B(session.Callback(MpesaCallbackKind.C2BConfirmation, confirmationUrl)),
            ["ValidationURL"] = MpesaCallbackUrls.CheckForC2B(session.Callback(MpesaCallbackKind.C2BValidation, validationUrl)),
        }, CallKind.ChangesSomething, cancellationToken);

    public Task<MpesaAcknowledgement> SimulateAsync(
        string phoneNumber, decimal amount, string? accountNumber, CancellationToken cancellationToken)
    {
        if (session.Options.Environment is MpesaEnvironment.Production)
            throw new MpesaValidationException("Safaricom only offers C2B simulation in the sandbox.");

        return session.SendAsyncRequestAsync("mpesa/c2b/v2/simulate", new JsonObject
        {
            ["ShortCode"] = session.ShortCode,
            ["CommandID"] = accountNumber is null ? "CustomerBuyGoodsOnline" : "CustomerPayBillOnline",
            ["Amount"] = Format.WholeAmount(amount),
            ["Msisdn"] = MpesaPhoneNumber.Normalize(phoneNumber),
            ["BillRefNumber"] = accountNumber,
        }, CallKind.ChangesSomething, cancellationToken);
    }
}
