using System.Net;
using System.Text.Json;

namespace MpesaSharp.Internal;

internal static class Replies
{
    /// <summary>For the APIs that report a refusal with HTTP 200 and a code of their own.</summary>
    public static MpesaApiException Refused(string api, string? code, string? reason, JsonElement json) =>
        new($"{api} refused the request: {reason ?? "no reason given"} ({code})", code,
            json.Text("requestId", "responseRefID", "ResponseRefID"), HttpStatusCode.OK, json.GetRawText());
}
