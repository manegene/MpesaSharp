# When something goes wrong

Every error is an `MpesaException`. The type tells you what to do:

| Exception | What happened | What to do |
|---|---|---|
| `MpesaValidationException` | A value was wrong. Nothing was sent. | Fix the value. The message says which one. |
| `MpesaConfigurationException` | A setting is missing. Nothing was sent. | Fix the setting. The message names it. |
| `MpesaConnectionException` | Safaricom could not be reached. Nothing was processed. | Try again later. |
| `MpesaApiException` | Safaricom said no. No money moved. | Read `ErrorCode` and `Message`. Try again only if `CanRetry` is true. |
| `MpesaOutcomeUnknownException` | The request was sent, but no clear answer came back. | **Do not just try again.** See below. |

```csharp
try
{
    await mpesa.B2C.SendAsync(payout);
}
catch (MpesaOutcomeUnknownException)
{
    await MarkAsUnknownAsync(payout); // money may have moved
}
catch (MpesaException e) when (e.CanRetry)
{
    await TryLaterAsync(payout);
}
catch (MpesaException e)
{
    await MarkAsFailedAsync(payout, e.Message);
}
```

## The unknown outcome

Suppose your server sends a payout and the connection drops. Did the money go? You cannot tell from your side. Many integrations treat this as a failure, send it again and pay twice.

**Payouts (B2C and Pochi).** Send it again with the *same* `OriginatorConversationId`. Safaricom refuses a duplicate with error `500.002.1001`, which tells you that the first one went in. You can also look it up:

```csharp
await mpesa.Account.QueryTransactionByConversationAsync("salary-981");
```

**STK Push.** Wait for the callback. The customer may already have the prompt.

**Everything else.** Wait for the callback. If it does not come, check the M-Pesa portal before you send it again.

If you cancel a call yourself with a `CancellationToken`, you get the usual `OperationCanceledException`. For a payment, treat that as unknown too. It is safer not to pass a request's token to a payout at all, so that a closed browser tab cannot interrupt it.

## What the library retries for you

Only calls that cannot move money: getting a token, balance and status requests, QR codes and similar. It tries up to three times. It also replaces an access token that Safaricom refuses and sends the request once more, which is safe because a request with a bad token is never processed.

Do not add a retry policy to the HTTP client. It would repeat payments.

## Common errors

| You see | Usual cause |
|---|---|
| "refused the consumer key and secret" | Sandbox keys with `Production`, or the other way round |
| `500.001.1001` Wrong credentials | The passkey does not belong to this short code |
| `500.001.1001` Unable to lock subscriber | The customer has another prompt open. Wait a minute |
| `400.002.02` Invalid CallBackURL | The address is not public, or not HTTPS |
| `403.001` | The API is not switched on for your app |
| Result code `2001` on a payout | Wrong initiator name or password, or the 90-day password has expired |
| Result code `1` on a payout | Not enough money in the *utility* account |
| Result code `21` | The API operator does not have the role for this API |
