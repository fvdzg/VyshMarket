using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OrdersService;
using OrdersService.Data;
using VyshMarket.Common;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<OrdersDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddSingleton(_ => new RabbitMqPublisher(builder.Configuration["RabbitMq:Host"]!));
builder.Services.AddHostedService<OutboxPublisher<OrdersDbContext>>();
builder.Services.AddHostedService<PaymentResultConsumer>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Database.EnsureCreated();
}

var api = app.MapGroup("/api/orders");

api.MapPost("/", async (
    [FromHeader(Name = "X-User-Id")] string? userId,
    CreateOrderRequest request,
    OrdersDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(userId))
    {
        return Results.BadRequest(new { error = "Header X-User-Id is required" });
    }

    if (request.Amount <= 0)
    {
        return Results.BadRequest(new { error = "Amount must be positive" });
    }

    var order = new Order
    {
        UserId = userId,
        Amount = request.Amount,
        Description = request.Description ?? string.Empty
    };

    db.Orders.Add(order);

    var paymentRequest = new PaymentRequested(order.Id, order.UserId, order.Amount);

    db.OutboxMessages.Add(new OutboxMessage
    {
        Queue = Queues.PaymentRequests,
        Payload = JsonSerializer.Serialize(paymentRequest)
    });

    await db.SaveChangesAsync();

    return Results.Created($"/api/orders/{order.Id}", OrderResponse.From(order));
});

api.MapGet("/", async (
    [FromHeader(Name = "X-User-Id")] string? userId,
    OrdersDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(userId))
    {
        return Results.BadRequest(new { error = "Header X-User-Id is required" });
    }

    var orders = await db.Orders
        .AsNoTracking()
        .Where(o => o.UserId == userId)
        .OrderByDescending(o => o.CreatedAt)
        .ToListAsync();

    return Results.Ok(orders.Select(OrderResponse.From));
});

api.MapGet("/{id:guid}", async (
    Guid id,
    [FromHeader(Name = "X-User-Id")] string? userId,
    OrdersDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(userId))
    {
        return Results.BadRequest(new { error = "Header X-User-Id is required" });
    }

    var order = await db.Orders
        .AsNoTracking()
        .FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId);

    return order is null
        ? Results.NotFound(new { error = "Order not found" })
        : Results.Ok(OrderResponse.From(order));
});

app.Run();

public record CreateOrderRequest(decimal Amount, string? Description);

public record OrderResponse(
    Guid Id,
    string UserId,
    decimal Amount,
    string Description,
    string Status,
    DateTime CreatedAt)
{
    public static OrderResponse From(Order order) => new(
        order.Id,
        order.UserId,
        order.Amount,
        order.Description,
        order.Status.ToString().ToUpperInvariant(),
        order.CreatedAt);
}