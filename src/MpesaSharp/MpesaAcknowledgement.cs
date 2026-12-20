using System.Net;
using System.Text.Json;
using MpesaSharp.Internal;

namespace MpesaSharp;

/// <summary>
/// Safaricom accepted the request for processing. This is not the result: that arrives on your callback URL.
/// A refused request throws, so if you hold one of these the request went in.
/// </summary>
public sealed record MpesaAcknowledgement
{
    /// <summary>Safaricom's id for the request. Store it: the callback repeats it.</summary>
    public required string ConversationId { get; init; }

    /// <summary>The id of the request on the sender's side. For payouts this is the id you sent.</summary>
    public required string OriginatorConversationId { get; init; }

    /// <summary>Safaricom's message.</summary>
    public required string Description { get; init; }

    internal static MpesaAcknowledgement Read(JsonElement json)
    {
        EnsureAccepted(json);
        return new MpesaAcknowledgement
        {
            ConversationId = json.Text("ConversationID") ?? "",
            // The second spelling is Safaricom's, on the C2B API.
            OriginatorConversationId = json.Text("OriginatorConversationID", "OriginatorCoversationID") ?? "",
            Description = json.Text("ResponseDescription") ?? "",
        };
    }

    /// <summary>Some refusals come back as HTTP 200 with a ResponseCode other than zero.</summary>
    internal static void EnsureAccepted(JsonElement json)
    {
        if (json.Text("ResponseCode") is { } code && code.Trim('0').Length > 0)
        {
            throw new MpesaApiException(
                $"Safaricom did not accept the request: {json.Text("ResponseDescription") ?? "no reason given"} ({code})",
                code, json.Text("requestId"), HttpStatusCode.OK, json.GetRawText());
        }
    }
}
