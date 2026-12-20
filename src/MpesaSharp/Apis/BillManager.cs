using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MpesaSharp.Callbacks;
using MpesaSharp.Internal;

namespace MpesaSharp;

/// <summary>Bill Manager: send invoices by SMS, get told when they are paid and send receipts.</summary>
public interface IBillManagerApi
{
    /// <summary>Switches Bill Manager on for your short code. Do this once, before anything else.</summary>
    /// <returns>Your app key. Save it as <see cref="MpesaOptions.BillManagerAppKey"/>: Safaricom shows it only once.</returns>
    Task<string> OptInAsync(BillManagerProfile profile, CancellationToken cancellationToken = default);

    /// <summary>Changes the details you opted in with.</summary>
    Task UpdateProfileAsync(BillManagerProfile profile, CancellationToken cancellationToken = default);

    /// <summary>Sends one invoice.</summary>
    Task SendInvoiceAsync(BillInvoice invoice, CancellationToken cancellationToken = default);

    /// <summary>Sends up to 1,000 invoices at once. Needs <see cref="MpesaOptions.BillManagerAppKey"/>.</summary>
    Task SendInvoicesAsync(IReadOnlyCollection<BillInvoice> invoices, CancellationToken cancellationToken = default);

    /// <summary>Cancels invoices that nobody has paid anything on yet.</summary>
    Task CancelInvoicesAsync(IReadOnlyCollection<string> externalReferences, CancellationToken cancellationToken = default);

    /// <summary>Confirms a payment you received, which makes Bill Manager send the customer a receipt.</summary>
    Task AcknowledgePaymentAsync(BillPaymentReceipt receipt, CancellationToken cancellationToken = default);
}

/// <summary>Your details as they appear on invoices and receipts.</summary>
public sealed record BillManagerProfile
{
    /// <summary>The email address customers can write to.</summary>
    public required string Email { get; init; }
    /// <summary>The phone number customers can call.</summary>
    public required string ContactPhoneNumber { get; init; }
    /// <summary>Remind customers 7 days before, 3 days before and on the due date.</summary>
    public bool SendReminders { get; init; } = true;
    /// <summary>A logo for invoices and receipts.</summary>
    public string? Logo { get; init; }
    /// <summary>Send payments here instead of to the URL built from the settings.</summary>
    public string? CallbackUrl { get; init; }
}

/// <summary>An invoice.</summary>
public sealed record BillInvoice
{
    /// <summary>Your own unique id for the invoice.</summary>
    public required string ExternalReference { get; init; }
    /// <summary>The customer's name.</summary>
    public required string CustomerName { get; init; }
    /// <summary>The customer's Safaricom number, which gets the SMS.</summary>
    public required string PhoneNumber { get; init; }
    /// <summary>What it is for, such as "School fees".</summary>
    public required string InvoiceName { get; init; }
    /// <summary>The month being billed, such as "August 2026".</summary>
    public required string BilledPeriod { get; init; }
    /// <summary>When it should be paid.</summary>
    public required DateOnly DueDate { get; init; }
    /// <summary>The account number the customer pays to.</summary>
    public required string AccountReference { get; init; }
    /// <summary>The total, in shillings.</summary>
    public required decimal Amount { get; init; }
    /// <summary>Optional lines that make up the total.</summary>
    public IReadOnlyList<BillInvoiceItem> Items { get; init; } = [];
}

/// <summary>A line on an invoice.</summary>
/// <param name="Name">What it is.</param>
/// <param name="Amount">What it costs, in shillings.</param>
public sealed record BillInvoiceItem(string Name, decimal Amount);

/// <summary>A payment to confirm to Bill Manager.</summary>
public sealed record BillPaymentReceipt
{
    /// <summary>When it was paid.</summary>
    public required DateOnly PaymentDate { get; init; }
    /// <summary>How much was paid, in shillings.</summary>
    public required decimal Amount { get; init; }
    /// <summary>The account number it was paid to.</summary>
    public required string AccountReference { get; init; }
    /// <summary>The M-Pesa receipt.</summary>
    public required string Receipt { get; init; }
    /// <summary>The customer's number.</summary>
    public required string PhoneNumber { get; init; }
    /// <summary>The customer's name.</summary>
    public required string CustomerName { get; init; }
    /// <summary>The name on the invoice.</summary>
    public required string InvoiceName { get; init; }
    /// <summary>Your id for the invoice.</summary>
    public required string ExternalReference { get; init; }
}

internal sealed class BillManagerApi(Session session) : IBillManagerApi
{
    private const string Root = "v1/billmanager-invoice/";
    private const int MaxInvoices = 1000;

