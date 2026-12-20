using System.Text;
using System.Text.Json.Nodes;

namespace MpesaSharp.Checks;

/// <summary>What goes to Safaricom must match the samples on the Daraja portal, down to its odd spellings.</summary>
internal static class RequestChecks
{
    public static (string, Func<Task>)[] All =>
    [
        ("STK Push to a pay bill", StkPayBill),
        ("STK Push to a till keeps the store number and pays the till", StkTill),
        ("STK Push refuses bad values before sending", StkBadValues),
        ("C2B registration", C2BRegister),
        ("C2B refuses URLs Safaricom would refuse, and simulation in production", C2BRefusals),
        ("B2C payout", Payout),
        ("Pochi payout", Pochi),
        ("B2B payments", Business),
        ("B2B Express Checkout", TillPrompt),
        ("Balance, status, reversal and tax", Account),
        ("QR code", Qr),
        ("Ratiba standing order", StandingOrder),
        ("Pull transactions", Pull),
        ("Lipa na Bonga", Bonga),
        ("Bill Manager", Bills),
        ("Identity checks", Identity),
        ("Unknown endpoints can be called, other hosts cannot", Raw),
    ];

    private static async Task StkPayBill()
    {
        var daraja = new FakeDaraja().Answers("""{"MerchantRequestID":"m-1","CheckoutRequestID":"ws_CO_1","ResponseCode":"0","CustomerMessage":"Success"}""");
        var response = await daraja.Client().Stk.PushAsync(new()
        {
            PhoneNumber = "0712 345 678", Amount = 100, AccountReference = "INV-001", Description = "Two bags of cement",
        });

        Expect.Same("ws_CO_1", response.CheckoutRequestId);
        var sent = daraja.Last;
        Expect.Same("https://sandbox.safaricom.co.ke/mpesa/stkpush/v1/processrequest", sent.Url.ToString());
        Expect.SameList(
            ["BusinessShortCode", "Password", "Timestamp", "TransactionType", "Amount", "PartyA", "PartyB", "PhoneNumber", "CallBackURL", "AccountReference", "TransactionDesc"],
            sent.Fields);
        Expect.Same("token-1", sent.Token);
        Expect.Same("CustomerPayBillOnline", sent["TransactionType"]);
        Expect.Same("600984", sent["PartyB"]);
        Expect.Same("254712345678", sent["PartyA"]);
        Expect.Same("100", sent["Amount"]);
        Expect.Same("Two bags of c", sent["TransactionDesc"]);
        Expect.True(sent["CallBackURL"]!.StartsWith("https://shop.example.com/payments/callbacks/default/") && sent["CallBackURL"]!.EndsWith("/stk"));
        Expect.Same($"600984passkey{sent["Timestamp"]}", Encoding.UTF8.GetString(Convert.FromBase64String(sent["Password"]!)));
    }

    private static async Task StkTill()
    {
        var daraja = new FakeDaraja();
        await daraja.Client(o => o.TillNumber = "5551234").Stk.PushAsync(new() { PhoneNumber = "0712345678", Amount = 1, AccountReference = "A" });
        Expect.Same("CustomerBuyGoodsOnline", daraja.Last["TransactionType"]);
        Expect.Same("600984", daraja.Last["BusinessShortCode"]);
        Expect.Same("5551234", daraja.Last["PartyB"]);
    }

    private static async Task StkBadValues()
    {
        var daraja = new FakeDaraja();
        foreach (var (amount, reference) in new[] { (99.5m, "A"), (0m, "A"), (-5m, "A"), (100m, "A-REFERENCE-THAT-IS-TOO-LONG"), (100m, " ") })
        {
            await Expect.Throws<MpesaValidationException>(() =>
                daraja.Client().Stk.PushAsync(new() { PhoneNumber = "0712345678", Amount = amount, AccountReference = reference }));
        }

        Expect.Same(0, daraja.Requests.Count);
    }

    private static async Task C2BRegister()
    {
        var daraja = new FakeDaraja().Answers("""{"OriginatorCoversationID":"c-1","ResponseCode":"0","ResponseDescription":"Success"}""");
        var answer = await daraja.Client().C2B.RegisterUrlsAsync(C2BDefaultAction.Cancel);
        Expect.Same("c-1", answer.OriginatorConversationId);
        Expect.Same("/mpesa/c2b/v2/registerurl", daraja.Last.Url.AbsolutePath);
        Expect.Same("Cancelled", daraja.Last["ResponseType"]);
        Expect.True(daraja.Last["ConfirmationURL"]!.EndsWith("/c2b/confirmation"));
        Expect.True(daraja.Last["ValidationURL"]!.EndsWith("/c2b/validation"));
    }

