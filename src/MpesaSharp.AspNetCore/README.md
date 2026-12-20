# MpesaSharp.AspNetCore

Receives M-Pesa callbacks in ASP.NET Core. Works together with MpesaSharp, which it installs for you.

```csharp
builder.Services
    .AddMpesa(builder.Configuration.GetSection("Mpesa"))
    .AddCallbackHandler<PaymentCallbacks>();

var app = builder.Build();
app.MapMpesaCallbacks();
```

```csharp
public class PaymentCallbacks : MpesaCallbackHandler
{
    public override async Task OnStkAsync(StkCallback callback, MpesaCallbackContext context, CancellationToken cancellationToken)
    {
        if (callback.IsPaid)
            await MarkAsPaidAsync(callback.CheckoutRequestId, callback.Receipt!);
    }
}
```

- You never write a callback URL. The library gives Safaricom the right ones and listens on them.
- Forged callbacks are refused, using a secret token in each URL and, if you like, a list of allowed addresses.
- Every kind of callback arrives as a typed object. Callbacks you do not handle are logged.

The full guide is in the project's repository. Needs .NET 10 or later. A community project, not made or endorsed by Safaricom.

If MpesaSharp saves you work, you can support it at https://github.com/sponsors/manegene.
