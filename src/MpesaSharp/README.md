# MpesaSharp

M-Pesa for .NET. A typed client for Safaricom's Daraja APIs: STK Push, C2B, B2C, Pochi, B2B, reversals, balances, transaction status, QR codes, Ratiba standing orders, Bill Manager, tax remittance and more.

```csharp
builder.Services.AddMpesa(builder.Configuration.GetSection("Mpesa"));
```

```csharp
var push = await mpesa.Stk.PushAsync(new()
{
    PhoneNumber = "0712345678",
    Amount = 100,
    AccountReference = "INV-001",
});

var result = await mpesa.Stk.WaitForResultAsync(push.CheckoutRequestId);
Console.WriteLine(result.Outcome); // Paid, Cancelled, WrongPin...
```

```json
{
  "Mpesa": {
    "Environment": "Sandbox",
    "ConsumerKey": "from the Daraja portal",
    "ConsumerSecret": "from the Daraja portal",
    "ShortCode": "174379",
    "Passkey": "from the Daraja portal",
    "Callbacks": { "BaseUrl": "https://shop.example.com", "Secret": "a long random string" }
  }
}
```

- Payments are never retried behind your back. A lost connection throws `MpesaOutcomeUnknownException`, not a plain failure.
- One app can serve many short codes through `IMpesaClientFactory`.
- Several servers can share one access token with `UseDistributedTokenStore()`.

In a web app, add **MpesaSharp.AspNetCore** to receive callbacks. The full guide is in the project's repository.

Needs .NET 10 or later. A community project, not made or endorsed by Safaricom.

If MpesaSharp saves you work, you can support it at https://github.com/sponsors/manegene.
