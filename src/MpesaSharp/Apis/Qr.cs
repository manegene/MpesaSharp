using System.Globalization;
using System.Text.Json.Nodes;
using MpesaSharp.Internal;

namespace MpesaSharp;

/// <summary>Dynamic QR codes that customers scan with the M-Pesa app.</summary>
public interface IQrApi
{
    /// <summary>Makes a QR code with the receiver and amount filled in.</summary>
    Task<QrCode> GenerateAsync(QrCodeRequest request, CancellationToken cancellationToken = default);
}

/// <summary>What scanning the code does.</summary>
public enum QrTransactionType
{
    /// <summary>Pay a till (BG).</summary>
    BuyGoods,
    /// <summary>Pay a pay bill number (PB).</summary>
    PayBill,
    /// <summary>Withdraw cash at an agent (WA).</summary>
    WithdrawAtAgent,
    /// <summary>Send money to a phone (SM).</summary>
    SendMoney,
    /// <summary>Send to a business whose number is in phone number form (SB).</summary>
    SendToBusiness,
}

/// <summary>A QR code to make.</summary>
public sealed record QrCodeRequest
{
    /// <summary>The name the customer sees.</summary>
    public required string MerchantName { get; init; }

    /// <summary>Your reference, such as an invoice number.</summary>
    public required string Reference { get; init; }

    /// <summary>How much to pay, in shillings.</summary>
    public required decimal Amount { get; init; }

    /// <summary>What scanning the code does.</summary>
    public required QrTransactionType Type { get; init; }

    /// <summary>The till, pay bill, agent or phone number that gets the money.</summary>
    public required string Receiver { get; init; }

    /// <summary>Width and height of the picture in pixels.</summary>
    public int Size { get; init; } = 300;
}

/// <summary>A QR code.</summary>
public sealed record QrCode
{
    /// <summary>The picture as base64. In HTML, use <see cref="ToDataUri"/>.</summary>
    public required string Base64Png { get; init; }

    /// <summary>The picture as PNG bytes, ready to save or print.</summary>
    public byte[] ToPng() => Convert.FromBase64String(Base64Png);

    /// <summary>The picture as a value for the <c>src</c> of an HTML <c>img</c>.</summary>
    public string ToDataUri() => $"data:image/png;base64,{Base64Png}";
}

internal sealed class QrApi(Session session) : IQrApi
{
    public async Task<QrCode> GenerateAsync(QrCodeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var json = await session.SendAsync("mpesa/qrcode/v1/generate", new JsonObject
        {
            ["MerchantName"] = Format.Required(request.MerchantName, nameof(request.MerchantName)),
            ["RefNo"] = Format.Required(request.Reference, nameof(request.Reference)),
            ["Amount"] = decimal.Parse(Format.Amount(request.Amount), CultureInfo.InvariantCulture),
            ["TrxCode"] = request.Type switch
            {
                QrTransactionType.BuyGoods => "BG",
                QrTransactionType.PayBill => "PB",
                QrTransactionType.WithdrawAtAgent => "WA",
                QrTransactionType.SendMoney => "SM",
                QrTransactionType.SendToBusiness => "SB",
                _ => throw new MpesaValidationException($"Unknown QR type {request.Type}."),
            },
            ["CPI"] = Format.Required(request.Receiver, nameof(request.Receiver)),
            ["Size"] = request.Size.ToString(CultureInfo.InvariantCulture),
        }, CallKind.ReadOnly, cancellationToken).ConfigureAwait(false);

        // ResponseCode is an id on this API and not a success flag, so the picture itself is the proof.
        return new QrCode
        {
            Base64Png = json.Text("QRCode")
                ?? throw Replies.Refused("Dynamic QR", json.Text("ResponseCode"), json.Text("ResponseDescription"), json),
        };
    }
}
