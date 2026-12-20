using System.Net;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MpesaSharp.Checks;

/// <summary>Tokens, retries and errors: the parts that cost money when they are wrong.</summary>
internal static class FailureChecks
{
    private static readonly StkPushRequest Push = new() { PhoneNumber = "0712345678", Amount = 1, AccountReference = "A" };
    private static readonly PayoutRequest Payout = new() { PhoneNumber = "0712345678", Amount = 10, OriginatorConversationId = "payout-7" };

    public static (string, Func<Task>)[] All =>
    [
        ("50 calls at once ask for one token", OneToken),
        ("Different apps have their own tokens", SeparateTokens),
        ("A refused token is replaced once", RefusedToken),
        ("A second server picks up the shared token, also when the cache fails", SharedToken),
        ("A payout that breaks halfway is sent once and reported as unknown", BrokenPayout),
        ("An unclear answer to a payout is unknown", UnclearAnswer),
        ("A timeout is unknown, cancelling is just cancelling", TimeoutOrCancel),
        ("No connection means nothing was sent", NoConnection),
        ("Read-only calls are retried", Retries),
        ("A refusal carries Safaricom's details", Refusal),
        ("STK status", StkStatuses),
        ("Waiting for an STK result survives network trouble and gives up in time", StkWait),
        ("A missing setting is named", MissingSettings),
        ("Settings come from configuration", FromConfiguration),
    ];

