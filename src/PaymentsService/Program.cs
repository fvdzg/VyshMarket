using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PaymentsService;
using PaymentsService.Data;
using VyshMarket.Common;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<PaymentsDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddScoped<PaymentProcessor>();
builder.Services.AddSingleton(_ => new RabbitMqPublisher(builder.Configuration["RabbitMq:Host"]!));
builder.Services.AddHostedService<OutboxPublisher<PaymentsDbContext>>();
builder.Services.AddHostedService<PaymentRequestConsumer>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().Database.EnsureCreated();
}

var api = app.MapGroup("/api/payments");

api.MapPost("/accounts", async (
    [FromHeader(Name = "X-User-Id")] string? userId,
    PaymentsDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(userId))
    {
        return Results.BadRequest(new { error = "Header X-User-Id is required" });
    }

    if (await db.Accounts.AnyAsync(a => a.UserId == userId))
    {
        return Results.Conflict(new { error = "Account already exists" });
    }

    var account = new Account { UserId = userId };
    db.Accounts.Add(account);

    try
    {
        await db.SaveChangesAsync();
    }
    catch (DbUpdateException)
    {
        return Results.Conflict(new { error = "Account already exists" });
    }

    return Results.Created("/api/payments/accounts/balance", new AccountResponse(account.UserId, account.Balance));
});

api.MapPost("/accounts/deposit", async (
    [FromHeader(Name = "X-User-Id")] string? userId,
    DepositRequest request,
    PaymentsDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(userId))
    {
        return Results.BadRequest(new { error = "Header X-User-Id is required" });
    }

    if (request.Amount <= 0)
    {
        return Results.BadRequest(new { error = "Amount must be positive" });
    }

    for (var attempt = 1; attempt <= 5; attempt++)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.UserId == userId);

        if (account is null)
        {
            return Results.NotFound(new { error = "Account not found" });
        }

        account.Balance += request.Amount;
        account.Version++;

        try
        {
            await db.SaveChangesAsync();
            return Results.Ok(new AccountResponse(account.UserId, account.Balance));
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
        }
    }

    return Results.Conflict(new { error = "Concurrent update, try again" });
});

api.MapGet("/accounts/balance", async (
    [FromHeader(Name = "X-User-Id")] string? userId,
    PaymentsDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(userId))
    {
        return Results.BadRequest(new { error = "Header X-User-Id is required" });
    }

    var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId);

    return account is null
        ? Results.NotFound(new { error = "Account not found" })
        : Results.Ok(new AccountResponse(account.UserId, account.Balance));
});

app.Run();

public record DepositRequest(decimal Amount);

public record AccountResponse(string UserId, decimal Balance);