    public async Task<string> OptInAsync(BillManagerProfile profile, CancellationToken cancellationToken)
    {
        var json = await SendAsync("optin", ToJson(profile, sendReminders: profile.SendReminders ? "1" : "0"), cancellationToken).ConfigureAwait(false);
        return json.Text("app_key") ?? "";
    }

    public Task UpdateProfileAsync(BillManagerProfile profile, CancellationToken cancellationToken) =>
        SendAsync("change-optin-details", ToJson(profile, sendReminders: profile.SendReminders ? 1 : 0), cancellationToken);

    public Task SendInvoiceAsync(BillInvoice invoice, CancellationToken cancellationToken) =>
        SendAsync("single-invoicing", ToJson(invoice), cancellationToken);

    public Task SendInvoicesAsync(IReadOnlyCollection<BillInvoice> invoices, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invoices);
        if (invoices.Count is 0 or > MaxInvoices)
            throw new MpesaValidationException($"Send between 1 and {MaxInvoices} invoices at a time, not {invoices.Count}.");

        var key = session.Need(session.Options.BillManagerAppKey, nameof(MpesaOptions.BillManagerAppKey));
        return SendAsync("bulk-invoicing", new JsonArray([.. invoices.Select(ToJson)]), cancellationToken, ("appKey", key));
    }

    public Task CancelInvoicesAsync(IReadOnlyCollection<string> externalReferences, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(externalReferences);
        JsonNode[] bodies = [.. externalReferences.Select(r => new JsonObject { ["externalReference"] = Format.Required(r, "externalReference") })];
        return bodies switch
        {
            [] => throw new MpesaValidationException("Give at least one invoice to cancel."),
            [var only] => SendAsync("cancel-single-invoice", only, cancellationToken),
            _ => SendAsync("cancel-bulk-invoices", new JsonArray(bodies), cancellationToken),
        };
    }

    public Task AcknowledgePaymentAsync(BillPaymentReceipt receipt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return SendAsync("reconciliation", new JsonObject
        {
            ["paymentDate"] = Date(receipt.PaymentDate),
            ["paidAmount"] = Format.Amount(receipt.Amount),
            ["accountReference"] = receipt.AccountReference,
            ["transactionId"] = receipt.Receipt,
            ["phoneNumber"] = LocalPhone(receipt.PhoneNumber),
            ["fullName"] = receipt.CustomerName,
            ["invoiceName"] = receipt.InvoiceName,
            ["externalReference"] = receipt.ExternalReference,
        }, cancellationToken);
    }

    private async Task<JsonElement> SendAsync(
        string operation, JsonNode body, CancellationToken cancellationToken, (string, string)? header = null)
    {
        var json = await session.SendAsync(Root + operation, body, CallKind.ChangesSomething, cancellationToken, header).ConfigureAwait(false);
        return json.Text("rescode") is null or "200"
            ? json
            : throw Replies.Refused("Bill Manager", json.Text("rescode"), json.Text("Status_Message", "resmsg"), json);
    }

    private JsonObject ToJson(BillManagerProfile profile, JsonNode sendReminders)
    {
        var body = new JsonObject
        {
            ["shortcode"] = session.ShortCode,
            ["email"] = Format.Required(profile.Email, nameof(profile.Email)),
            ["officialContact"] = LocalPhone(profile.ContactPhoneNumber),
            ["sendReminders"] = sendReminders,
            ["callbackurl"] = session.Callback(MpesaCallbackKind.BillManager, profile.CallbackUrl),
        };
        if (profile.Logo is { } logo)
            body["logo"] = logo;
        return body;
    }

    private static JsonNode ToJson(BillInvoice invoice)
    {
        var body = new JsonObject
        {
            ["externalReference"] = Format.Required(invoice.ExternalReference, nameof(invoice.ExternalReference)),
            ["billedFullName"] = Format.Required(invoice.CustomerName, nameof(invoice.CustomerName)),
            ["billedPhoneNumber"] = LocalPhone(invoice.PhoneNumber),
            ["billedPeriod"] = Format.Required(invoice.BilledPeriod, nameof(invoice.BilledPeriod)),
            ["invoiceName"] = Format.Required(invoice.InvoiceName, nameof(invoice.InvoiceName)),
            ["dueDate"] = Date(invoice.DueDate),
            ["accountReference"] = Format.Required(invoice.AccountReference, nameof(invoice.AccountReference)),
            ["amount"] = Format.Amount(invoice.Amount),
        };
        if (invoice.Items.Count > 0)
        {
            body["invoiceItems"] = new JsonArray(
                [.. invoice.Items.Select(i => new JsonObject { ["itemName"] = i.Name, ["amount"] = Format.Amount(i.Amount) })]);
        }

        return body;
    }

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Every Bill Manager example on the portal uses the 07... form.</summary>
    private static string LocalPhone(string phone) => "0" + MpesaPhoneNumber.Normalize(phone)[3..];
}
