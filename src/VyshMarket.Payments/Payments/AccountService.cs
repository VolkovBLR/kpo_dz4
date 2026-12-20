using Microsoft.EntityFrameworkCore;
using VyshMarket.Contracts;
using VyshMarket.Payments.Data;

namespace VyshMarket.Payments.Payments;

public sealed class AccountService
{
    private readonly PaymentsDbContext _db;

    public AccountService(PaymentsDbContext db)
    {
        _db = db;
    }

    public async Task<Account?> CreateAsync(Guid userId, CancellationToken cancellationToken)
    {
        var existing = await _db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);
        if (existing is not null)
            return null;

        var account = new Account
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            BalanceCents = 0,
            CreatedAt = DateTime.UtcNow
        };
        _db.Accounts.Add(account);

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            return account;
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            _db.ChangeTracker.Clear();
            return null;
        }
    }

    public Task<Account?> FindAsync(Guid userId, CancellationToken cancellationToken) =>
        _db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);

    public async Task<Account?> TopUpAsync(Guid userId, long amountCents, CancellationToken cancellationToken)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);

        for (var attempt = 1; attempt <= 200; attempt++)
        {
            var account = await _db.Accounts.FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);
            if (account is null)
                return null;

            account.BalanceCents += amountCents;
            try
            {
                await _db.SaveChangesAsync(cancellationToken);
                _db.LedgerEntries.Add(new LedgerEntry
                {
                    Id = Guid.NewGuid(),
                    AccountId = account.Id,
                    AmountCents = amountCents,
                    Kind = LedgerKinds.Credit,
                    CreatedAt = DateTime.UtcNow
                });
                await _db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return account;
            }
            catch (DbUpdateConcurrencyException ex)
            {
                foreach (var entry in ex.Entries)
                    await entry.ReloadAsync(cancellationToken);
            }
        }

        throw new InvalidOperationException("Не удалось пополнить счёт из-за параллельных обновлений.");
    }
}
