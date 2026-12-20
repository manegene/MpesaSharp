using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MpesaSharp.Auth;
using Microsoft.Extensions.Logging;

namespace MpesaSharp.Internal;

/// <summary>What happens if a request is sent twice.</summary>
internal enum CallKind
{
    /// <summary>Nothing. The library may retry it.</summary>
    ReadOnly,

    /// <summary>A customer could be charged or paid twice. Never retried automatically.</summary>
    ChangesSomething,
}

/// <summary>Sends requests, attaches tokens and turns every failure into the right <see cref="MpesaException"/>.</summary>
internal sealed partial class Transport(
    IHttpClientFactory httpClients,
    TokenProvider tokens,
    TimeProvider time,
    ILogger<Transport> logger)
{
    public const string HttpClientName = "MpesaSharp";

    private const int ReadOnlyAttempts = 3;

    public async Task<JsonElement> PostAsync(
        MpesaOptions options,
        string path,
        JsonNode body,
        CallKind kind,
        (string Name, string Value)? header,
        CancellationToken cancellationToken)
    {
        var json = body.ToJsonString(Json.WriteOptions);

        return await WithRetriesAsync(kind, cancellationToken, async () =>
        {
            var token = await GetTokenAsync(options, rejected: null, cancellationToken).ConfigureAwait(false);
            var reply = await SendAsync(options, BuildRequest(token), path, kind, cancellationToken).ConfigureAwait(false);

            if (IsTokenRejection(reply))
            {
                // Safaricom refuses a bad token before it looks at the request, so sending again is safe.
                LogTokenRejected(path);
                token = await GetTokenAsync(options, rejected: token, cancellationToken).ConfigureAwait(false);
                reply = await SendAsync(options, BuildRequest(token), path, kind, cancellationToken).ConfigureAwait(false);
            }

            return Interpret(reply, path, kind);
        }).ConfigureAwait(false);

        HttpRequestMessage BuildRequest(string token)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, new Uri(options.ResolveBaseAddress(), path))
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (header is var (name, value))
                request.Headers.TryAddWithoutValidation(name, value);
            return request;
        }
    }

    private Task<string> GetTokenAsync(MpesaOptions options, string? rejected, CancellationToken cancellationToken) =>
        tokens.GetAsync(options, rejected, ct => WithRetriesAsync(CallKind.ReadOnly, ct, async () =>
        {
            const string path = "oauth/v1/generate?grant_type=client_credentials";
            var request = new HttpRequestMessage(HttpMethod.Get, new Uri(options.ResolveBaseAddress(), path));
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{options.ConsumerKey}:{options.ConsumerSecret}")));

            var reply = await SendAsync(options, request, path, CallKind.ReadOnly, ct).ConfigureAwait(false);

            // Safaricom answers a wrong key or secret with an empty 400, which would otherwise be very puzzling.
            if (reply.Status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
            {
                throw new MpesaApiException(
                    $"Safaricom refused the consumer key and secret. Check that both belong to the same app and that it is a {options.Environment} app.",
                    reply.Json?.Text("errorCode"), reply.Json?.Text("requestId"), reply.Status, reply.Body);
            }

            var json = Interpret(reply, "oauth/v1/generate", CallKind.ReadOnly);
            var value = json.Text("access_token")
                ?? throw new MpesaApiException("Safaricom's token response had no access_token in it.", null, null, reply.Status, null);
            return (value, TimeSpan.FromSeconds((double)(json.Number("expires_in") ?? 3599)));
        }), cancellationToken);

    private async Task<Reply> SendAsync(
        MpesaOptions options, HttpRequestMessage request, string path, CallKind kind, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Timeout);

        var started = time.GetTimestamp();
        try
        {
            using (request)
            using (var client = httpClients.CreateClient(HttpClientName))
            using (var response = await client.SendAsync(request, timeout.Token).ConfigureAwait(false))
            {
                var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                LogAnswered(path, (int)response.StatusCode, (long)time.GetElapsedTime(started).TotalMilliseconds);
                return new Reply(response.StatusCode, body, TryParse(body));
            }
        }
        catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw Lost($"Safaricom did not answer {path} within {options.Timeout.TotalSeconds:0} seconds.", kind, e);
        }
        catch (HttpRequestException e) when (e.HttpRequestError is
            HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or
            HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError)
        {
            // The connection was never made, so nothing can have been processed.
            throw new MpesaConnectionException($"Could not connect to Safaricom for {path}: {e.Message}", e);
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            throw Lost($"The connection to Safaricom broke during {path}: {e.Message}", kind, e);
        }
    }

    /// <summary>Returns the JSON of an accepted request and throws for everything else.</summary>
    private static JsonElement Interpret(Reply reply, string path, CallKind kind)
    {
        var error = reply.Json?.Text("errorCode");
        var succeeded = (int)reply.Status is >= 200 and < 300;

        if (succeeded && error is null)
            return reply.Json ?? throw Lost($"Safaricom answered {path} with something that is not JSON.", kind);

        // A server error without one of Safaricom's own codes, or with the generic one, says nothing about what was done.
        if ((int)reply.Status >= 500 && error is null or "500.003.1001")
            throw Lost($"Safaricom failed on {path} with HTTP {(int)reply.Status}{(error is null ? "" : $" ({error})")}.", kind);

        var detail = reply.Json?.Text("errorMessage", "errorDescription", "ResponseDescription", "responseDesc", "resmsg")
            ?? $"HTTP {(int)reply.Status}";
        throw new MpesaApiException(
            $"Safaricom refused {path}: {detail}{(error is null ? "" : $" ({error})")}",
            error, reply.Json?.Text("requestId", "responseId"), reply.Status, reply.Body);
    }

    private static bool IsTokenRejection(Reply reply) =>
        reply.Status is HttpStatusCode.Unauthorized
        || reply.Json?.Text("errorCode") is "404.001.03" or "400.003.01" or "401.002.01" or "401.001";

    private static MpesaException Lost(string message, CallKind kind, Exception? inner = null) => kind is CallKind.ReadOnly
        ? new MpesaConnectionException(message, inner)
        : new MpesaOutcomeUnknownException(
            $"{message} The request may still have been processed. Wait for the callback or query its status before you send it again.",
            originatorConversationId: null, inner);

    private async Task<T> WithRetriesAsync<T>(CallKind kind, CancellationToken cancellationToken, Func<Task<T>> call)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await call().ConfigureAwait(false);
            }
            catch (MpesaException e) when (kind is CallKind.ReadOnly && e.CanRetry && attempt < ReadOnlyAttempts)
            {
                var delay = TimeSpan.FromMilliseconds(400 * Math.Pow(3, attempt - 1) * (0.75 + Random.Shared.NextDouble() / 2));
                LogRetrying(e.Message, attempt);
                await Task.Delay(delay, time, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static JsonElement? TryParse(string body)
    {
        try
        {
            return string.IsNullOrWhiteSpace(body) ? null : Json.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record Reply(HttpStatusCode Status, string Body, JsonElement? Json);

    [LoggerMessage(LogLevel.Debug, "M-Pesa {Path} answered {Status} in {Elapsed} ms")]
    private partial void LogAnswered(string path, int status, long elapsed);

    [LoggerMessage(LogLevel.Information, "M-Pesa refused the access token for {Path}. Getting a new one")]
    private partial void LogTokenRejected(string path);

    [LoggerMessage(LogLevel.Warning, "M-Pesa call failed on attempt {Attempt} and will be tried again: {Reason}")]
    private partial void LogRetrying(string reason, int attempt);
}