    private static async Task C2BRefusals()
    {
        await Expect.Throws<MpesaValidationException>(() =>
            new FakeDaraja().Client().C2B.RegisterUrlsAsync(confirmationUrl: "https://shop.example.com/mpesa/confirm"));
        await Expect.Throws<MpesaValidationException>(() =>
            new FakeDaraja().Client(o => o.Environment = MpesaEnvironment.Production).C2B.SimulateAsync("0712345678", 10, "A1"));
    }

    private static async Task Payout()
    {
        var daraja = new FakeDaraja();
        await daraja.Client(o => o.PayoutShortCode = "600992").B2C.SendAsync(new()
        {
            PhoneNumber = "+254705912645", Amount = 10, Type = PayoutType.Salary, OriginatorConversationId = "payout-7",
        });

        var sent = daraja.Last;
        Expect.Same("/mpesa/b2c/v3/paymentrequest", sent.Url.AbsolutePath);
        Expect.SameList(
            ["OriginatorConversationID", "InitiatorName", "SecurityCredential", "CommandID", "Amount", "PartyA", "PartyB", "Remarks", "QueueTimeOutURL", "ResultURL", "Occassion"],
            sent.Fields);
        Expect.Same("payout-7", sent["OriginatorConversationID"]);
        Expect.Same("SalaryPayment", sent["CommandID"]);
        Expect.Same("600992", sent["PartyA"]);
        Expect.Same("254705912645", sent["PartyB"]);
        Expect.True(sent["ResultURL"]!.EndsWith("/payout"));
        Expect.True(sent["QueueTimeOutURL"]!.EndsWith("/payout/timeout"));
        Expect.True(sent.Body.Contains("credential+/==")); // base64 must not turn into \u002B
    }

    private static async Task Pochi()
    {
        var daraja = new FakeDaraja();
        await daraja.Client().B2C.SendToPochiAsync(new() { PhoneNumber = "0110123456", Amount = 50 });
        Expect.Same("/mpesa/b2pochi/v1/paymentrequest", daraja.Last.Url.AbsolutePath);
        Expect.Same("BusinessPayToPochi", daraja.Last["CommandID"]);
        Expect.True(Guid.TryParse(daraja.Last["OriginatorConversationID"], out _));
    }

    private static async Task Business()
    {
        var daraja = new FakeDaraja();
        var b2b = daraja.Client().B2B;
        BusinessPaymentRequest payment = new() { ToShortCode = "000000", Amount = 239, AccountReference = "353353", OnBehalfOfPhoneNumber = "0700000000" };
        await b2b.PayBillAsync(payment);
        await b2b.BuyGoodsAsync(payment);
        await b2b.TopUpPayoutAccountAsync(payment);
        await b2b.MoveWorkingToUtilityAsync(1000);

        Expect.SameList(
            ["BusinessPayBill", "BusinessBuyGoods", "BusinessPayToBulk", "BusinessTransferFromMMFToUtility"],
            daraja.Requests.Select(r => r["CommandID"]!));
        Expect.True(daraja.Requests.All(r =>
            r.Url.AbsolutePath == "/mpesa/b2b/v1/paymentrequest" && r["SenderIdentifierType"] == "4" && r["RecieverIdentifierType"] == "4"));
        Expect.Same("254700000000", daraja.Requests.First()["Requester"]);
        Expect.Same(null, daraja.Last["Requester"]);
    }

    private static async Task TillPrompt()
    {
        var daraja = new FakeDaraja().Answers("""{"code":"0","status":"USSD Initiated Successfully"}""");
        var id = await daraja.Client(o => o.PartnerName = "Vendor").B2B
            .RequestPaymentFromTillAsync(new() { FromTillNumber = "000001", Amount = 100, PaymentReference = "ref" });
        Expect.Same("/v1/ussdpush/get-msisdn", daraja.Last.Url.AbsolutePath);
        Expect.SameList(["primaryShortCode", "receiverShortCode", "amount", "paymentRef", "callbackUrl", "partnerName", "RequestRefID"], daraja.Last.Fields);
        Expect.Same(id, daraja.Last["RequestRefID"]);
    }

