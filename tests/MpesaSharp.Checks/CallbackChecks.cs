using System.Net;
using System.Text;
using MpesaSharp.AspNetCore;
using MpesaSharp.Callbacks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MpesaSharp.Checks;

/// <summary>Posts the portal's sample callbacks to a real server over HTTP, the way Safaricom would.</summary>
internal static class CallbackChecks
{
    private static readonly TimeSpan Nairobi = TimeSpan.FromHours(3);

    private const string C2B = """
        {"TransactionType":"Pay Bill","TransID":"RKL51ZDR4F","TransTime":"20231121121325","TransAmount":"5.00","BusinessShortCode":"600966",
        "BillRefNumber":"INV-9","InvoiceNumber":"","OrgAccountBalance":"25.00","ThirdPartyTransID":"","MSISDN":"2547 ***** 126","FirstName":"NICHOLAS","MiddleName":"","LastName":""}
        """;

    public static (string, Func<Task>)[] All =>
    [
        ("Callback: paid STK Push", StkPaid),
        ("Callback: cancelled STK Push", StkCancelled),
        ("Callback: C2B validation and confirmation", C2BFlow),
        ("Callback: payout", Payout),
        ("Callback: failure with an object where a list belongs", FailedResult),
        ("Callback: account balances", Balances),
        ("Callback: transaction status with repeated and missing values", TransactionStatus),
        ("Callback: reversal codes with letters", Reversal),
        ("Callback: till payment, standing order and bill payment", OtherShapes),
        ("Callback: timeouts have their own method", Timeouts),
        ("Callback: forged callbacks are refused", Forged),
        ("Callback: shops made at run time keep their name", RunTimeShops),
        ("Callback: nonsense is a 400", Nonsense),
        ("Callback: an error in the app is a 500", HandlerError),
        ("Callback: addresses can be limited", Addresses),
        ("Callback: a short secret stops the app from starting", ShortSecret),
    ];

    private static async Task StkPaid()
    {
        var (callback, context, answer) = await ReceiveAsync<StkCallback>(MpesaCallbackKind.Stk, """
            {"Body":{"stkCallback":{"MerchantRequestID":"29115-34620561-1","CheckoutRequestID":"ws_CO_191220191020363925","ResultCode":0,
            "ResultDesc":"The service request is processed successfully.","CallbackMetadata":{"Item":[{"Name":"Amount","Value":1.0},
            {"Name":"MpesaReceiptNumber","Value":"NLJ7RT61SV"},{"Name":"Balance"},{"Name":"TransactionDate","Value":20191219102115},{"Name":"PhoneNumber","Value":254708374149}]}}}}
            """);
        Expect.Same("""{"ResultCode":0,"ResultDesc":"Accepted"}""", answer);
        Expect.Same((true, 1m, "NLJ7RT61SV", "254708374149"), (callback.IsPaid, callback.Amount!.Value, callback.Receipt!, callback.PhoneNumber!));
        Expect.Same(new DateTimeOffset(2019, 12, 19, 10, 21, 15, Nairobi), callback.Date!.Value);
        Expect.Same("default", context.ClientName);
    }

    private static async Task StkCancelled()
    {
        var (callback, _, _) = await ReceiveAsync<StkCallback>(MpesaCallbackKind.Stk,
            """{"Body":{"stkCallback":{"MerchantRequestID":"m","CheckoutRequestID":"c","ResultCode":1032,"ResultDesc":"Request cancelled by user"}}}""");
        Expect.Same(StkOutcome.Cancelled, callback.Outcome);
        Expect.Same(null, callback.Amount);
    }

    private static async Task C2BFlow()
    {
        var recorder = new Recorder
        {
            Decide = p => p.AccountNumber == "INV-9" ? C2BValidation.Accept("my-id") : C2BValidation.Reject(C2BRejection.InvalidAccountNumber),
        };
        await using var app = await StartAsync(recorder);

        var yes = await app.PostAsync(MpesaCallbackKind.C2BValidation, C2B);
        Expect.Same("""{"ResultCode":"0","ResultDesc":"Accepted","ThirdPartyTransID":"my-id"}""", await yes.Content.ReadAsStringAsync());
        var no = await app.PostAsync(MpesaCallbackKind.C2BValidation, C2B.Replace("INV-9", "nope"));
        Expect.Same("""{"ResultCode":"C2B00012","ResultDesc":"Rejected"}""", await no.Content.ReadAsStringAsync());

        await app.PostAsync(MpesaCallbackKind.C2BConfirmation, C2B);
        var payment = (C2BPayment)recorder.Received!;
        Expect.Same(("RKL51ZDR4F", 5m, 25m, "2547 ***** 126"), (payment.Receipt, payment.Amount, payment.AccountBalance!.Value, payment.MaskedPhoneNumber!));
    }

