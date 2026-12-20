# Using each API

Everything hangs off `IMpesaClient`. In these examples it is called `mpesa`.

Most M-Pesa APIs work in two steps. Your call returns as soon as Safaricom has *accepted* it, and the *result* arrives later as a callback. If Safaricom refuses the call, it throws.

- [STK Push](#stk-push) · [C2B](#c2b) · [Payouts](#payouts-b2c-and-pochi) · [B2B](#b2b) · [Account](#account-balance-status-reversal-tax)
- [Standing orders](#standing-orders-ratiba) · [QR codes](#qr-codes) · [Missed payments](#missed-payments-pull-transactions) · [Bill Manager](#bill-manager) · [Bonga](#bonga-points) · [Identity](#identity-checks) · [Anything else](#anything-else)

## STK Push

Settings: `ShortCode`, `Passkey`. For a till, also `TillNumber`.

```csharp
var push = await mpesa.Stk.PushAsync(new()
{
    PhoneNumber = "0712345678",
    Amount = 100,                 // whole shillings
    AccountReference = "INV-001", // at most 12 characters, shown to the customer
    Description = "Cement",       // optional, cut at 13 characters
});
```

**Pay bill or till?** With only `ShortCode`, customers pay that pay bill. When you also set `TillNumber`, they pay the till, and `ShortCode` must be your *store* (head office) number. Mixing those two up is the most common till mistake.

If the callback does not come, ask:

```csharp
var status = await mpesa.Stk.QueryAsync(push.CheckoutRequestId);
if (status.IsPaid) { /* ... */ }
```

A till or command-line tool without a public address can simply wait for the customer:

```csharp
var result = await mpesa.Stk.WaitForResultAsync(push.CheckoutRequestId);
Console.WriteLine(result.Outcome); // Paid, Cancelled, WrongPin, InsufficientBalance, NoResponse, Pending...
```

Wait at least a minute before you prompt the same number again, or Safaricom answers that the subscriber is busy.

## C2B

Hear about payments customers make from their own M-Pesa menu.

Settings: `ShortCode` (a till number works as well).

```csharp
await mpesa.C2B.RegisterUrlsAsync();
```

Run this **once**, from a command or an admin page, not each time your app starts. In production Safaricom refuses a second registration. To change the URLs, first delete them on the portal under Self Services, URL Management.

Handle payments in `OnC2BConfirmationAsync`. If Safaricom has switched on validation for your short code, you can refuse payments before they happen:

```csharp
public class AccountChecks : MpesaCallbackHandler
{
    public override async Task<C2BValidation> OnC2BValidationAsync(C2BPayment payment, MpesaCallbackContext context, CancellationToken cancellationToken) =>
        await AccountExistsAsync(payment.AccountNumber)
            ? C2BValidation.Accept()
            : C2BValidation.Reject(C2BRejection.InvalidAccountNumber);
}
```

In the sandbox you can play the customer:

```csharp
await mpesa.C2B.SimulateAsync("0708374149", 50, accountNumber: "INV-001");
```

## Payouts (B2C and Pochi)

Settings: `ShortCode` or `PayoutShortCode`, `InitiatorName`, `InitiatorPassword`.

```csharp
await mpesa.B2C.SendAsync(new()
{
    PhoneNumber = "0712345678",
    Amount = 1500,
    Type = PayoutType.Salary,               // or Business (the default), or Promotion
    Remarks = "December salary",
    OriginatorConversationId = "salary-981", // your own unique id
});
```

**Always set `OriginatorConversationId`** to something that is fixed for that payout, such as its database key. Safaricom refuses a second payout with the same id, so nobody gets paid twice. See [When something goes wrong](errors.md).

To pay someone's Pochi la Biashara, call `SendToPochiAsync` with the same request.

Good to know:

- Money leaves your **utility** account. "Insufficient balance" while you can see money usually means it is in the working account.
- Payouts **cannot be reversed** through the API.

## B2B

Settings: `ShortCode`, `InitiatorName`, `InitiatorPassword`.

```csharp
BusinessPaymentRequest payment = new() { ToShortCode = "888880", Amount = 2500, AccountReference = "ACC-77" };

await mpesa.B2B.PayBillAsync(payment);  // pay a pay bill
await mpesa.B2B.BuyGoodsAsync(payment); // pay a till
await mpesa.B2B.TopUpPayoutAccountAsync(payment); // load a B2C short code
await mpesa.B2B.MoveWorkingToUtilityAsync(10_000); // your own accounts; Safaricom must allow it first
```

B2B Express Checkout asks *another merchant* to pay you from their till. It needs `PartnerName` in your settings:

```csharp
await mpesa.B2B.RequestPaymentFromTillAsync(new()
{
    FromTillNumber = "5551234",
    Amount = 4000,
    PaymentReference = "Order 12",
});
```

Unlike payouts, B2B payments carry no id that blocks repeats. If one ends in `MpesaOutcomeUnknownException`, look it up before you send it again.

## Account: balance, status, reversal, tax

Settings: `ShortCode`, `InitiatorName`, `InitiatorPassword`.

```csharp
await mpesa.Account.RequestBalanceAsync();
await mpesa.Account.QueryTransactionAsync("NEF61H8J60");
await mpesa.Account.QueryTransactionByConversationAsync("salary-981"); // when you have no receipt
await mpesa.Account.ReverseAsync("PDU91HIVIT", amount: 200, remarks: "Wrong item");
await mpesa.Account.PayTaxAsync("your-PRN", amount: 12_000);
```

The answers arrive in your handler:

```csharp
public class AccountCallbacks : MpesaCallbackHandler
{
    public override Task OnAccountBalanceAsync(AccountBalanceResult result, MpesaCallbackContext context, CancellationToken cancellationToken)
    {
        var utility = result.Find("Utility")?.Available;
        return Task.CompletedTask;
    }

    public override Task OnTransactionStatusAsync(TransactionStatusResult result, MpesaCallbackContext context, CancellationToken cancellationToken)
    {
        // IsSuccess only says that the lookup worked. IsCompleted says that the transaction went through.
        if (result.IsCompleted)
            Console.WriteLine($"{result.Receipt}: {result.Amount}");
        return Task.CompletedTask;
    }
}
```

`ReverseAsync` works for payments you *received*. Tax payments go to 572572, the only receiver Safaricom's documentation allows on this API. KRA has told taxpayers to use pay bill 222222 for ordinary payments, so confirm with Safaricom before you rely on it.

## Standing orders (Ratiba)

The customer approves once and is then charged on a schedule. You need an agreement with Safaricom first.

```csharp
await mpesa.StandingOrders.CreateAsync(new()
{
    Name = "Rent A4",  // unique for each customer
    PhoneNumber = "0712345678",
    Amount = 15_000,
    Frequency = StandingOrderFrequency.Monthly,
    StartDate = new(2027, 1, 5),
    EndDate = new(2027, 12, 5),
    AccountReference = "A4",
});
```

> **Check the frequency before you go live.** Safaricom has published two different lists of frequency codes. In the 2025 documentation 4 meant monthly. In August 2026 4 meant every two weeks and 5 meant monthly. This library follows the newer list. Set up a test order and look at the schedule the customer sees. To send a different code, cast it: `(StandingOrderFrequency)4`.

## QR codes

```csharp
var qr = await mpesa.Qr.GenerateAsync(new()
{
    MerchantName = "Mama Mboga",
    Reference = "INV-001",
    Amount = 350,
    Type = QrTransactionType.BuyGoods,
    Receiver = "5551234",
});

await File.WriteAllBytesAsync("qr.png", qr.ToPng());
var html = $"<img src='{qr.ToDataUri()}'>";
```

## Missed payments (Pull Transactions)

Returns C2B payments from the last 48 hours, including those whose callback never reached you. Run it every hour or so as a safety net.

```csharp
await mpesa.PullTransactions.RegisterAsync("0722000000"); // once; the number on your short code's KYC details

var payments = await mpesa.PullTransactions.QueryAsync(DateTimeOffset.Now.AddHours(-2), DateTimeOffset.Now);
foreach (var payment in payments)
    Console.WriteLine($"{payment.Receipt} {payment.Amount} {payment.AccountNumber}");
```

## Bill Manager

```csharp
// Once. Save the key as Mpesa:BillManagerAppKey, because Safaricom shows it only once.
var appKey = await mpesa.BillManager.OptInAsync(new() { Email = "accounts@shop.co.ke", ContactPhoneNumber = "0710000000" });

await mpesa.BillManager.SendInvoiceAsync(new()
{
    ExternalReference = "INV-2027-001",
    CustomerName = "Jane Wanjiku",
    PhoneNumber = "0712345678",
    InvoiceName = "Rent",
    BilledPeriod = "January 2027",
    DueDate = new(2027, 1, 5),
    AccountReference = "A4",
    Amount = 15_000,
    Items = [new("Rent", 14_500), new("Water", 500)],
});
```

`SendInvoicesAsync` sends up to 1,000 at a time. `CancelInvoicesAsync` takes back invoices nobody has paid anything on. Payments arrive in `OnBillPaymentAsync`. Answer with `AcknowledgePaymentAsync` to have the customer sent a receipt.

## Bonga points

```csharp
var quote = await mpesa.Bonga.QuoteAsync(points: 500);
await mpesa.Bonga.RedeemAsync("0712345678", quote, accountNumber: "INV-001");
```

There is no callback of its own. The money arrives as an ordinary C2B payment, so register your C2B URLs first.

## Identity checks

Safaricom charges for these and switches them on for each app.

```csharp
bool matches = await mpesa.Identity.NumberMatchesIdAsync("0712345678", IdDocumentType.NationalId, "12345678");
var swap = await mpesa.Identity.GetLastSimSwapAsync("0712345678");
if (swap.SwappedRecently) { /* be careful before paying out */ }
```

## Anything else

When Safaricom adds an API that this library does not know yet, you can still call it. Signing in and errors work as usual.

```csharp
var answer = await mpesa.PostAsync("mpesa/new-api/v1/request", new JsonObject
{
    ["ShortCode"] = "600984",
});
Console.WriteLine(answer.GetProperty("ResponseCode"));
```