    private static async Task Account()
    {
        var daraja = new FakeDaraja();
        var account = daraja.Client().Account;
        await account.RequestBalanceAsync();
        await account.QueryTransactionAsync("NEF61H8J60");
        await account.QueryTransactionByConversationAsync("payout-7", shortCode: "600992");
        await account.ReverseAsync("PDU91HIVIT", 200);
        await account.PayTaxAsync("PRN123", 239);

        var sent = daraja.Requests.ToArray();
        Expect.SameList(
            ["/mpesa/accountbalance/v1/query", "/mpesa/transactionstatus/v1/query", "/mpesa/transactionstatus/v1/query", "/mpesa/reversal/v1/request", "/mpesa/b2b/v1/remittax"],
            sent.Select(r => r.Url.AbsolutePath));
        Expect.Same("NEF61H8J60", sent[1]["TransactionID"]);
        Expect.True(sent[1].Fields.Contains("Occasion"));
        Expect.Same(null, sent[2]["TransactionID"]);
        Expect.Same("payout-7", sent[2]["OriginalConversationID"]);
        Expect.Same("600992", sent[2]["PartyA"]);
        Expect.Same("11", sent[3]["RecieverIdentifierType"]);
        Expect.True(!sent[3].Fields.Contains("Occassion"));
        Expect.Same("572572", sent[4]["PartyB"]);
        Expect.Same("PRN123", sent[4]["AccountReference"]);
    }

    private static async Task Qr()
    {
        var daraja = new FakeDaraja().Answers("""{"ResponseCode":"AG_20191219_000043fdf61864fe9ff5","ResponseDescription":"QR Code Successfully Generated.","QRCode":"aGVsbG8="}""");
        var qr = await daraja.Client().Qr.GenerateAsync(new()
        {
            MerchantName = "Duka", Reference = "INV", Amount = 1, Type = QrTransactionType.BuyGoods, Receiver = "373132",
        });
        Expect.SameList("hello"u8.ToArray(), qr.ToPng());
        Expect.Same("""{"MerchantName":"Duka","RefNo":"INV","Amount":1,"TrxCode":"BG","CPI":"373132","Size":"300"}""", daraja.Last.Body);
    }

    private static async Task StandingOrder()
    {
        var daraja = new FakeDaraja().Answers(
            """{"ResponseHeader":{"responseRefID":"r-1","responseCode":"200","responseDescription":"Request accepted"},"ResponseBody":{"responseCode":"200"}}""");
        var order = await daraja.Client().StandingOrders.CreateAsync(new()
        {
            Name = "Rent A4", PhoneNumber = "0708374149", Amount = 4500, Frequency = StandingOrderFrequency.Monthly,
            StartDate = new(2026, 12, 21), EndDate = new(2027, 12, 21), AccountReference = "A4",
        });
        Expect.Same("r-1", order.ResponseReferenceId);
        Expect.Same("/standingorder/v1/createStandingOrderExternal", daraja.Last.Url.AbsolutePath);
        Expect.Same("5", daraja.Last["Frequency"]);
        Expect.Same("20261221", daraja.Last["StartDate"]);
        Expect.Same("4", daraja.Last["ReceiverPartyIdentifierType"]);
        Expect.Same(order.RequestId, daraja.Last["CustomStoId"]);
    }

    private static async Task Pull()
    {
        var daraja = new FakeDaraja()
            .Answers("""
                {"ResponseCode":"1000","ResponseMessage":"Success","Response":[[{"transactionId":"yzlyrEsRG1","trxDate":"2020-08-05T10:13:00Z",
                "msisdn":722000000,"sender":"UAT2","transactiontype":"c2b-pay-bill-debit","billreference":"37207636392","amount":"168.00"}]]}
                """)
            .Answers("""{"ResponseCode":"1001","ResponseMessage":"No transactions","Response":"[[]]"}""");
        var pull = daraja.Client().PullTransactions;
        DateTimeOffset from = new(2020, 8, 5, 0, 0, 0, TimeSpan.Zero);

        var payment = (await pull.QueryAsync(from, from.AddHours(12))).Single();
        Expect.Same(("yzlyrEsRG1", 168m, "722000000"), (payment.Receipt, payment.Amount, payment.PhoneNumber!));
        Expect.Same(new DateTimeOffset(2020, 8, 5, 10, 13, 0, TimeSpan.Zero), payment.Date!.Value);
        Expect.Same("2020-08-05 03:00:00", daraja.Last["StartDate"]); // Nairobi time
        Expect.Same(0, (await pull.QueryAsync(from, from.AddHours(12))).Count);
    }

