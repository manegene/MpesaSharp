using System.Collections;
using System.Diagnostics.CodeAnalysis;
using MpesaSharp.Internal;

namespace MpesaSharp.Callbacks;

/// <summary>The outcome of an STK Push.</summary>
public sealed record StkCallback
{
    /// <summary>Matches <see cref="StkPushResponse.CheckoutRequestId"/>.</summary>
    public required string CheckoutRequestId { get; init; }
    /// <summary>Matches <see cref="StkPushResponse.MerchantRequestId"/>.</summary>
    public required string MerchantRequestId { get; init; }
    /// <summary>What happened.</summary>
    public required StkOutcome Outcome { get; init; }
    /// <summary>Safaricom's result code.</summary>
    public required string ResultCode { get; init; }
    /// <summary>Safaricom's description.</summary>
    public required string Description { get; init; }
    /// <summary>How much was paid. Null if it was not paid.</summary>
    public decimal? Amount { get; init; }
    /// <summary>The M-Pesa receipt. Null if it was not paid.</summary>
    public string? Receipt { get; init; }
    /// <summary>The number that paid. Null if it was not paid.</summary>
    public string? PhoneNumber { get; init; }
    /// <summary>When it was paid. Null if it was not paid.</summary>
    public DateTimeOffset? Date { get; init; }
    /// <summary>True when the customer paid.</summary>
    public bool IsPaid => Outcome is StkOutcome.Paid;
}

/// <summary>A payment a customer makes to your pay bill or till.</summary>
public sealed record C2BPayment
{
    /// <summary>The M-Pesa receipt. Unique, so use it to ignore repeats.</summary>
    public required string Receipt { get; init; }
    /// <summary>How much.</summary>
    public required decimal Amount { get; init; }
    /// <summary>The short code that was paid.</summary>
    public required string ShortCode { get; init; }
    /// <summary>The account number the customer typed. Empty for till payments.</summary>
    public string? AccountNumber { get; init; }
    /// <summary>"Pay Bill" or "Buy Goods".</summary>
    public string? TransactionType { get; init; }
    /// <summary>When it was paid.</summary>
    public DateTimeOffset? Date { get; init; }
    /// <summary>The customer's number with the middle hidden, such as <c>2547 ***** 126</c>.</summary>
    public string? MaskedPhoneNumber { get; init; }
    /// <summary>The customer's first name.</summary>
    public string? FirstName { get; init; }
    /// <summary>The customer's middle name.</summary>
    public string? MiddleName { get; init; }
    /// <summary>The customer's last name.</summary>
    public string? LastName { get; init; }
    /// <summary>Your balance after the payment. Null on validation.</summary>
    public decimal? AccountBalance { get; init; }
    /// <summary>Your own id, if you gave one when you accepted the payment at validation.</summary>
    public string? ThirdPartyTransactionId { get; init; }
    /// <summary>Invoice number, if any.</summary>
    public string? InvoiceNumber { get; init; }
}

/// <summary>The named values in a result. A name can occur more than once, and a value can be missing.</summary>
public sealed class MpesaResultValues : IReadOnlyList<KeyValuePair<string, string?>>
{
    private readonly KeyValuePair<string, string?>[] _items;

    internal MpesaResultValues(IEnumerable<KeyValuePair<string, string?>> items) => _items = [.. items];

