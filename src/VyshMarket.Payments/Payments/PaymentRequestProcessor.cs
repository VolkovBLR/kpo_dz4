using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VyshMarket.Contracts;
using VyshMarket.Messaging;
using VyshMarket.Payments.Data;

namespace VyshMarket.Payments.Payments;

public sealed class PaymentRequestProcessor
{
    private readonly PaymentsDbContext _db;
    private readonly ILogger<PaymentRequestProcessor> _logger;

    public PaymentRequestProcessor(PaymentsDbContext db, ILogger<PaymentRequestProcessor> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task HandleAsync(OrderPaymentRequested request, CancellationToken cancellationToken)
    {
        if (await AlreadyHandledAsync(request, cancellationToken))
        {
            _logger.LogInformation(
                "Повторная доставка оплаты заказа {OrderId}, списание не выполняется",
                request.OrderId);
            return;
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTime.UtcNow;

        _db.InboxMessages.Add(new InboxMessage
        {
            Id = request.MessageId,
            Type = RoutingKeys.OrderPaymentRequested,
            ProcessedAt = now
        });
        _db.PaymentDecisions.Add(new PaymentDecision
        {
            OrderId = request.OrderId,
            MessageId = request.MessageId,
            UserId = request.UserId,
            AmountCents = request.AmountCents,
            CreatedAt = now
        });

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            _db.ChangeTracker.Clear();
            _logger.LogInformation(
                "Повторная доставка оплаты заказа {OrderId}, списание не выполняется",
                request.OrderId);
            return;
        }

        var (success, reason, account) = await TryDebitAsync(request, cancellationToken);
        if (success)
        {
            _db.LedgerEntries.Add(new LedgerEntry
            {
                Id = Guid.NewGuid(),
                AccountId = account!.Id,
                OrderId = request.OrderId,
                AmountCents = -request.AmountCents,
                Kind = LedgerKinds.Debit,
                CreatedAt = DateTime.UtcNow
            });
        }

        var decision = await _db.PaymentDecisions.FirstAsync(x => x.OrderId == request.OrderId, cancellationToken);
        decision.Success = success;
        decision.Reason = reason;

        var resultId = Guid.NewGuid();
        var result = new OrderPaymentCompleted(resultId, request.OrderId, request.UserId, success, reason);
        _db.OutboxMessages.Add(new OutboxMessage
        {
            Id = resultId,
            Type = RoutingKeys.OrderPaymentCompleted,
            Payload = JsonText.Serialize(result),
            CreatedAt = DateTime.UtcNow
        });

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        _logger.LogInformation(
            "Оплата заказа {OrderId}: {Outcome}",
            request.OrderId,
            success ? OrderStatuses.Finished : reason);
    }

    private async Task<(bool Success, string? Reason, Account? Account)> TryDebitAsync(
        OrderPaymentRequested request,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= 200; attempt++)
        {
            var account = await _db.Accounts.FirstOrDefaultAsync(x => x.UserId == request.UserId, cancellationToken);
            if (account is null)
                return (false, PaymentReasons.AccountNotFound, null);

            if (account.BalanceCents < request.AmountCents)
                return (false, PaymentReasons.InsufficientFunds, account);

            account.BalanceCents -= request.AmountCents;
            try
            {
                await _db.SaveChangesAsync(cancellationToken);
                return (true, null, account);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                foreach (var entry in ex.Entries)
                    await entry.ReloadAsync(cancellationToken);
            }
        }

        throw new InvalidOperationException("Не удалось списать деньги из-за параллельных обновлений.");
    }

    private async Task<bool> AlreadyHandledAsync(OrderPaymentRequested request, CancellationToken cancellationToken)
    {
        if (_db.ChangeTracker.Entries<InboxMessage>().Any(entry => entry.Entity.Id == request.MessageId)
            || _db.ChangeTracker.Entries<PaymentDecision>().Any(entry => entry.Entity.OrderId == request.OrderId))
            return true;

        return await _db.InboxMessages.AnyAsync(x => x.Id == request.MessageId, cancellationToken)
            || await _db.PaymentDecisions.AnyAsync(x => x.OrderId == request.OrderId, cancellationToken);
    }
}
