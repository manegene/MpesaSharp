using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MpesaSharp.Callbacks;
using MpesaSharp.Internal;

namespace MpesaSharp;

/// <summary>Fetches payments customers made in the last 48 hours, including ones whose callback never reached you.</summary>
public interface IPullTransactionsApi
{
    /// <summary>Switches the API on for your short code. Only needed once.</summary>
    /// <param name="nominatedPhoneNumber">The Safaricom number on your short code's KYC details in the M-Pesa portal.</param>
    /// <param name="callbackUrl">Overrides the URL built from the settings.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task RegisterAsync(string nominatedPhoneNumber, string? callbackUrl = null, CancellationToken cancellationToken = default);

    /// <summary>Returns the payments made between two moments.</summary>
    /// <param name="from">Start of the period, at most 48 hours ago.</param>
    /// <param name="to">End of the period.</param>
    /// <param name="offset">How many rows to skip. To get the next batch, pass the number of rows you have so far.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task<IReadOnlyList<PulledTransaction>> QueryAsync(
        DateTimeOffset from, DateTimeOffset to, int offset = 0, CancellationToken cancellationToken = default);
}

/// <summary>A payment found by the Pull Transactions API.</summary>
public sealed record PulledTransaction
{
    /// <summary>The M-Pesa receipt.</summary>
    public required string Receipt { get; init; }
    /// <summary>When it was paid.</summary>
    public DateTimeOffset? Date { get; init; }
    /// <summary>The customer's number, as Safaricom sent it.</summary>
    public string? PhoneNumber { get; init; }
    /// <summary>The sender's name, as Safaricom sent it.</summary>
    public string? Sender { get; init; }
    /// <summary>For example <c>c2b-pay-bill-debit</c>.</summary>
    public string? TransactionType { get; init; }
    /// <summary>The account number the customer typed.</summary>
    public string? AccountNumber { get; init; }
    /// <summary>How much was paid.</summary>
    public decimal Amount { get; init; }
    /// <summary>The name of your organisation.</summary>
    public string? OrganizationName { get; init; }
}

internal sealed class PullTransactionsApi(Session session) : IPullTransactionsApi
{
    public async Task RegisterAsync(string nominatedPhoneNumber, string? callbackUrl, CancellationToken cancellationToken)
    {
        var json = await session.SendAsync("pulltransactions/v1/register", new JsonObject
        {
            ["ShortCode"] = session.ShortCode,
            ["RequestType"] = "Pull",
            ["NominatedNumber"] = MpesaPhoneNumber.Normalize(nominatedPhoneNumber),
            ["CallBackURL"] = session.Callback(MpesaCallbackKind.PullTransactions, callbackUrl),
        }, CallKind.ReadOnly, cancellationToken).ConfigureAwait(false);

        // 1001 means it was registered before, which is just as good.
        var code = json.Text("ResponseStatus", "ResponseCode");
        if (code is not (null or "0" or "1000" or "1001"))
            throw Replies.Refused("Pull Transactions", code, json.Text("ResponseDescription", "ResponseMessage"), json);
    }

    public async Task<IReadOnlyList<PulledTransaction>> QueryAsync(
        DateTimeOffset from, DateTimeOffset to, int offset, CancellationToken cancellationToken)
    {
        if (to <= from)
            throw new MpesaValidationException("The period must end after it starts.");

        var json = await session.SendAsync("pulltransactions/v1/query", new JsonObject
        {
            ["ShortCode"] = session.ShortCode,
            ["StartDate"] = Format.Nairobi(from, "yyyy-MM-dd HH:mm:ss"),
            ["EndDate"] = Format.Nairobi(to, "yyyy-MM-dd HH:mm:ss"),
            ["OffSetValue"] = offset.ToString(CultureInfo.InvariantCulture),
        }, CallKind.ReadOnly, cancellationToken).ConfigureAwait(false);

        // 1001 means there was nothing in that period.
        var code = json.Text("ResponseCode");
        if (code is not (null or "0" or "1000" or "1001"))
            throw Replies.Refused("Pull Transactions", code, json.Text("ResponseMessage", "ResponseDescription"), json);

        return json.Find("Response") is { } rows ? [.. Flatten(rows).Select(Read)] : [];
    }

    /// <summary>The rows come wrapped in an array inside another array.</summary>
    private static IEnumerable<JsonElement> Flatten(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Flatten),
        JsonValueKind.Object => [element],
        _ => [],
    };

    private static PulledTransaction Read(JsonElement row) => new()
    {
        Receipt = row.Text("transactionId") ?? "",
        Date = Format.ParseDate(row.Text("trxDate")),
        PhoneNumber = row.Text("msisdn"),
        Sender = row.Text("sender"),
        TransactionType = row.Text("transactiontype"),
        AccountNumber = row.Text("billreference"),
        Amount = row.Number("amount") ?? 0,
        OrganizationName = row.Text("organizationname"),
    };
}
