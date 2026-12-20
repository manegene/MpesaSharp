using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using MpesaSharp;
using MpesaSharp.AspNetCore;
using MpesaSharp.Callbacks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Builder
{
    /// <summary>Receives M-Pesa callbacks.</summary>
    public static class MpesaEndpointRouteBuilderExtensions
    {
        private const long MaxBodySize = 256 * 1024;

        extension(IEndpointRouteBuilder endpoints)
        {
            /// <summary>
            /// Listens on every callback URL that the library gives to Safaricom. Callbacks go to the handler registered
            /// with <c>AddCallbackHandler</c>.
            /// </summary>
            public RouteGroupBuilder MapMpesaCallbacks()
            {
                var services = endpoints.ServiceProvider;
                if (services.GetService<MpesaCallbackUrls>() is not { } urls)
                    throw new InvalidOperationException("Call builder.Services.AddMpesa(...) before app.MapMpesaCallbacks().");

                // Fails at startup, not on the first payment, if the secret is missing or a network is mistyped.
                urls.TokenFor(IMpesaClientFactory.DefaultName);
                IPNetwork[] networks = [.. services.GetRequiredService<IOptions<MpesaCallbackOptions>>().Value.AllowedNetworks.Select(ParseNetwork)];

                var group = endpoints.MapGroup($"{urls.Prefix}/{{client}}/{{token}}");
                group.AllowAnonymous().DisableAntiforgery().ExcludeFromDescription();

                foreach (var kind in Enum.GetValues<MpesaCallbackKind>())
                {
                    group.MapPost(MpesaCallbackUrls.Segment(kind), (RequestDelegate)(http => ReceiveAsync(http, kind, timeout: false, urls, networks)));
                    group.MapPost(MpesaCallbackUrls.Segment(kind) + "/timeout", (RequestDelegate)(http => ReceiveAsync(http, kind, timeout: true, urls, networks)));
                }

                return group;
            }
        }

        private static async Task ReceiveAsync(HttpContext http, MpesaCallbackKind kind, bool timeout, MpesaCallbackUrls urls, IPNetwork[] networks)
        {
            var log = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("MpesaSharp.Callbacks");
            var client = (string)http.Request.RouteValues["client"]!;

            if (!urls.IsValid(client, (string?)http.Request.RouteValues["token"]))
            {
                CallbackLog.WrongToken(log, kind, http.Connection.RemoteIpAddress);
                http.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            if (networks.Length > 0 && !IsAllowed(http.Connection.RemoteIpAddress, networks))
            {
                CallbackLog.WrongAddress(log, kind, http.Connection.RemoteIpAddress);
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            if (http.Features.Get<AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                limit.MaxRequestBodySize = MaxBodySize;

            var handler = http.RequestServices.GetService<MpesaCallbackHandler>()
                ?? throw new InvalidOperationException("No callback handler is registered. Add one with AddMpesa(...).AddCallbackHandler<MyHandler>().");

            JsonObject answer;
            try
            {
                var context = new MpesaCallbackContext(client, kind, await ReadJsonAsync(http));
                answer = await DispatchAsync(handler, context, timeout, http.RequestAborted);
                if (context.WasIgnored)
                    CallbackLog.Ignored(log, kind, client, handler.GetType().Name);
            }
            catch (MpesaCallbackFormatException e)
            {
                CallbackLog.Unreadable(log, e, kind, client);
                http.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            http.Response.ContentType = "application/json";
            await http.Response.WriteAsync(answer.ToJsonString(), http.RequestAborted);
        }

        private static async Task<JsonElement> ReadJsonAsync(HttpContext http)
        {
            try
            {
                using var document = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: http.RequestAborted);
                return document.RootElement.Clone();
            }
            catch (JsonException e)
            {
                throw new MpesaCallbackFormatException(e);
            }
        }

        private static async Task<JsonObject> DispatchAsync(
            MpesaCallbackHandler handler, MpesaCallbackContext context, bool timeout, CancellationToken cancellationToken)
        {
            var json = context.Json;
            if (timeout)
            {
                await handler.OnTimeoutAsync(context, cancellationToken);
                return Accepted();
            }

            switch (context.Kind)
            {
                case MpesaCallbackKind.C2BValidation:
                    var decision = await handler.OnC2BValidationAsync(Read(MpesaCallbackParser.ParseC2B, json), context, cancellationToken);
                    var reply = new JsonObject { ["ResultCode"] = decision.ResultCode, ["ResultDesc"] = decision.Description };
                    if (decision.ThirdPartyTransactionId is { } id)
                        reply["ThirdPartyTransID"] = id;
                    return reply;

                case MpesaCallbackKind.BillManager:
                    await handler.OnBillPaymentAsync(Read(MpesaCallbackParser.ParseBillPayment, json), context, cancellationToken);
                    return new JsonObject { ["resmsg"] = "Success", ["rescode"] = "200" };
            }

            await (context.Kind switch
            {
                MpesaCallbackKind.Stk => handler.OnStkAsync(Read(MpesaCallbackParser.ParseStk, json), context, cancellationToken),
                MpesaCallbackKind.C2BConfirmation => handler.OnC2BConfirmationAsync(Read(MpesaCallbackParser.ParseC2B, json), context, cancellationToken),
                MpesaCallbackKind.Payout => handler.OnPayoutAsync(new(Read(MpesaCallbackParser.ParseResult, json)), context, cancellationToken),
                MpesaCallbackKind.B2B => handler.OnBusinessPaymentAsync(new(Read(MpesaCallbackParser.ParseResult, json)), context, cancellationToken),
                MpesaCallbackKind.Tax => handler.OnTaxPaymentAsync(new(Read(MpesaCallbackParser.ParseResult, json)), context, cancellationToken),
                MpesaCallbackKind.AccountBalance => handler.OnAccountBalanceAsync(new(Read(MpesaCallbackParser.ParseResult, json)), context, cancellationToken),
                MpesaCallbackKind.TransactionStatus => handler.OnTransactionStatusAsync(new(Read(MpesaCallbackParser.ParseResult, json)), context, cancellationToken),
                MpesaCallbackKind.Reversal => handler.OnReversalAsync(new(Read(MpesaCallbackParser.ParseResult, json)), context, cancellationToken),
                MpesaCallbackKind.B2BExpress => handler.OnTillPaymentAsync(Read(MpesaCallbackParser.ParseTillPayment, json), context, cancellationToken),
                MpesaCallbackKind.StandingOrder => handler.OnStandingOrderAsync(Read(MpesaCallbackParser.ParseStandingOrder, json), context, cancellationToken),
                MpesaCallbackKind.PullTransactions => handler.OnPullTransactionsAsync(context, cancellationToken),
                _ => throw new InvalidOperationException($"Nothing handles {context.Kind}."),
            });
            return Accepted();
        }

        private static JsonObject Accepted() => new() { ["ResultCode"] = 0, ["ResultDesc"] = "Accepted" };

        /// <summary>Reads a callback.</summary>
        private static T Read<T>(Func<JsonElement, T> parse, JsonElement json)
        {
            try
            {
                return parse(json);
            }
            catch (FormatException e)
            {
                throw new MpesaCallbackFormatException(e);
            }
        }

        private static bool IsAllowed(IPAddress? address, IPNetwork[] networks)
        {
            if (address is null)
                return false;
            var actual = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
            return networks.Any(n => n.Contains(actual));
        }

        private static IPNetwork ParseNetwork(string text) =>
            IPNetwork.TryParse(text, out var network) ? network
            : IPAddress.TryParse(text, out var address) ? new IPNetwork(address, address.GetAddressBytes().Length * 8)
            : throw new MpesaConfigurationException($"Mpesa:Callbacks:AllowedNetworks has '{text}', which is not an IP address or CIDR range.");

        /// <summary>Keeps a bad callback (HTTP 400) apart from the same kind of error in the app's own handler (HTTP 500).</summary>
        private sealed class MpesaCallbackFormatException(Exception inner) : Exception(inner.Message, inner);
    }

    internal static partial class CallbackLog
    {
        [LoggerMessage(LogLevel.Warning, "Refused an M-Pesa {Kind} callback with a wrong token from {Address}")]
        public static partial void WrongToken(ILogger logger, MpesaCallbackKind kind, IPAddress? address);

        [LoggerMessage(LogLevel.Warning, "Refused an M-Pesa {Kind} callback from {Address}, which is not in AllowedNetworks. Behind a proxy, set up forwarded headers")]
        public static partial void WrongAddress(ILogger logger, MpesaCallbackKind kind, IPAddress? address);

        [LoggerMessage(LogLevel.Warning, "An M-Pesa {Kind} callback for client {Client} was ignored because {Handler} does not override the method for it")]
        public static partial void Ignored(ILogger logger, MpesaCallbackKind kind, string client, string handler);

        [LoggerMessage(LogLevel.Error, "An M-Pesa {Kind} callback for client {Client} could not be read")]
        public static partial void Unreadable(ILogger logger, Exception exception, MpesaCallbackKind kind, string client);
    }
}

namespace Microsoft.Extensions.DependencyInjection
{
    /// <summary>Adds the code that handles callbacks.</summary>
    public static class MpesaBuilderExtensions
    {
        extension(IMpesaBuilder builder)
        {
            /// <summary>Registers your callback handler. A new one is made for each request.</summary>
            public IMpesaBuilder AddCallbackHandler<THandler>() where THandler : MpesaCallbackHandler
            {
                builder.Services.Replace(ServiceDescriptor.Scoped<MpesaCallbackHandler, THandler>());
                return builder;
            }
        }
    }
}
