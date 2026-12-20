using System.Net;

namespace MpesaSharp;

/// <summary>Base class for everything this library throws.</summary>
public abstract class MpesaException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>
    /// True when the request was certainly not processed and sending it again may work.
    /// Never true when money might already have moved.
    /// </summary>
    public virtual bool CanRetry => false;
}

/// <summary>A setting is missing or wrong. The message names it.</summary>
public sealed class MpesaConfigurationException(string message, Exception? inner = null) : MpesaException(message, inner);

/// <summary>A request was refused before it was sent because a value is not valid.</summary>
public sealed class MpesaValidationException(string message) : MpesaException(message);

/// <summary>Safaricom answered and refused the request. No money moved.</summary>
public sealed class MpesaApiException(
    string message,
    string? errorCode,
    string? requestId,
    HttpStatusCode statusCode,
    string? responseBody) : MpesaException(message)
{
    /// <summary>Safaricom's error code, for example <c>500.001.1001</c>.</summary>
    public string? ErrorCode { get; } = errorCode;

    /// <summary>Safaricom's request id. Quote it when you email apisupport@safaricom.co.ke.</summary>
    public string? RequestId { get; } = requestId;

    /// <summary>The HTTP status of the response.</summary>
    public HttpStatusCode StatusCode { get; } = statusCode;

    /// <summary>The response exactly as received.</summary>
    public string? ResponseBody { get; } = responseBody;

    /// <inheritdoc />
    public override bool CanRetry =>
        StatusCode is HttpStatusCode.TooManyRequests || ErrorCode is "500.003.02" or "500.003.03";
}

/// <summary>Safaricom could not be reached, or a read-only call failed. Nothing was processed.</summary>
public sealed class MpesaConnectionException(string message, Exception? inner = null) : MpesaException(message, inner)
{
    /// <inheritdoc />
    public override bool CanRetry => true;
}

/// <summary>
/// The request was sent but no clear answer came back, so the payment may or may not have happened.
/// Do not send it again blindly. Wait for the callback or query the status first.
/// </summary>
public sealed class MpesaOutcomeUnknownException(string message, string? originatorConversationId, Exception? inner = null)
    : MpesaException(message, inner)
{
    /// <summary>
    /// For B2C and Pochi payouts, the id that was sent with the request. Use it with
    /// <see cref="IAccountApi.QueryTransactionByConversationAsync"/>, or resend the payout with the same id:
    /// Safaricom refuses duplicates.
    /// </summary>
    public string? OriginatorConversationId { get; } = originatorConversationId;
}
