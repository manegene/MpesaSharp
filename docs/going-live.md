# Going live

## On the Daraja portal

- [ ] Go live with your app. Safaricom emails you the production passkey.
- [ ] Ask for the APIs that need an agreement: Ratiba, the identity checks and SIM swap.
- [ ] If you want to refuse C2B payments, ask apisupport@safaricom.co.ke to switch on external validation.

## On the M-Pesa organisation portal

Only for payouts, B2B, balance, status, reversals and tax:

- [ ] Create an operator with **API** access. Its username is `InitiatorName`.
- [ ] Give it the role for each API you use, for example "ORG B2C API initiator" or "Org Reversals Initiator".
- [ ] Have its password set, and put it in `InitiatorPassword`.
- [ ] Set a reminder: **the password expires after 90 days.** When it does, every payout fails with result code 2001.

## In your app

- [ ] `Environment` is `Production`, with production keys, short code and passkey.
- [ ] For a till, `ShortCode` is the store number and `TillNumber` is the till.
- [ ] All secrets come from environment variables or a secret store.
- [ ] `Callbacks:BaseUrl` is your real HTTPS address.
- [ ] `Callbacks:Secret` is long, random and not the one you use for testing.
- [ ] More than one server? `UseDistributedTokenStore()` is on.
- [ ] The receipt column has a unique index.
- [ ] Something checks on payments whose callback never came.
- [ ] Payouts set their own `OriginatorConversationId`.

## First day

1. Pay yourself KES 1 with STK Push, and check that the callback arrives.
2. Register your C2B URLs, **once**, and pay your own pay bill.
3. Send yourself one small payout.
4. Compare everything with the statement on the M-Pesa portal.

## About the bundled certificates

`InitiatorPassword` is encrypted with a Safaricom certificate that comes with this library. The certificates show expiry dates in the past. That is how Safaricom distributes them, and it does not matter here, because only the public key is used. If Safaricom publishes new ones, point `CertificatePath` at the file, or set `SecurityCredential` to a value you made on the portal.