    private static async Task OneToken()
    {
        var daraja = new FakeDaraja { TokenDelay = TimeSpan.FromMilliseconds(50) };
        var client = daraja.Client();
        await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => client.Stk.PushAsync(Push)));
        Expect.Same((50, 1), (daraja.Requests.Count, daraja.TokenRequests));
    }

    private static async Task SeparateTokens()
    {
        var daraja = new FakeDaraja();
        var factory = daraja.Services().GetRequiredService<IMpesaClientFactory>();
        static MpesaOptions Shop(string key, string secret = "s") => new() { ConsumerKey = key, ConsumerSecret = secret, ShortCode = "1", Passkey = "p" };

        await factory.Create("shop-1", Shop("a")).Stk.PushAsync(Push);
        await factory.Create("shop-2", Shop("b")).Stk.PushAsync(Push);
        await factory.Create("shop-1", Shop("a")).Stk.PushAsync(Push);
        Expect.SameList(["token-1", "token-2", "token-1"], daraja.Requests.Select(r => r.Token!));

        // A wrong secret must not ride on the token of the right one.
        await factory.Create("shop-3", Shop("a", "wrong")).Stk.PushAsync(Push);
        Expect.Same("token-3", daraja.Last.Token);
        Expect.True(daraja.Last["CallBackURL"]!.Contains("/shop-3/"));
    }

    private static async Task RefusedToken()
    {
        var daraja = new FakeDaraja().Answers("""{"requestId":"1","errorCode":"404.001.03","errorMessage":"Invalid Access Token"}""", HttpStatusCode.NotFound);
        await daraja.Client().B2C.SendAsync(Payout);
        Expect.SameList(["token-1", "token-2"], daraja.Requests.Select(r => r.Token!));
    }

    private static async Task SharedToken()
    {
        var cache = new FakeCache();
        var daraja = new FakeDaraja();
        IMpesaClient Server() => daraja.Services(build: b =>
        {
            b.Services.AddSingleton<IDistributedCache>(cache);
            b.UseDistributedTokenStore();
        }).GetRequiredService<IMpesaClient>();

        await Server().Stk.PushAsync(Push);
        await Server().Stk.PushAsync(Push);
        Expect.Same(1, daraja.TokenRequests);

        cache.IsDown = true;
        var third = Server();
        await third.Stk.PushAsync(Push);
        await third.Stk.PushAsync(Push);
        Expect.Same(2, daraja.TokenRequests);
    }

    private static async Task BrokenPayout()
    {
        var daraja = new FakeDaraja().Fails(new HttpRequestException(HttpRequestError.ResponseEnded, "ended"));
        var error = await Expect.Throws<MpesaOutcomeUnknownException>(() => daraja.Client().B2C.SendAsync(Payout));
        Expect.Same(("payout-7", false, 1), (error.OriginatorConversationId!, error.CanRetry, daraja.Requests.Count));
    }

    private static async Task UnclearAnswer()
    {
        foreach (var (status, body) in new[]
        {
            (HttpStatusCode.BadGateway, "<html>Bad gateway</html>"),
            (HttpStatusCode.OK, "<html>Blocked</html>"),
            (HttpStatusCode.InternalServerError, """{"errorCode":"500.003.1001","errorMessage":"Internal Server Error"}"""),
        })
        {
            var daraja = new FakeDaraja().Answers(body, status);
            await Expect.Throws<MpesaOutcomeUnknownException>(() => daraja.Client().B2C.SendAsync(Payout));
            Expect.Same(1, daraja.Requests.Count);
        }
    }

    private static async Task TimeoutOrCancel()
    {
        await Expect.Throws<MpesaOutcomeUnknownException>(() => new FakeDaraja().Fails(new TaskCanceledException()).Client().B2C.SendAsync(Payout));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Expect.Throws<OperationCanceledException>(() => new FakeDaraja().Client().B2C.SendAsync(Payout, cancelled.Token));
    }

    private static async Task NoConnection()
    {
        var daraja = new FakeDaraja().Fails(new HttpRequestException(HttpRequestError.ConnectionError, "refused"));
        var error = await Expect.Throws<MpesaConnectionException>(() => daraja.Client().B2C.SendAsync(Payout));
        Expect.Same((true, 1), (error.CanRetry, daraja.Requests.Count));
    }

    private static async Task Retries()
    {
        var daraja = new FakeDaraja()
            .Answers("", HttpStatusCode.BadGateway)
            .Answers("""{"errorCode":"500.003.02","errorMessage":"Spike arrest"}""", HttpStatusCode.InternalServerError);
        await daraja.Client().Account.RequestBalanceAsync();
        Expect.Same(3, daraja.Requests.Count);
    }

    private static async Task Refusal()
    {
        var daraja = new FakeDaraja()
            .Answers("""{"requestId":"1c5b","errorCode":"500.002.1001","errorMessage":"Duplicate OriginatorConversationID."}""", HttpStatusCode.InternalServerError)
            .Answers("""{"ResponseCode":"1","ResponseDescription":"Rejected"}""");
        var client = daraja.Client();
        var error = await Expect.Throws<MpesaApiException>(() => client.B2C.SendAsync(Payout));
        Expect.Same(("500.002.1001", "1c5b", false), (error.ErrorCode!, error.RequestId!, error.CanRetry));
        Expect.True(error.Message.Contains("Duplicate OriginatorConversationID"));
        // A refusal can also hide inside an HTTP 200.
        Expect.Same("1", (await Expect.Throws<MpesaApiException>(() => client.B2C.SendAsync(Payout))).ErrorCode);
    }

    private static async Task StkStatuses()
    {
        foreach (var (json, status, expected) in new[]
        {
            ("""{"errorCode":"500.001.1001","errorMessage":"The transaction is being processed"}""", HttpStatusCode.InternalServerError, StkOutcome.Pending),
            ("""{"ResponseCode":"0","ResultCode":"4999","ResultDesc":"The transaction is still under processing"}""", HttpStatusCode.OK, StkOutcome.Pending),
            ("""{"ResponseCode":"0","ResultCode":"0","ResultDesc":"ok"}""", HttpStatusCode.OK, StkOutcome.Paid),
            ("""{"ResponseCode":"0","ResultCode":"1032","ResultDesc":"Request cancelled by user"}""", HttpStatusCode.OK, StkOutcome.Cancelled),
            ("""{"ResponseCode":"0","ResultCode":1,"ResultDesc":"low balance"}""", HttpStatusCode.OK, StkOutcome.InsufficientBalance),
            ("""{"ResponseCode":"0","ResultCode":"9999","ResultDesc":"?"}""", HttpStatusCode.OK, StkOutcome.Failed),
        })
        {
            Expect.Same(expected, (await new FakeDaraja().Answers(json, status).Client().Stk.QueryAsync("ws_CO_1")).Outcome);
        }
    }

    private static async Task StkWait()
    {
        const string pending = """{"errorCode":"500.001.1001","errorMessage":"The transaction is being processed"}""";
        var daraja = new FakeDaraja().Answers(pending, HttpStatusCode.InternalServerError);
        for (var i = 0; i < 3; i++)
            daraja.Answers("", HttpStatusCode.BadGateway);
        daraja.Answers("""{"ResponseCode":"0","ResultCode":"0"}""");
        Expect.Same(StkOutcome.Paid, (await WaitAsync(daraja)).Outcome);
        Expect.Same(5, daraja.Requests.Count);

        var silent = new FakeDaraja();
        for (var i = 0; i < 50; i++)
            silent.Answers(pending, HttpStatusCode.InternalServerError);
        Expect.Same(StkOutcome.Pending, (await WaitAsync(silent)).Outcome);
        Expect.Same(18, silent.Requests.Count); // every 5 seconds for 90 seconds

        static Task<StkStatus> WaitAsync(FakeDaraja daraja) => daraja
            .Services(build: b => b.Services.AddSingleton<TimeProvider>(new FastTime()))
            .GetRequiredService<IMpesaClient>().Stk.WaitForResultAsync("ws_CO_1");
    }

    /// <summary>A clock that jumps ahead instead of waiting.</summary>
    private sealed class FastTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != Timeout.InfiniteTimeSpan)
                _now += dueTime;
            return base.CreateTimer(callback, state, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }
    }

    private static async Task MissingSettings()
    {
        Expect.True((await Expect.Throws<MpesaConfigurationException>(() => new FakeDaraja().Client(o => o.Passkey = null).Stk.PushAsync(Push))).Message.Contains("Passkey"));
        Expect.True((await Expect.Throws<MpesaConfigurationException>(() => { new FakeDaraja().Client(o => o.ConsumerKey = null); })).Message.Contains("ConsumerKey"));
        await Expect.Throws<MpesaConfigurationException>(() => { new FakeDaraja().Services().GetRequiredService<IMpesaClientFactory>().Get("typo"); });
    }

    private static async Task FromConfiguration()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Mpesa:Environment"] = "production",
            ["Mpesa:ConsumerKey"] = "key",
            ["Mpesa:ConsumerSecret"] = "secret",
            ["Mpesa:ShortCode"] = "600984",
            ["Mpesa:Passkey"] = "p",
            ["Mpesa:Callbacks:BaseUrl"] = "https://shop.example.com",
            ["Mpesa:Callbacks:Secret"] = "a-long-enough-secret",
            ["Mpesa:Callbacks:PathPrefix"] = "hooks/",
        }).Build();
        var daraja = new FakeDaraja();
        var services = new ServiceCollection();
        services.AddMpesa(configuration.GetSection("Mpesa")).ConfigureHttpClient(http => http.ConfigurePrimaryHttpMessageHandler(() => daraja));

        await services.BuildServiceProvider().GetRequiredService<IMpesaClient>().Stk.PushAsync(Push);

        Expect.Same("api.safaricom.co.ke", daraja.Last.Url.Host);
        Expect.True(daraja.Last["CallBackURL"]!.StartsWith("https://shop.example.com/hooks/default/"));
    }

    private sealed class FakeCache : IDistributedCache
    {
        private readonly Dictionary<string, byte[]> _items = [];
        public bool IsDown { get; set; }

        private Dictionary<string, byte[]> Items => IsDown ? throw new IOException("cache is down") : _items;
        public byte[]? Get(string key) => Items.GetValueOrDefault(key);
        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => Task.FromResult(Get(key));
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => Items[key] = value;
        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
        {
            Set(key, value, options);
            return Task.CompletedTask;
        }

        public void Refresh(string key) { }
        public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask;
        public void Remove(string key) => Items.Remove(key);
        public Task RemoveAsync(string key, CancellationToken token = default) => Task.CompletedTask;
    }
}
