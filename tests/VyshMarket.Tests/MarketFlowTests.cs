using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VyshMarket.Contracts;
using VyshMarket.Orders.Data;
using VyshMarket.Orders.Orders;
using VyshMarket.Payments.Data;
using VyshMarket.Payments.Payments;

namespace VyshMarket.Tests;

public class MarketFlowTests : IDisposable
{
    private readonly string _ordersPath = Path.Combine(Path.GetTempPath(), $"vysh-orders-{Guid.NewGuid():N}.db");
    private readonly string _paymentsPath = Path.Combine(Path.GetTempPath(), $"vysh-payments-{Guid.NewGuid():N}.db");
    private readonly DbContextOptions<OrdersDbContext> _ordersOptions;
    private readonly DbContextOptions<PaymentsDbContext> _paymentsOptions;

    public MarketFlowTests()
    {
        _ordersOptions = new DbContextOptionsBuilder<OrdersDbContext>()
            .UseSqlite(SqliteConnection(_ordersPath))
            .Options;
        _paymentsOptions = new DbContextOptionsBuilder<PaymentsDbContext>()
            .UseSqlite(SqliteConnection(_paymentsPath))
            .Options;

        using var orders = new OrdersDbContext(_ordersOptions);
        orders.Database.EnsureCreated();
        orders.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");

        using var payments = new PaymentsDbContext(_paymentsOptions);
        payments.Database.EnsureCreated();
        payments.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
    }

    [Fact]
    public async Task Account_is_unique_and_top_up_changes_balance()
    {
        var userId = Guid.NewGuid();
        await using var db = NewPayments();
        var accounts = new AccountService(db);

        var created = await accounts.CreateAsync(userId, CancellationToken.None);
        var duplicate = await accounts.CreateAsync(userId, CancellationToken.None);
        var toppedUp = await accounts.TopUpAsync(userId, 15_050, CancellationToken.None);

        Assert.NotNull(created);
        Assert.Null(duplicate);
        Assert.NotNull(toppedUp);
        Assert.Equal(15_050, toppedUp.BalanceCents);
        Assert.Equal(15_050, await db.LedgerEntries.SumAsync(x => x.AmountCents));
    }

    [Fact]
    public async Task Payment_is_debited_once_and_order_becomes_finished()
    {
        var userId = Guid.NewGuid();
        await using var payments = NewPayments();
        await using var orders = NewOrders();
        var accounts = new AccountService(payments);
        var processor = new PaymentRequestProcessor(payments, NullLogger<PaymentRequestProcessor>.Instance);
        var orderService = new OrderService(orders);

        Assert.NotNull(await accounts.CreateAsync(userId, CancellationToken.None));
        Assert.NotNull(await accounts.TopUpAsync(userId, 5_000, CancellationToken.None));

        var order = await orderService.CreateAsync(userId, 1_250, "Толстовка Вышки", CancellationToken.None);
        var requested = await orders.OutboxMessages.SingleAsync();
        var message = JsonText.Deserialize<OrderPaymentRequested>(requested.Payload);

        await processor.HandleAsync(message, CancellationToken.None);
        await processor.HandleAsync(message, CancellationToken.None);

        var resultMessage = await payments.OutboxMessages.SingleAsync();
        var result = JsonText.Deserialize<OrderPaymentCompleted>(resultMessage.Payload);
        await orderService.ApplyPaymentResultAsync(result, CancellationToken.None);
        await orderService.ApplyPaymentResultAsync(result, CancellationToken.None);

        var stored = await orderService.FindAsync(userId, order.Id, CancellationToken.None);
        var balance = await accounts.FindAsync(userId, CancellationToken.None);

        Assert.Equal(OrderStatuses.New, order.Status);
        Assert.True(result.Success);
        Assert.Equal(OrderStatuses.Finished, stored!.Status);
        Assert.Equal(3_750, balance!.BalanceCents);
        Assert.Equal(1, await payments.InboxMessages.CountAsync());
        Assert.Equal(1, await payments.PaymentDecisions.CountAsync(x => x.Success));
        Assert.Equal(3_750, await payments.LedgerEntries.SumAsync(x => x.AmountCents));
    }