    private static async Task Payout()
    {
        var (result, _, _) = await ReceiveAsync<PayoutResult>(MpesaCallbackKind.Payout, """
            {"Result":{"ResultType":0,"ResultCode":0,"ResultDesc":"ok","OriginatorConversationID":"payout-7","ConversationID":"AG_1","TransactionID":"SG632NMUAB",
            "ResultParameters":{"ResultParameter":[{"Key":"TransactionAmount","Value":10},{"Key":"ReceiverPartyPublicName","Value":"254705912645 - JANE DOE"},
            {"Key":"TransactionCompletedDateTime","Value":"06.07.2024 22:48:52"},{"Key":"B2CUtilityAccountAvailableFunds","Value":8959269.6}]}}}
            """);
        Expect.Same((true, "payout-7", 10m, 8959269.6m), (result.IsSuccess, result.OriginatorConversationId, result.Amount!.Value, result.UtilityBalance!.Value));
        Expect.Same(new DateTimeOffset(2024, 7, 6, 22, 48, 52, Nairobi), result.Date!.Value);
    }

    private static async Task FailedResult()
    {
        var (result, _, _) = await ReceiveAsync<BusinessPaymentResult>(MpesaCallbackKind.B2B, """
            {"Result":{"ResultType":0,"ResultCode":2001,"ResultDesc":"The initiator information is invalid.","TransactionID":"OAK0000000",
            "ResultParameters":{"ResultParameter":{"Key":"BOCompletedTime","Value":20200120164825}},"ReferenceData":{"ReferenceItem":{"Key":"QueueTimeoutURL","Value":"x"}}}}
            """);
        Expect.Same((false, "2001", "20200120164825"), (result.IsSuccess, result.ResultCode, result.Values["BOCompletedTime"]!));
    }

    private static async Task Balances()
    {
        var (result, _, _) = await ReceiveAsync<AccountBalanceResult>(MpesaCallbackKind.AccountBalance, """
            {"Result":{"ResultCode":0,"ResultDesc":"ok","ResultParameters":{"ResultParameter":[{"Key":"AccountBalance",
            "Value":"Working Account|KES|700000.00|700000.00|0.00|0.00&Utility Account|KES|228037.00|228000.00|37.00|0.00&Charges Paid Account|KES|-1540.00|-1540.00|0.00|0.00"},
            {"Key":"BOCompletedTime","Value":20200109125710}]}}}
            """);
        Expect.Same(3, result.Accounts.Count);
        Expect.Same(new AccountBalance("Utility Account", "KES", 228037, 228000, 37, 0), result.Find("utility"));
        Expect.Same(-1540m, result.Find("Charges")!.Current);
    }

    private static async Task TransactionStatus()
    {
        var (result, _, _) = await ReceiveAsync<TransactionStatusResult>(MpesaCallbackKind.TransactionStatus, """
            {"Result":{"ResultCode":0,"ResultDesc":"ok","ResultParameters":{"ResultParameter":[{"Key":"DebitPartyName","Value":"600310 - Shop"},
            {"Key":"DebitPartyName","Value":"254708374149 - John Doe"},{"Key":"TransactionReason"},{"Key":"TransactionStatus","Value":"Completed"},
            {"Key":"Amount","Value":"300"},{"Key":"ReceiptNo","Value":"MBN31H462N"}]},"ReferenceData":{"ReferenceItem":{"Key":"Occasion"}}}}
            """);
        Expect.Same((true, "MBN31H462N", 300m), (result.IsCompleted, result.Receipt!, result.Amount!.Value));
        Expect.SameList(["600310 - Shop", "254708374149 - John Doe"], result.Parties);
        Expect.Same(null, result.Values["TransactionReason"]);
    }