    /// <summary>The first value with this name, or null.</summary>
    public string? this[string name] =>
        _items.FirstOrDefault(i => i.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value is { Length: > 0 } value ? value : null;

    /// <inheritdoc />
    public KeyValuePair<string, string?> this[int index] => _items[index];

    /// <inheritdoc />
    public int Count => _items.Length;

    /// <summary>Every value with this name.</summary>
    public IReadOnlyList<string> All(string name) =>
        [.. _items.Where(i => i.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(i => i.Value).OfType<string>()];

    /// <summary>The value as a number, or null.</summary>
    public decimal? Number(string name) => Json.ParseNumber(this[name]);

    /// <summary>The value as a moment in Nairobi time, or null.</summary>
    public DateTimeOffset? Date(string name) => Format.ParseDate(this[name]);

    /// <inheritdoc />
    public IEnumerator<KeyValuePair<string, string?>> GetEnumerator() => _items.AsEnumerable().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>The outcome of a payout, B2B payment, tax payment, reversal, balance request or status query.</summary>
public record MpesaResult
{
    /// <summary>True when M-Pesa did what you asked.</summary>
    public bool IsSuccess => ResultCode == "0";
    /// <summary>Zero for success. It can contain letters, for example <c>R000002</c>.</summary>
    public required string ResultCode { get; init; }
    /// <summary>Safaricom's description.</summary>
    public required string Description { get; init; }
    /// <summary>Matches <see cref="MpesaAcknowledgement.ConversationId"/>.</summary>
    public required string ConversationId { get; init; }
    /// <summary>Matches <see cref="MpesaAcknowledgement.OriginatorConversationId"/>. For payouts it is the id you sent.</summary>
    public required string OriginatorConversationId { get; init; }
    /// <summary>The M-Pesa receipt. When the request failed this can be a placeholder such as <c>OAK0000000</c>.</summary>
    public string? TransactionId { get; init; }
    /// <summary>Everything Safaricom sent about the result.</summary>
    public required MpesaResultValues Values { get; init; }
    /// <summary>What Safaricom repeats from your request.</summary>
    public required MpesaResultValues References { get; init; }
}

/// <summary>The outcome of a B2C or Pochi payout.</summary>
public sealed record PayoutResult : MpesaResult
{
    /// <summary>Views a plain result as this kind of result.</summary>
    [SetsRequiredMembers]
    public PayoutResult(MpesaResult result) : base(result) { }

    /// <summary>How much was sent.</summary>
    public decimal? Amount => Values.Number("TransactionAmount");
    /// <summary>The receiver's number and name, such as <c>254705912645 - JANE DOE</c>.</summary>
    public string? Receiver => Values["ReceiverPartyPublicName"];
    /// <summary>When it was sent.</summary>
    public DateTimeOffset? Date => Values.Date("TransactionCompletedDateTime");
    /// <summary>What is left in the utility account, which payouts leave from.</summary>
    public decimal? UtilityBalance => Values.Number("B2CUtilityAccountAvailableFunds");
    /// <summary>What is left in the working account.</summary>
    public decimal? WorkingBalance => Values.Number("B2CWorkingAccountAvailableFunds");
}

/// <summary>The outcome of a B2B or tax payment.</summary>
public sealed record BusinessPaymentResult : MpesaResult
{
    /// <summary>Views a plain result as this kind of result.</summary>
    [SetsRequiredMembers]
    public BusinessPaymentResult(MpesaResult result) : base(result) { }

    /// <summary>How much was paid.</summary>
    public decimal? Amount => Values.Number("Amount");
    /// <summary>The short code and name of the receiver.</summary>
    public string? Receiver => Values["ReceiverPartyPublicName"];
    /// <summary>When it was paid.</summary>
    public DateTimeOffset? Date => Values.Date("TransCompletedTime");
    /// <summary>The account number the payment was for.</summary>
    public string? AccountReference => References["BillReferenceNumber"];
}

/// <summary>Your account balances.</summary>
public sealed record AccountBalanceResult : MpesaResult
{
    /// <summary>Views a plain result as this kind of result.</summary>
    [SetsRequiredMembers]
    public AccountBalanceResult(MpesaResult result) : base(result) { }

    /// <summary>One entry for each of your accounts.</summary>
    public IReadOnlyList<AccountBalance> Accounts => AccountBalance.ParseAll(Values["AccountBalance"]);
    /// <summary>When the balances were read.</summary>
    public DateTimeOffset? Date => Values.Date("BOCompletedTime");
    /// <summary>Finds an account by the start of its name, such as "Utility" or "Working".</summary>
    public AccountBalance? Find(string name) => Accounts.FirstOrDefault(a => a.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The balance of one account.</summary>
/// <param name="Name">For example <c>Utility Account</c>.</param>
/// <param name="Currency">Normally <c>KES</c>.</param>
/// <param name="Current">Everything in it.</param>
/// <param name="Available">What can be spent.</param>
/// <param name="Reserved">What is set aside.</param>
/// <param name="Uncleared">What has not cleared yet.</param>
public sealed record AccountBalance(string Name, string Currency, decimal Current, decimal Available, decimal Reserved, decimal Uncleared)
{
    /// <summary>Reads Safaricom's format: <c>Name|KES|1.00|1.00|0.00|0.00</c>, with <c>&amp;</c> between accounts.</summary>
    internal static IReadOnlyList<AccountBalance> ParseAll(string? text) =>
    [
        .. (text ?? "").Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(account => account.Split('|', StringSplitOptions.TrimEntries))
            .Where(parts => parts.Length >= 3)
            .Select(parts => new AccountBalance(parts[0], parts[1], At(parts, 2), At(parts, 3), At(parts, 4), At(parts, 5))),
    ];

    private static decimal At(string[] parts, int index) => index < parts.Length ? Json.ParseNumber(parts[index]) ?? 0 : 0;
}

/// <summary>What Safaricom knows about a transaction.</summary>
/// <remarks>
/// <see cref="MpesaResult.IsSuccess"/> only says that the lookup worked. Use <see cref="IsCompleted"/> to see whether
/// the transaction itself went through.
/// </remarks>
public sealed record TransactionStatusResult : MpesaResult
{
    /// <summary>Views a plain result as this kind of result.</summary>
    [SetsRequiredMembers]
    public TransactionStatusResult(MpesaResult result) : base(result) { }

    /// <summary>For example <c>Completed</c>, <c>Cancelled</c>, <c>Declined</c> or <c>Expired</c>.</summary>
    public string? Status => Values["TransactionStatus"];
    /// <summary>True when the transaction itself went through.</summary>
    public bool IsCompleted => IsSuccess && string.Equals(Status, "Completed", StringComparison.OrdinalIgnoreCase);
    /// <summary>The M-Pesa receipt of the transaction.</summary>
    public string? Receipt => Values["ReceiptNo"];
    /// <summary>How much.</summary>
    public decimal? Amount => Values.Number("Amount");
    /// <summary>What kind of transaction it was.</summary>
    public string? Reason => Values["ReasonType"];
    /// <summary>When it finished.</summary>
    public DateTimeOffset? Date => Values.Date("FinalisedTime");
    /// <summary>The two sides. Safaricom can send both under the same name, so no side is claimed for either.</summary>
    public IReadOnlyList<string> Parties => [.. Values.All("DebitPartyName"), .. Values.All("CreditPartyName")];
}

/// <summary>The outcome of a reversal.</summary>
public sealed record ReversalResult : MpesaResult
{
    /// <summary>Views a plain result as this kind of result.</summary>
    [SetsRequiredMembers]
    public ReversalResult(MpesaResult result) : base(result) { }

    /// <summary>The receipt of the payment that was given back. <see cref="MpesaResult.TransactionId"/> is the reversal's own.</summary>
    public string? OriginalReceipt => Values["OriginalTransactionID"];
    /// <summary>How much was given back.</summary>
    public decimal? Amount => Values.Number("Amount");
    /// <summary>Who got the money back.</summary>
    public string? Receiver => Values["CreditPartyPublicName"];
    /// <summary>When it was done.</summary>
    public DateTimeOffset? Date => Values.Date("TransCompletedTime");
}

/// <summary>The outcome of a B2B Express Checkout prompt.</summary>
public sealed record TillPaymentCallback
{
    /// <summary>Matches the id that <see cref="IB2BApi.RequestPaymentFromTillAsync"/> returned.</summary>
    public required string RequestId { get; init; }
    /// <summary>True when the merchant paid.</summary>
    public bool IsPaid => ResultCode == "0";
    /// <summary>Zero for success.</summary>
    public required string ResultCode { get; init; }
    /// <summary>Safaricom's description.</summary>
    public required string Description { get; init; }
    /// <summary>How much.</summary>
    public decimal? Amount { get; init; }
    /// <summary>The M-Pesa receipt. Null if it was not paid.</summary>
    public string? Receipt { get; init; }
    /// <summary>Your payment reference, when Safaricom sends it back.</summary>
    public string? PaymentReference { get; init; }
}

/// <summary>The outcome of a Ratiba request.</summary>
public sealed record StandingOrderCallback
{
    /// <summary>Safaricom's id for the request.</summary>
    public required string ResponseReferenceId { get; init; }
    /// <summary>The id that was sent with the request.</summary>
    public required string RequestId { get; init; }
    /// <summary>True when the customer approved the standing order.</summary>
    public bool IsCreated => ResultCode == "0";
    /// <summary>Zero for success.</summary>
    public required string ResultCode { get; init; }
    /// <summary>Safaricom's description.</summary>
    public required string Description { get; init; }
    /// <summary>Safaricom's id for the standing order or its transaction.</summary>
    public string? TransactionId => Values["TransactionID"];
    /// <summary>Everything else Safaricom sent.</summary>
    public required MpesaResultValues Values { get; init; }
}

/// <summary>A payment pushed by Bill Manager.</summary>
public sealed record BillPayment
{
    /// <summary>The M-Pesa receipt.</summary>
    public required string Receipt { get; init; }
    /// <summary>How much was paid.</summary>
    public required decimal Amount { get; init; }
    /// <summary>The customer's number.</summary>
    public string? PhoneNumber { get; init; }
    /// <summary>When it was paid.</summary>
    public DateTimeOffset? Date { get; init; }
    /// <summary>The account number it was paid to.</summary>
    public string? AccountReference { get; init; }
    /// <summary>The short code that was paid.</summary>
    public string? ShortCode { get; init; }
}

/// <summary>Your answer when Safaricom asks whether to accept a payment.</summary>
public sealed record C2BValidation
{
    private C2BValidation(string code, string description, string? thirdPartyTransactionId = null) =>
        (ResultCode, Description, ThirdPartyTransactionId) = (code, description, thirdPartyTransactionId);

    /// <summary>The code sent to Safaricom.</summary>
    public string ResultCode { get; }
    /// <summary>The text sent to Safaricom.</summary>
    public string Description { get; }
    /// <summary>Your own id, which comes back on the confirmation.</summary>
    public string? ThirdPartyTransactionId { get; }

    /// <summary>Let the payment through.</summary>
    /// <param name="thirdPartyTransactionId">An optional id of your own, which comes back on the confirmation.</param>
    public static C2BValidation Accept(string? thirdPartyTransactionId = null) => new("0", "Accepted", thirdPartyTransactionId);

    /// <summary>Refuse the payment.</summary>
    public static C2BValidation Reject(C2BRejection reason) => new($"C2B000{(int)reason}", "Rejected");
}

/// <summary>Why you refuse a payment.</summary>
public enum C2BRejection
{
    /// <summary>The phone number is not acceptable.</summary>
    InvalidPhoneNumber = 11,
    /// <summary>The account number does not exist.</summary>
    InvalidAccountNumber = 12,
    /// <summary>The amount is wrong.</summary>
    InvalidAmount = 13,
    /// <summary>The customer's details are wrong.</summary>
    InvalidKycDetails = 14,
    /// <summary>The short code is wrong.</summary>
    InvalidShortCode = 15,
    /// <summary>Anything else.</summary>
    Other = 16,
}
