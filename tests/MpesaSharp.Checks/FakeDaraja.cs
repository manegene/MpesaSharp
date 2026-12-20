using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace MpesaSharp.Checks;

/// <summary>Stands in for Safaricom. Hands out tokens, records requests and gives the answers it was told to give.</summary>
internal sealed class FakeDaraja : HttpMessageHandler
{
    private const string Accepted =
        """{"ConversationID":"AG_1","OriginatorConversationID":"orig-1","ResponseCode":"0","ResponseDescription":"Accept the service request successfully."}""";

    private readonly ConcurrentQueue<Func<HttpResponseMessage>> _answers = new();
    private int _tokens;

    public ConcurrentQueue<Sent> Requests { get; } = new();
    public int TokenRequests => _tokens;
    public TimeSpan TokenDelay { get; init; }
    public Sent Last => Requests.Last();

    public FakeDaraja Answers(string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        _answers.Enqueue(() => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        return this;
    }

    public FakeDaraja Fails(Exception exception)
    {
        _answers.Enqueue(() => throw exception);
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri!.AbsolutePath == "/oauth/v1/generate")
        {
            await Task.Delay(TokenDelay, cancellationToken);
            var number = Interlocked.Increment(ref _tokens);
            return new HttpResponseMessage { Content = new StringContent($$"""{"access_token":"token-{{number}}","expires_in":"3599"}""") };
        }

        var body = await request.Content!.ReadAsStringAsync(cancellationToken);
        Requests.Enqueue(new Sent(
            request.RequestUri, body, request.Headers.Authorization?.Parameter,
            request.Headers.TryGetValues("appKey", out var keys) ? keys.Single() : null));

        return _answers.TryDequeue(out var answer)
            ? answer()
            : new HttpResponseMessage { Content = new StringContent(Accepted) };
    }

    public ServiceProvider Services(Action<MpesaOptions>? configure = null, Action<IMpesaBuilder>? build = null)
    {
        var services = new ServiceCollection();
        var builder = services
            .AddMpesa(
                o =>
                {
                    o.ConsumerKey = "key";
                    o.ConsumerSecret = "secret";
                    o.ShortCode = "600984";
                    o.Passkey = "passkey";
                    o.InitiatorName = "testapi";
                    o.SecurityCredential = "credential+/==";
                    configure?.Invoke(o);
                },
                c =>
                {
                    c.BaseUrl = "https://shop.example.com/";
                    c.Secret = "a-long-enough-secret";
                })
            .ConfigureHttpClient(http => http.ConfigurePrimaryHttpMessageHandler(() => this));
        build?.Invoke(builder);
        return services.BuildServiceProvider();
    }

    public IMpesaClient Client(Action<MpesaOptions>? configure = null) => Services(configure).GetRequiredService<IMpesaClient>();

    internal sealed record Sent(Uri Url, string Body, string? Token, string? AppKey)
    {
        public JsonElement Json => JsonDocument.Parse(Body).RootElement;
        public string? this[string field] => Json.TryGetProperty(field, out var value) ? value.ToString() : null;
        public string[] Fields => [.. Json.EnumerateObject().Select(p => p.Name)];
    }
}