    private static async Task Reversal()
    {
        var (result, _, _) = await ReceiveAsync<ReversalResult>(MpesaCallbackKind.Reversal,
            """{"Result":{"ResultCode":"R000002","ResultDesc":"The OriginalTransactionID is invalid."}}""");
        Expect.Same((false, "R000002"), (result.IsSuccess, result.ResultCode));
    }

    private static async Task OtherShapes()
    {
        var (till, _, _) = await ReceiveAsync<TillPaymentCallback>(MpesaCallbackKind.B2BExpress,
            """{"resultCode":"0","resultDesc":"ok","amount":"71.0","requestId":"r-1","transactionId":"RDQ01NFT1Q","status":"SUCCESS"}""");
        Expect.Same((true, 71m, "RDQ01NFT1Q"), (till.IsPaid, till.Amount!.Value, till.Receipt!));

        var (order, _, _) = await ReceiveAsync<StandingOrderCallback>(MpesaCallbackKind.StandingOrder, """
            {"ResponseHeader":{"responseRefID":"a","requestRefID":"b","responseCode":"1037","responseDescription":"Error"},
            "ResponseBody":{"ResponseData":[{"Name":"TransactionID","Value":"0000000000"},{"Name":"Status","Value":"ERROR"}]}}
            """);
        Expect.Same((false, "b", "ERROR"), (order.IsCreated, order.RequestId, order.Values["status"]!));

        var (bill, _, answer) = await ReceiveAsync<BillPayment>(MpesaCallbackKind.BillManager,
            """{"transactionId":"RJB53MYR1N","paidAmount":"5000","msisdn":"254710119383","dateCreated":"2021-09-15","accountReference":"LG9","shortCode":"349350"}""");
        Expect.Same(5000m, bill.Amount);
        Expect.Same("""{"resmsg":"Success","rescode":"200"}""", answer);
    }

    private static async Task Timeouts()
    {
        var recorder = new Recorder();
        await using var app = await StartAsync(recorder);
        await app.PostAsync(MpesaCallbackKind.Payout, """{"Result":{"ResultCode":1}}""", timeout: true);
        Expect.Same("timeout", recorder.Received);
        Expect.Same(MpesaCallbackKind.Payout, recorder.Context!.Kind);
    }

    private static async Task Forged()
    {
        var recorder = new Recorder();
        await using var app = await StartAsync(recorder);
        // The second one is a token for one shop, used on another.
        foreach (var path in new[] { $"default/{new string('0', 32)}", $"shop-2/{app.Urls.TokenFor("shop-1")}" })
        {
            var response = await app.Http.PostAsync($"/payments/callbacks/{path}/c2b/confirmation", new StringContent(C2B));
            Expect.Same(HttpStatusCode.NotFound, response.StatusCode);
        }

        Expect.Same(null, recorder.Received);
    }

    private static async Task RunTimeShops()
    {
        var recorder = new Recorder();
        await using var app = await StartAsync(recorder);
        await app.PostAsync(MpesaCallbackKind.C2BConfirmation, C2B, client: "shop-42");
        Expect.Same("shop-42", recorder.Context!.ClientName);
    }

    private static async Task Nonsense()
    {
        await using var app = await StartAsync(new Recorder());
        foreach (var body in new[] { "", "not json", "{}", "[]", """{"Body":{"stkCallback":{}}}""" })
            Expect.Same(HttpStatusCode.BadRequest, (await app.PostAsync(MpesaCallbackKind.Stk, body)).StatusCode);
    }

    private static async Task HandlerError()
    {
        foreach (var bug in new Exception[] { new FormatException("a bug in the app"), new System.Text.Json.JsonException("another one") })
        {
            await using var app = await StartAsync(new Recorder { Throws = bug });
            Expect.Same(HttpStatusCode.InternalServerError, (await app.PostAsync(MpesaCallbackKind.C2BConfirmation, C2B)).StatusCode);
        }
    }

    private static async Task Addresses()
    {
        foreach (var (network, expected) in new[]
        {
            ("127.0.0.1", HttpStatusCode.OK), ("127.0.0.0/8", HttpStatusCode.OK), ("196.201.214.0/24", HttpStatusCode.Forbidden),
        })
        {
            await using var app = await StartAsync(new Recorder(), c => c.AllowedNetworks.Add(network));
            Expect.Same(expected, (await app.PostAsync(MpesaCallbackKind.C2BConfirmation, C2B)).StatusCode);
        }
    }