    private static async Task Bonga()
    {
        var daraja = new FakeDaraja()
            .Answers("""{"header":{"responseCode":200,"responseMessage":"Success"},"body":{"amount":"8","points":"40","rate":"0.2"}}""")
            .Answers("""{"header":{"responseCode":200,"responseMessage":"Success"},"body":null}""");
        var bonga = daraja.Client().Bonga;
        var quote = await bonga.QuoteAsync(40);
        await bonga.RedeemAsync("0712345678", quote, "INV-1");
        Expect.Same(new BongaQuote(40, 8, 0.2m), quote);
        Expect.Same(
            """{"msisdn":"254712345678","amount":"8","bongaPoints":"40","conversionRate":"0.2","shortCode":"600984","accountNumber":"INV-1"}""",
            daraja.Last.Body);
    }

    private static async Task Bills()
    {
        const string ok = """{"rescode":"200","resmsg":"Success"}""";
        var daraja = new FakeDaraja()
            .Answers("""{"app_key":"AG_2376487236_126732989KJ","resmsg":"Success","rescode":"200"}""").Answers(ok).Answers(ok).Answers(ok).Answers(ok)
            .Answers("""{"Status_Message":"partially or fully paid invoices cannot be cancelled.","resmsg":"Conflict","rescode":"409","errors":[]}""");
        var bills = daraja.Client(o => o.BillManagerAppKey = "the-app-key").BillManager;
        BillInvoice invoice = new()
        {
            ExternalReference = "#9932340", CustomerName = "Jane", PhoneNumber = "254722000000", InvoiceName = "Rent", BilledPeriod = "August 2026",
            DueDate = new(2026, 8, 31), AccountReference = "A1", Amount = 800, Items = [new("food", 700), new("water", 100)],
        };

        Expect.Same("AG_2376487236_126732989KJ", await bills.OptInAsync(new() { Email = "a@b.co", ContactPhoneNumber = "0710000000" }));
        await bills.SendInvoiceAsync(invoice);
        await bills.SendInvoicesAsync([invoice, invoice with { ExternalReference = "2" }]);
        await bills.CancelInvoicesAsync(["1"]);
        await bills.CancelInvoicesAsync(["1", "2"]);

        var sent = daraja.Requests.ToArray();
        Expect.Same("0722000000", sent[1]["billedPhoneNumber"]);
        Expect.True(sent[1].Body.Contains("""{"itemName":"food","amount":"700"}"""));
        Expect.Same(null, sent[1].AppKey);
        Expect.Same(2, sent[2].Json.GetArrayLength());
        Expect.Same("the-app-key", sent[2].AppKey);
        Expect.True(sent[3].Url.AbsolutePath.EndsWith("/cancel-single-invoice"));
        Expect.Same("""[{"externalReference":"1"},{"externalReference":"2"}]""", sent[4].Body);
        Expect.Same("409", (await Expect.Throws<MpesaApiException>(() => bills.CancelInvoicesAsync(["113"]))).ErrorCode);
    }

    private static async Task Identity()
    {
        var daraja = new FakeDaraja()
            .Answers("""{"responseCode":"4000","status":"true"}""")
            .Answers("""{"responseCode":"4001","status":"false"}""")
            .Answers("""{"responseCode":"200","responseDesc":"Success","lastSwapDate":"01-01-1900 00:00"}""")
            .Answers("""{"responseCode":"200","imsi":"92338","lastSwapDate":"01-05-2022","msisdnRegistrationDate":"01-03-2022"}""");
        var identity = daraja.Client().Identity;

        Expect.True(await identity.NumberMatchesIdAsync("0710860780", IdDocumentType.NationalId, "454353453"));
        Expect.Same("01", daraja.Last["idType"]);
        Expect.True(!await identity.NumberMatchesIdAsync("0710860780", IdDocumentType.Passport, "454353453"));
        Expect.True(!(await identity.GetLastSimSwapAsync("0722000000")).SwappedRecently);
        Expect.Same(new DateTimeOffset(2022, 5, 1, 0, 0, 0, TimeSpan.FromHours(3)), (await identity.GetSimDetailsAsync("0722000000")).LastSwapDate!.Value);
    }

    private static async Task Raw()
    {
        var daraja = new FakeDaraja().Answers("""{"hello":"world"}""");
        var client = daraja.Client();
        Expect.Same("world", (await client.PostAsync("/new/v1/thing", new JsonObject { ["a"] = 1 })).GetProperty("hello").GetString());
        Expect.Same("https://sandbox.safaricom.co.ke/new/v1/thing", daraja.Last.Url.ToString());
        foreach (var bad in new[] { "https://evil.example/steal", "//evil.example/steal" })
            await Expect.Throws<MpesaValidationException>(() => client.PostAsync(bad, new JsonObject()));
        Expect.Same(1, daraja.Requests.Count);
    }
}
