# Many shops, many servers

## More than one short code

If you know them in advance, give each one a name:

```csharp
builder.Services
    .AddMpesa(builder.Configuration.GetSection("Mpesa"))
    .AddClient("payouts", builder.Configuration.GetSection("MpesaPayouts"));
```

Inject `IMpesaClientFactory` and pick one:

```csharp
IMpesaClient payouts = factory.Get("payouts");
```

## A platform where every shop has its own pay bill

Load the settings from your database and make a client whenever you need one. It is cheap: connections and tokens are shared underneath.

```csharp
public class ShopPayments(IMpesaClientFactory factory, ShopDb db)
{
    public async Task<IMpesaClient> ForShopAsync(int shopId)
    {
        var shop = await db.FindShopAsync(shopId);
        return factory.Create($"shop-{shopId}", new MpesaOptions
        {
            Environment = MpesaEnvironment.Production,
            ConsumerKey = shop.ConsumerKey,
            ConsumerSecret = shop.ConsumerSecret,
            ShortCode = shop.ShortCode,
            Passkey = shop.Passkey,
        });
    }
}
```

The name travels with the callback, so your handler knows whose payment it is:

```csharp
public class ShopCallbacks : MpesaCallbackHandler
{
    public override Task OnStkAsync(StkCallback callback, MpesaCallbackContext context, CancellationToken cancellationToken)
    {
        var shop = context.ClientName; // "shop-42"
        return Task.CompletedTask;
    }
}
```

Each shop has its own callback token, so knowing the URLs of one shop does not let anyone fake payments for another. You only configure one `Callbacks:Secret`. When you use `Create` for everything, call `AddMpesa` with just the callback settings:

```csharp
builder.Services.AddMpesa(callbacks: c =>
{
    c.BaseUrl = "https://platform.example.com";
    c.Secret = builder.Configuration["CallbackSecret"];
});
```

Encrypt shop credentials in your database, for example with ASP.NET Core Data Protection.

## More than one server

Safaricom's documentation says that each new access token **cancels the previous one**. Two servers that each fetch their own keep locking each other out, which shows up as random "Invalid Access Token" errors under load. Share the token through a distributed cache:

```csharp
builder.Services.AddStackExchangeRedisCache(o => o.Configuration = "localhost:6379");

builder.Services
    .AddMpesa(builder.Configuration.GetSection("Mpesa"))
    .UseDistributedTokenStore();
```

Any `IDistributedCache` works. If the cache goes down, each server falls back to its own memory and payments continue. Tokens are live credentials for up to an hour, so protect the cache like a database. The same applies to two *different* apps that use one consumer key: give each its own Daraja app.

Inside one server, calls made at the same time share one token request.

## Sending many payouts

Safaricom limits how many requests you may send each second, and the limit depends on your agreement. Put payouts in a queue, send a few at a time, and wait when `CanRetry` is true:

```csharp
await Parallel.ForEachAsync(payouts, new ParallelOptions { MaxDegreeOfParallelism = 5 }, async (payout, _) =>
{
    await mpesa.B2C.SendAsync(payout);
});
```
