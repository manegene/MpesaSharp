using System.Text.Json;
using MpesaSharp.Internal;

namespace MpesaSharp.Callbacks;

/// <summary>
/// Reads callbacks from raw JSON. MpesaSharp.AspNetCore does this for you. Use this class in Azure Functions,
/// AWS Lambda or anywhere else, and check the token in the URL with <see cref="MpesaCallbackUrls.IsValid"/> first.
/// </summary>
/// <remarks>Every method throws <see cref="FormatException"/> when the JSON is not the expected callback.</remarks>
public static class MpesaCallbackParser
{
    /// <summary>Reads the outcome of an STK Push.</summary>
    public static StkCallback ParseStk(string json) => ParseStk(Root(json));

    /// <summary>Reads a C2B validation or confirmation.</summary>
    public static C2BPayment ParseC2B(string json) => ParseC2B(Root(json));

    /// <summary>Reads any <c>Result</c> callback without interpreting it.</summary>
    public static MpesaResult ParseResult(string json) => ParseResult(Root(json));

    /// <summary>Reads the outcome of a payout.</summary>
    public static PayoutResult ParsePayout(string json) => new(ParseResult(json));

    /// <summary>Reads the outcome of a B2B or tax payment.</summary>
    public static BusinessPaymentResult ParseBusinessPayment(string json) => new(ParseResult(json));

    /// <summary>Reads your balances.</summary>
    public static AccountBalanceResult ParseAccountBalance(string json) => new(ParseResult(json));

    /// <summary>Reads the answer to a transaction status query.</summary>
    public static TransactionStatusResult ParseTransactionStatus(string json) => new(ParseResult(json));

    /// <summary>Reads the outcome of a reversal.</summary>
    public static ReversalResult ParseReversal(string json) => new(ParseResult(json));

    /// <summary>Reads the outcome of a B2B Express Checkout prompt.</summary>
    public static TillPaymentCallback ParseTillPayment(string json) => ParseTillPayment(Root(json));

    /// <summary>Reads the outcome of a standing order request.</summary>
    public static StandingOrderCallback ParseStandingOrder(string json) => ParseStandingOrder(Root(json));

    /// <summary>Reads a payment pushed by Bill Manager.</summary>
    public static BillPayment ParseBillPayment(string json) => ParseBillPayment(Root(json));

    private static JsonElement Root(string json)
    {
        try
        {
            return Json.Parse(json);
        }
        catch (JsonException e)
        {
            throw new FormatException("The callback is not valid JSON.", e);
        }
    }

    internal static StkCallback ParseStk(JsonElement root)
    {
        var body = root.Find("Body")?.Find("stkCallback") ?? throw Missing("Body.stkCallback");
        var code = body.Text("ResultCode") ?? throw Missing("ResultCode");
        var items = ReadValues(body.Find("CallbackMetadata")?.Find("Item"), "Name");
        return new StkCallback
        {
            CheckoutRequestId = body.Text("CheckoutRequestID") ?? throw Missing("CheckoutRequestID"),
            MerchantRequestId = body.Text("MerchantRequestID") ?? "",
            ResultCode = code,
            // A callback is final, so a code that a status query treats as "still waiting" is a failure here.
            Outcome = StkApi.OutcomeOf(code) is var outcome && outcome is StkOutcome.Pending ? StkOutcome.Failed : outcome,
            Description = body.Text("ResultDesc") ?? "",
            Amount = items.Number("Amount"),
            Receipt = items["MpesaReceiptNumber"],
            PhoneNumber = items["PhoneNumber"],
            Date = items.Date("TransactionDate"),
        };
    }

    internal static C2BPayment ParseC2B(JsonElement root) => new()
    {
        Receipt = root.Text("TransID") ?? throw Missing("TransID"),
        Amount = root.Number("TransAmount") ?? throw Missing("TransAmount"),
        ShortCode = root.Text("BusinessShortCode") ?? "",
        AccountNumber = root.Text("BillRefNumber"),
        TransactionType = root.Text("TransactionType"),
        Date = Format.ParseDate(root.Text("TransTime")),
        MaskedPhoneNumber = root.Text("MSISDN"),
        FirstName = root.Text("FirstName"),
        MiddleName = root.Text("MiddleName"),
        LastName = root.Text("LastName"),
        AccountBalance = root.Number("OrgAccountBalance"),
        ThirdPartyTransactionId = root.Text("ThirdPartyTransID"),
        InvoiceNumber = root.Text("InvoiceNumber"),
    };

    internal static MpesaResult ParseResult(JsonElement root)
    {
        var result = root.Find("Result") ?? throw Missing("Result");
        return new MpesaResult
        {
            ResultCode = result.Text("ResultCode") ?? throw Missing("ResultCode"),
            Description = result.Text("ResultDesc") ?? "",
            ConversationId = result.Text("ConversationID") ?? "",
            OriginatorConversationId = result.Text("OriginatorConversationID") ?? "",
            TransactionId = result.Text("TransactionID"),
            Values = ReadValues(result.Find("ResultParameters")?.Find("ResultParameter"), "Key"),
            References = ReadValues(result.Find("ReferenceData")?.Find("ReferenceItem"), "Key"),
        };
    }

    internal static TillPaymentCallback ParseTillPayment(JsonElement root) => new()
    {
        RequestId = root.Text("requestId") ?? "",
        ResultCode = root.Text("resultCode") ?? throw Missing("resultCode"),
        Description = root.Text("resultDesc") ?? "",
        Amount = root.Number("amount"),
        Receipt = root.Text("transactionId"),
        PaymentReference = root.Text("paymentReference"),
    };

    internal static StandingOrderCallback ParseStandingOrder(JsonElement root)
    {
        var header = root.Find("responseHeader") ?? throw Missing("responseHeader");
        return new StandingOrderCallback
        {
            ResponseReferenceId = header.Text("responseRefID") ?? "",
            RequestId = header.Text("requestRefID") ?? "",
            ResultCode = header.Text("responseCode") ?? throw Missing("responseCode"),
            Description = header.Text("responseDescription") ?? "",
            Values = ReadValues(root.Find("responseBody")?.Find("responseData"), "name"),
        };
    }

    internal static BillPayment ParseBillPayment(JsonElement root) => new()
    {
        Receipt = root.Text("transactionId") ?? throw Missing("transactionId"),
        Amount = root.Number("paidAmount") ?? throw Missing("paidAmount"),
        PhoneNumber = root.Text("msisdn"),
        Date = Format.ParseDate(root.Text("dateCreated")),
        AccountReference = root.Text("accountReference"),
        ShortCode = root.Text("shortCode"),
    };

    private static MpesaResultValues ReadValues(JsonElement? items, string nameField) => new(
        (items?.Items() ?? [])
            .Select(item => KeyValuePair.Create(item.Text(nameField) ?? "", item.Text("Value")))
            .Where(item => item.Key.Length > 0));

    private static FormatException Missing(string field) => new($"The callback has no '{field}'.");
}