    private static Task ShortSecret() => Expect.Throws<MpesaConfigurationException>(() => StartAsync(new Recorder(), c => c.Secret = "short"));

    private static async Task<(T, MpesaCallbackContext, string)> ReceiveAsync<T>(MpesaCallbackKind kind, string json)
    {
        var recorder = new Recorder();
        await using var app = await StartAsync(recorder);
        var response = await app.PostAsync(kind, json);
        Expect.Same(HttpStatusCode.OK, response.StatusCode);
        return ((T)recorder.Received!, recorder.Context!, await response.Content.ReadAsStringAsync());
    }

    private static async Task<RunningApp> StartAsync(Recorder recorder, Action<MpesaCallbackOptions>? configure = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(recorder);
        builder.Services
            .AddMpesa(callbacks: c =>
            {
                c.BaseUrl = "https://shop.example.com";
                c.Secret = "a-long-enough-secret";
                configure?.Invoke(c);
            })
            .AddCallbackHandler<RecordingHandler>();

        var app = builder.Build();
        app.MapMpesaCallbacks();
        await app.StartAsync();
        return new RunningApp(app);
    }

    private sealed class RunningApp(WebApplication app) : IAsyncDisposable
    {
        public HttpClient Http { get; } = new() { BaseAddress = new Uri(app.Urls.Single()) };
        public MpesaCallbackUrls Urls { get; } = app.Services.GetRequiredService<MpesaCallbackUrls>();

        /// <summary>Posts to the very URL that would have been given to Safaricom.</summary>
        public Task<HttpResponseMessage> PostAsync(MpesaCallbackKind kind, string json, bool timeout = false, string client = "default") =>
            Http.PostAsync(new Uri(Urls.Build(client, kind, timeout)).AbsolutePath, new StringContent(json, Encoding.UTF8, "application/json"));

        public async ValueTask DisposeAsync()
        {
            Http.Dispose();
            await app.DisposeAsync();
        }
    }

    private sealed class Recorder
    {
        public object? Received { get; set; }
        public MpesaCallbackContext? Context { get; set; }
        public Func<C2BPayment, C2BValidation> Decide { get; init; } = _ => C2BValidation.Accept();
        public Exception? Throws { get; init; }
    }

    private sealed class RecordingHandler(Recorder recorder) : MpesaCallbackHandler
    {
        private Task Record(object received, MpesaCallbackContext context)
        {
            if (recorder.Throws is { } e)
                throw e;
            (recorder.Received, recorder.Context) = (received, context);
            return Task.CompletedTask;
        }

        public override Task OnStkAsync(StkCallback c, MpesaCallbackContext x, CancellationToken ct) => Record(c, x);
        public override Task<C2BValidation> OnC2BValidationAsync(C2BPayment p, MpesaCallbackContext x, CancellationToken ct) => Task.FromResult(recorder.Decide(p));
        public override Task OnC2BConfirmationAsync(C2BPayment p, MpesaCallbackContext x, CancellationToken ct) => Record(p, x);
        public override Task OnPayoutAsync(PayoutResult r, MpesaCallbackContext x, CancellationToken ct) => Record(r, x);
        public override Task OnBusinessPaymentAsync(BusinessPaymentResult r, MpesaCallbackContext x, CancellationToken ct) => Record(r, x);
        public override Task OnAccountBalanceAsync(AccountBalanceResult r, MpesaCallbackContext x, CancellationToken ct) => Record(r, x);
        public override Task OnTransactionStatusAsync(TransactionStatusResult r, MpesaCallbackContext x, CancellationToken ct) => Record(r, x);
        public override Task OnReversalAsync(ReversalResult r, MpesaCallbackContext x, CancellationToken ct) => Record(r, x);
        public override Task OnTillPaymentAsync(TillPaymentCallback c, MpesaCallbackContext x, CancellationToken ct) => Record(c, x);
        public override Task OnStandingOrderAsync(StandingOrderCallback c, MpesaCallbackContext x, CancellationToken ct) => Record(c, x);
        public override Task OnBillPaymentAsync(BillPayment p, MpesaCallbackContext x, CancellationToken ct) => Record(p, x);
        public override Task OnTimeoutAsync(MpesaCallbackContext x, CancellationToken ct) => Record("timeout", x);
    }
}
