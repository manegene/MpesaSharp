# Callbacks

Safaricom reports results by posting JSON to your app. `MapMpesaCallbacks()` receives it, checks it and calls one method on your handler.

```csharp
builder.Services
    .AddMpesa(builder.Configuration.GetSection("Mpesa"))
    .AddCallbackHandler<PaymentCallbacks>();

var app = builder.Build();
app.MapMpesaCallbacks();
```

Override only what you use. If a callback arrives that your handler does not override, the library logs a warning, so nothing gets lost quietly. A new handler is made for each callback, so you can inject a `DbContext`.

## Four rules for a handler

**1. Expect repeats.** The same payment can be reported twice. Put a unique index on the receipt and treat a duplicate as done:

```csharp
public class ReceiptOnce(ShopDb db) : MpesaCallbackHandler
{
    public override async Task OnC2BConfirmationAsync(C2BPayment payment, MpesaCallbackContext context, CancellationToken cancellationToken)
    {
        if (await db.HasReceiptAsync(payment.Receipt, cancellationToken))
            return;

        await db.SavePaymentAsync(payment.Receipt, payment.Amount, payment.AccountNumber, context.Json.GetRawText(), cancellationToken);
    }
}
```

**2. Expect them early.** A callback can arrive before your own code has stored the `CheckoutRequestId`. If you cannot find the order, wait a moment and look again. The [sample shop](../samples/Shop) does this.

**3. Expect some to go missing.** Safaricom does not resend most results. Check anything that is still waiting after a minute or two with `Stk.QueryAsync` or `Account.QueryTransactionAsync`, and use `PullTransactions` for C2B.

**4. Be quick.** Save the payment and return. Send emails and print receipts from a background job. Validation has about 8 seconds.

Also check the **amount** against your order before you ship anything.

## How callbacks are kept safe

Safaricom does not sign its callbacks, so anyone who finds your callback URL could post a fake payment to it. To prevent that, every URL contains a token made from `Mpesa:Callbacks:Secret`:

```text
https://shop.example.com/payments/callbacks/default/3f9c...e1/stk
                         prefix            client  token    kind
```

Without the right token the answer is 404.

- Use a long random secret and keep it out of source control. `openssl rand -hex 24` makes a good one.
- The token is in the URL, so it can end up in access logs. Treat those logs as sensitive.
- Changing the secret changes every URL. C2B URLs then have to be registered again.

You can also accept only Safaricom's addresses:

```json
{ "Mpesa": { "Callbacks": { "AllowedNetworks": ["196.201.212.0/24", "196.201.213.0/24", "196.201.214.0/24"] } } }
```

Those ranges are what developers commonly report. Safaricom can change them, so ask apisupport@safaricom.co.ke for the current list. Behind a proxy or load balancer, set up [forwarded headers](https://learn.microsoft.com/aspnet/core/host-and-deploy/proxy-load-balancer) or every callback seems to come from the proxy.

## Testing on your own computer

Safaricom needs to reach you, so give your computer a public HTTPS address with a tunnel such as `cloudflared` or Visual Studio dev tunnels, and set it as `Mpesa:Callbacks:BaseUrl`. Safaricom warns that it often blocks public testing addresses such as ngrok. If callbacks do not arrive, try another tunnel or a small test server.

No tunnel? `Stk.WaitForResultAsync` works without one.

C2B URLs must not contain words such as `mpesa`, `safaricom`, `exe`, `cmd`, `sql` or `query`, not even in the domain name. The library checks this before it registers.

## Without ASP.NET Core

In Azure Functions, AWS Lambda and so on, check the token and parse the body yourself:

```csharp
if (!callbackUrls.IsValid(clientName, token))
    return;

var payment = MpesaCallbackParser.ParseStk(body);
```

`callbackUrls` is a `MpesaCallbackUrls`, which `AddMpesa` registers.
