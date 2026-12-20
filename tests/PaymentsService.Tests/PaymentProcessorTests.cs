using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PaymentsService.Data;
using VyshMarket.Common;
using Xunit;

namespace PaymentsService.Tests;

public class PaymentProcessorTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<PaymentsDbContext> _options;

    public PaymentProcessorTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        _options = new DbContextOptionsBuilder<PaymentsDbContext>()
            .UseSqlite(_connection)
            .Options;

        using var db = new PaymentsDbContext(_options);
        db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _connection.Dispose();
    }

    private PaymentsDbContext NewContext() => new(_options);

    private void CreateAccount(string userId, decimal balance)
    {
        using var db = NewContext();
        db.Accounts.Add(new Account { UserId = userId, Balance = balance });
        db.SaveChanges();
    }

    private async Task ProcessAsync(Guid messageId, PaymentRequested request)
    {
        await using var db = NewContext();
        await new PaymentProcessor(db).ProcessAsync(messageId, request);
    }

    [Fact]
    public async Task Charges_account_and_creates_success_event()
    {
        CreateAccount("user-1", 1000m);
        var request = new PaymentRequested(Guid.NewGuid(), "user-1", 300m);

        await ProcessAsync(Guid.NewGuid(), request);

        await using var check = NewContext();
        var account = await check.Accounts.SingleAsync();
        Assert.Equal(700m, account.Balance);

        var outbox = await check.OutboxMessages.SingleAsync();
        Assert.Equal(Queues.PaymentResults, outbox.Queue);

        var result = JsonSerializer.Deserialize<PaymentProcessed>(outbox.Payload)!;
        Assert.Equal(request.OrderId, result.OrderId);
        Assert.True(result.Success);
    }

    [Fact]
    public async Task Duplicate_message_charges_only_once()
    {
        CreateAccount("user-1", 1000m);
        var messageId = Guid.NewGuid();
        var request = new PaymentRequested(Guid.NewGuid(), "user-1", 300m);

        await ProcessAsync(messageId, request);
        await ProcessAsync(messageId, request);

        await using var check = NewContext();
        Assert.Equal(700m, (await check.Accounts.SingleAsync()).Balance);
        Assert.Single(await check.Payments.ToListAsync());
        Assert.Single(await check.OutboxMessages.ToListAsync());
        Assert.Single(await check.InboxMessages.ToListAsync());
    }

    [Fact]
    public async Task Same_order_with_different_message_ids_charges_only_once()
    {
        CreateAccount("user-1", 1000m);
        var request = new PaymentRequested(Guid.NewGuid(), "user-1", 300m);

        await ProcessAsync(Guid.NewGuid(), request);
        await ProcessAsync(Guid.NewGuid(), request);

        await using var check = NewContext();
        Assert.Equal(700m, (await check.Accounts.SingleAsync()).Balance);
        Assert.Single(await check.Payments.ToListAsync());
        Assert.Single(await check.OutboxMessages.ToListAsync());
        Assert.Equal(2, await check.InboxMessages.CountAsync());
    }

    [Fact]
    public async Task Insufficient_funds_does_not_change_balance_and_creates_fail_event()
    {
        CreateAccount("user-1", 100m);
        var request = new PaymentRequested(Guid.NewGuid(), "user-1", 300m);

        await ProcessAsync(Guid.NewGuid(), request);

        await using var check = NewContext();
        Assert.Equal(100m, (await check.Accounts.SingleAsync()).Balance);

        var outbox = await check.OutboxMessages.SingleAsync();
        var result = JsonSerializer.Deserialize<PaymentProcessed>(outbox.Payload)!;
        Assert.False(result.Success);
        Assert.Equal("Insufficient funds", result.Reason);
    }

    [Fact]
    public async Task Missing_account_creates_fail_event()
    {
        var request = new PaymentRequested(Guid.NewGuid(), "user-without-account", 300m);

        await ProcessAsync(Guid.NewGuid(), request);

        await using var check = NewContext();
        var outbox = await check.OutboxMessages.SingleAsync();
        var result = JsonSerializer.Deserialize<PaymentProcessed>(outbox.Payload)!;
        Assert.False(result.Success);
        Assert.Equal("Account not found", result.Reason);
    }

    [Fact]
    public async Task Concurrent_balance_update_is_detected()
    {
        CreateAccount("user-1", 1000m);

        await using var first = NewContext();
        await using var second = NewContext();

        var firstAccount = await first.Accounts.SingleAsync();
        var secondAccount = await second.Accounts.SingleAsync();

        firstAccount.Balance -= 100m;
        firstAccount.Version++;
        secondAccount.Balance -= 200m;
        secondAccount.Version++;

        await first.SaveChangesAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }
}