    [Fact]
    public async Task Missing_money_cancels_order_and_keeps_balance()
    {
        var userId = Guid.NewGuid();
        await using var payments = NewPayments();
        await using var orders = NewOrders();
        var accounts = new AccountService(payments);
        var processor = new PaymentRequestProcessor(payments, NullLogger<PaymentRequestProcessor>.Instance);
        var orderService = new OrderService(orders);

        Assert.NotNull(await accounts.CreateAsync(userId, CancellationToken.None));
        Assert.NotNull(await accounts.TopUpAsync(userId, 100, CancellationToken.None));

        var order = await orderService.CreateAsync(userId, 500, "Кружка", CancellationToken.None);
        var message = JsonText.Deserialize<OrderPaymentRequested>((await orders.OutboxMessages.SingleAsync()).Payload);
        await processor.HandleAsync(message, CancellationToken.None);

        var result = JsonText.Deserialize<OrderPaymentCompleted>((await payments.OutboxMessages.SingleAsync()).Payload);
        await orderService.ApplyPaymentResultAsync(result, CancellationToken.None);
        var stored = await orderService.FindAsync(userId, order.Id, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(PaymentReasons.InsufficientFunds, result.Reason);
        Assert.Equal(OrderStatuses.Cancelled, stored!.Status);
        Assert.Equal(100, (await accounts.FindAsync(userId, CancellationToken.None))!.BalanceCents);
        Assert.DoesNotContain(await payments.LedgerEntries.ToListAsync(), x => x.Kind == LedgerKinds.Debit);
    }

    [Fact]
    public async Task Unknown_account_cancels_order()
    {
        var userId = Guid.NewGuid();
        await using var payments = NewPayments();
        var processor = new PaymentRequestProcessor(payments, NullLogger<PaymentRequestProcessor>.Instance);
        var request = new OrderPaymentRequested(Guid.NewGuid(), Guid.NewGuid(), userId, 100);

        await processor.HandleAsync(request, CancellationToken.None);
        var result = JsonText.Deserialize<OrderPaymentCompleted>((await payments.OutboxMessages.SingleAsync()).Payload);

        Assert.False(result.Success);
        Assert.Equal(PaymentReasons.AccountNotFound, result.Reason);
        Assert.Equal(0, await payments.LedgerEntries.CountAsync());
    }

    [Fact]
    public async Task Orders_are_visible_only_to_their_user()
    {
        await using var orders = NewOrders();
        var service = new OrderService(orders);
        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();

        var order = await service.CreateAsync(owner, 100, "Стикерпак", CancellationToken.None);

        Assert.Single(await service.ListAsync(owner, CancellationToken.None));
        Assert.Empty(await service.ListAsync(other, CancellationToken.None));
        Assert.Null(await service.FindAsync(other, order.Id, CancellationToken.None));
    }

    [Fact]
    public async Task Parallel_balance_updates_do_not_lose_money()
    {
        var userId = Guid.NewGuid();
        await using (var seed = NewPayments())
        {
            var accounts = new AccountService(seed);
            Assert.NotNull(await accounts.CreateAsync(userId, CancellationToken.None));
            Assert.NotNull(await accounts.TopUpAsync(userId, 10_000, CancellationToken.None));
        }

        var tasks = new List<Task>();
        for (var i = 0; i < 40; i++)
        {
            tasks.Add(Task.Run(async () =>
            {
                await using var db = NewPayments();
                var accounts = new AccountService(db);
                var updated = await accounts.TopUpAsync(userId, 100, CancellationToken.None);
                Assert.NotNull(updated);
            }));
            tasks.Add(Task.Run(async () =>
            {
                await using var db = NewPayments();
                var processor = new PaymentRequestProcessor(db, NullLogger<PaymentRequestProcessor>.Instance);
                await processor.HandleAsync(
                    new OrderPaymentRequested(Guid.NewGuid(), Guid.NewGuid(), userId, 100),
                    CancellationToken.None);
            }));
        }

        await Task.WhenAll(tasks);

        await using var check = NewPayments();
        var balance = (await check.Accounts.SingleAsync(x => x.UserId == userId)).BalanceCents;
        var ledger = await check.LedgerEntries.SumAsync(x => x.AmountCents);
        var successes = await check.PaymentDecisions.CountAsync(x => x.Success);

        Assert.Equal(40, successes);
        Assert.Equal(10_000, balance);
        Assert.Equal(balance, ledger);
        Assert.True(balance >= 0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1.001)]
    public void Money_rejects_invalid_amounts(decimal amount)
    {
        Assert.False(Money.TryToCents(amount, out _));
    }

    public void Dispose()
    {
        TryDelete(_ordersPath);
        TryDelete(_paymentsPath);
    }

    private OrdersDbContext NewOrders() => new(_ordersOptions);

    private PaymentsDbContext NewPayments() => new(_paymentsOptions);

    private static string SqliteConnection(string path) => $"Data Source={path};Cache=Shared;Default Timeout=30";

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
    }
}
