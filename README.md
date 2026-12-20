# MpesaSharp

[![Sponsor](https://img.shields.io/github/sponsors/manegene?label=Sponsor&logo=GitHub)](https://github.com/sponsors/manegene)

M-Pesa for .NET. One typed, tested client for Safaricom's Daraja APIs, plus a one-line way to receive payment callbacks in ASP.NET Core.

```csharp
var push = await mpesa.Stk.PushAsync(new()
{
    PhoneNumber = "0712345678",
    Amount = 100,
    AccountReference = "INV-001",
});
```

- **Covers the M-Pesa APIs:** STK Push, C2B, B2C, Pochi, B2B, reversals, balances, transaction status, QR codes, Ratiba, Bill Manager, tax, Bonga and more.
- **Careful with money:** a payment is never retried behind your back, and a lost connection is reported as "unknown", not "failed".
- **Grows with you:** one shop or thousands, one server or many.
- **Light:** no dependencies outside Microsoft's own packages, and ready for native AOT.

Needs .NET 10 or later. This is a community project. It is not made or endorsed by Safaricom.

## Get started

### 1. Install

```bash
dotnet add package MpesaSharp.AspNetCore
```

That package brings `MpesaSharp` with it. For a console app or a worker that receives no callbacks, install `MpesaSharp` alone.

### 2. Add your settings

Create a sandbox app on the [Daraja portal](https://developer.safaricom.co.ke), then put this in `appsettings.json`. The short code and passkey below are Safaricom's public test values.

```json
{
  "Mpesa": {
    "Environment": "Sandbox",
    "ShortCode": "174379",
    "Passkey": "bfb279f9aa9bdbcf158e97dd71a467cd2e0c893059b10f78e6b72ada1ed2c919",
    "Callbacks": { "BaseUrl": "https://your-public-address" }
  }
}
```

Keep the secrets out of that file:

```bash
dotnet user-secrets init
dotnet user-secrets set "Mpesa:ConsumerKey" "your key"
dotnet user-secrets set "Mpesa:ConsumerSecret" "your secret"
dotnet user-secrets set "Mpesa:Callbacks:Secret" "a long random string"
```

On a server, use environment variables such as `Mpesa__ConsumerKey`.

### 3. Connect it

```csharp
builder.Services
    .AddMpesa(builder.Configuration.GetSection("Mpesa"))
    .AddCallbackHandler<PaymentCallbacks>();

var app = builder.Build();
app.MapMpesaCallbacks();
```

### 4. Ask for money

Inject `IMpesaClient` anywhere:

```csharp
app.MapPost("/pay", async (IMpesaClient mpesa) =>
{
    var push = await mpesa.Stk.PushAsync(new()
    {
        PhoneNumber = "0712345678",   // 07..., 01..., 254... and +254... all work
        Amount = 100,
        AccountReference = "INV-001", // at most 12 characters
    });

    // Store this with your order. The callback carries the same id.
    return push.CheckoutRequestId;
});
```

### 5. Find out if they paid

```csharp
public class PaymentCallbacks : MpesaCallbackHandler
{
    public override async Task OnStkAsync(StkCallback callback, MpesaCallbackContext context, CancellationToken cancellationToken)
    {
        if (callback.IsPaid)
            await MarkAsPaidAsync(callback.CheckoutRequestId, callback.Receipt!);
        else
            await MarkAsFailedAsync(callback.CheckoutRequestId, callback.Outcome); // Cancelled, WrongPin, NoResponse...
    }
}
```

You never write a callback URL yourself. The library gives Safaricom the right ones, and `MapMpesaCallbacks` listens on them.

A complete app is in [samples/Shop](samples/Shop).

## Which API do I need?

| I want to... | Use | Result arrives in |
|---|---|---|
| Prompt a customer's phone to pay | `Stk.PushAsync` | `OnStkAsync` |
| Check a prompt when no callback came | `Stk.QueryAsync` | straight away |
| Hear about pay bill and till payments | `C2B.RegisterUrlsAsync` | `OnC2BConfirmationAsync` |
| Send money to a phone | `B2C.SendAsync` | `OnPayoutAsync` |
| Send money to a Pochi la Biashara | `B2C.SendToPochiAsync` | `OnPayoutAsync` |
| Pay another pay bill or till | `B2B.PayBillAsync`, `B2B.BuyGoodsAsync` | `OnBusinessPaymentAsync` |
| Load a B2C account | `B2B.TopUpPayoutAccountAsync` | `OnBusinessPaymentAsync` |
| Prompt another merchant's till to pay | `B2B.RequestPaymentFromTillAsync` | `OnTillPaymentAsync` |
| Give a customer's money back | `Account.ReverseAsync` | `OnReversalAsync` |
| See my balances | `Account.RequestBalanceAsync` | `OnAccountBalanceAsync` |
| Look up a transaction | `Account.QueryTransactionAsync` | `OnTransactionStatusAsync` |
| Pay KRA | `Account.PayTaxAsync` | `OnTaxPaymentAsync` |
| Charge a customer every month | `StandingOrders.CreateAsync` | `OnStandingOrderAsync` |
| Show a QR code | `Qr.GenerateAsync` | straight away |
| Find payments I missed | `PullTransactions.QueryAsync` | straight away |
| Send invoices by SMS | `BillManager.SendInvoiceAsync` | `OnBillPaymentAsync` |
| Accept Bonga points | `Bonga.QuoteAsync`, `Bonga.RedeemAsync` | `OnC2BConfirmationAsync` |
| Check an ID, a SIM swap or a name | `Identity` | straight away |
| Call something newer than this library | `PostAsync` | depends on the API |

## Guide

1. [Using each API](docs/apis.md)
2. [Callbacks](docs/callbacks.md): keeping them safe, handling repeats, testing on your own computer
3. [When something goes wrong](docs/errors.md): what to retry and what never to retry
4. [Many shops, many servers](docs/scaling.md)
5. [Going live](docs/going-live.md): a checklist
6. [API coverage](docs/coverage.md): what has been checked against what

## Contributing

Bug reports and pull requests are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md).

## Support the project

MpesaSharp is free and maintained in my spare time. If it saves you work, you can [sponsor it on GitHub](https://github.com/sponsors/manegene). Sponsorships pay for the time spent keeping up with Safaricom's changes.

## Licence and thanks

[MIT](LICENSE). Payload details were checked against the portal notes in [laravel-daraja](https://github.com/starnerz/laravel-daraja) and [mpesa-daraja-mcp](https://github.com/JacksCodeVault/mpesa-daraja-mcp). M-PESA, Daraja and Safaricom are trademarks of their owners.
