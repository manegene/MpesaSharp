# API coverage

Request and callback formats were taken from two independent copies of the Daraja portal documentation, one from 2025 and one from August 2026. Where they differ, the newer one wins.

The test suite checks the library against the samples in that documentation. **It does not call Safaricom.** Please report anything that behaves differently in the sandbox or in production.

| API | Endpoint | Status |
|---|---|---|
| Authorization | `oauth/v1/generate` | Follows the portal |
| M-Pesa Express | `mpesa/stkpush/v1/processrequest` | Follows the portal |
| M-Pesa Express Query | `mpesa/stkpushquery/v1/query` | Follows the portal |
| C2B | `mpesa/c2b/v2/registerurl`, `simulate` | Follows the portal |
| B2C | `mpesa/b2c/v3/paymentrequest` | Follows the portal |
| Business to Pochi | `mpesa/b2pochi/v1/paymentrequest` | Follows the portal |
| Business Pay Bill, Buy Goods, B2C Top Up | `mpesa/b2b/v1/paymentrequest` | Follows the portal |
| Working to utility transfer | `mpesa/b2b/v1/paymentrequest` | Command is documented, but its fields are not. Assumes both sides are your short code |
| B2B Express Checkout | `v1/ussdpush/get-msisdn` | Follows the portal |
| Account Balance | `mpesa/accountbalance/v1/query` | Follows the portal |
| Transaction Status | `mpesa/transactionstatus/v1/query` | Follows the portal |
| Reversal | `mpesa/reversal/v1/request` | Follows the portal |
| Tax Remittance | `mpesa/b2b/v1/remittax` | Follows the portal (2025) |
| Dynamic QR | `mpesa/qrcode/v1/generate` | Follows the portal |
| M-Pesa Ratiba | `standingorder/v1/createStandingOrderExternal` | The portal contradicts itself on frequency codes and transaction types. Test before use |
| Pull Transactions | `pulltransactions/v1/register`, `query` | The portal contradicts itself on GET or POST for the query. Uses POST |
| Bill Manager | `v1/billmanager-invoice/*` | Follows the portal |
| Lipa na Bonga | `v1/lipa/na/bonga/*` | The portal also lists header fields it does not explain. Test before use |
| Mobile Number Validation | `v1/KYC-validation/validateID` | Follows the portal |
| SIM Swap, IMSI | `imsi/v2/checkATI`, `imsi/v1/checkATI` | Follows the portal |
| B2C Hakikisha | `mpesa/b2c/hakikisha/v1/hakikisha` | Format taken from another library. Unconfirmed |

Not included:

- **C2B Hakikisha** and **B2B Hakikisha**: no public description of the format.
- **Age on Network**: no public description found. The IMSI API returns the registration date.
- **Mobile Data Bundles** and **IoT SIM Management**: on the Daraja portal, but not part of M-Pesa.

`mpesa.PostAsync` can call any of these once you have the documentation.
