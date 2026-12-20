using System.Collections.Concurrent;
using MpesaSharp;
using MpesaSharp.AspNetCore;
using MpesaSharp.Callbacks;

// A tiny shop: POST /checkout prompts the customer's phone, GET /orders/{id} shows whether they paid.
// See the README next to this file for how to run it.

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<OrderStore>();
builder.Services
    .AddMpesa(builder.Configuration.GetSection("Mpesa"))
    .AddCallbackHandler<ShopCallbacks>();

var app = builder.Build();
app.MapMpesaCallbacks();

app.MapPost("/checkout", async (CheckoutRequest request, IMpesaClient mpesa, OrderStore orders, CancellationToken ct) =>
{
    var order = orders.Add(request.Amount);
    try
    {
        var push = await mpesa.Stk.PushAsync(new()
        {
            PhoneNumber = request.Phone,
            Amount = request.Amount,
            AccountReference = order.Id,
        }, ct);

        order.CheckoutRequestId = push.CheckoutRequestId;
        return Results.Accepted($"/orders/{order.Id}", new { order.Id, push.CustomerMessage });
    }
    catch (MpesaValidationException e)
    {
        order.Status = "Not sent";
        return Results.Problem(e.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (MpesaOutcomeUnknownException)
    {
        // The prompt may be on the customer's phone already, so do not send another one.
        return Results.Accepted($"/orders/{order.Id}", new { order.Id, CustomerMessage = "Check your phone for an M-Pesa prompt." });
    }
    catch (MpesaException e)
    {
        order.Status = "Not sent";
        return Results.Problem(e.Message, statusCode: StatusCodes.Status502BadGateway);
    }
});

app.MapGet("/orders/{id}", async (string id, IMpesaClient mpesa, OrderStore orders, CancellationToken ct) =>
{
    if (orders.Find(id) is not { } order)
        return Results.NotFound();

    // Callbacks can get lost, so ask Safaricom when one is overdue.
    if (order is { Status: "Waiting", CheckoutRequestId: { } checkout } && DateTimeOffset.UtcNow - order.CreatedAt > TimeSpan.FromSeconds(60))
    {
        var status = await mpesa.Stk.QueryAsync(checkout, ct);
        if (status.Outcome is not StkOutcome.Pending)
            order.Status = status.Outcome.ToString();
    }

    return Results.Ok(order);
});

app.Run();

internal sealed record CheckoutRequest(string Phone, decimal Amount);

internal sealed class ShopCallbacks(OrderStore orders, ILogger<ShopCallbacks> logger) : MpesaCallbackHandler
{
    public override async Task OnStkAsync(StkCallback callback, MpesaCallbackContext context, CancellationToken cancellationToken)
    {
        // The callback can overtake the response to the push, so give /checkout a moment to store the id.
        var order = orders.FindByCheckout(callback.CheckoutRequestId);
        for (var i = 0; order is null && i < 10; i++)
        {
            await Task.Delay(200, cancellationToken);
            order = orders.FindByCheckout(callback.CheckoutRequestId);
        }

        if (order is null)
        {
            logger.LogWarning("No order for {CheckoutRequestId}", callback.CheckoutRequestId);
            return;
        }

        order.Status = callback.Outcome.ToString();
        order.Receipt = callback.Receipt;
        logger.LogInformation("Order {Order}: {Status} {Receipt}", order.Id, order.Status, order.Receipt);
    }
}

/// <summary>Keeps orders in memory. A real shop uses a database, with a unique index on the receipt.</summary>
internal sealed class OrderStore
{
    private readonly ConcurrentDictionary<string, Order> _orders = new();

    public Order Add(decimal amount)
    {
        var order = new Order(Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), amount, DateTimeOffset.UtcNow);
        _orders[order.Id] = order;
        return order;
    }

    public Order? Find(string id) => _orders.GetValueOrDefault(id);
    public Order? FindByCheckout(string id) => _orders.Values.FirstOrDefault(o => o.CheckoutRequestId == id);
}

internal sealed record Order(string Id, decimal Amount, DateTimeOffset CreatedAt)
{
    public string Status { get; set; } = "Waiting";
    public string? Receipt { get; set; }
    public string? CheckoutRequestId { get; set; }
}
