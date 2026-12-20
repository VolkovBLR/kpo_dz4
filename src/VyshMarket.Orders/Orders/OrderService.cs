using Microsoft.EntityFrameworkCore;
using VyshMarket.Contracts;
using VyshMarket.Messaging;
using VyshMarket.Orders.Data;

namespace VyshMarket.Orders.Orders;

public sealed class OrderService
{
    private readonly OrdersDbContext _db;

    public OrderService(OrdersDbContext db)
    {
        _db = db;
    }

    public async Task<Order> CreateAsync(Guid userId, long amountCents, string description, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var order = new Order
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            AmountCents = amountCents,
            Description = description,
            Status = OrderStatuses.New,
            CreatedAt = now
        };

        var messageId = Guid.NewGuid();
        var requested = new OrderPaymentRequested(messageId, order.Id, userId, amountCents);

        _db.Orders.Add(order);
        _db.OutboxMessages.Add(new OutboxMessage
        {
            Id = messageId,
            Type = RoutingKeys.OrderPaymentRequested,
            Payload = JsonText.Serialize(requested),
            CreatedAt = now
        });

        await _db.SaveChangesAsync(cancellationToken);
        return order;
    }

    public Task<List<Order>> ListAsync(Guid userId, CancellationToken cancellationToken) =>
        _db.Orders
            .AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(cancellationToken);

    public Task<Order?> FindAsync(Guid userId, Guid orderId, CancellationToken cancellationToken) =>
        _db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == orderId && x.UserId == userId, cancellationToken);

    public async Task ApplyPaymentResultAsync(OrderPaymentCompleted result, CancellationToken cancellationToken)
    {
        var status = result.Success ? OrderStatuses.Finished : OrderStatuses.Cancelled;
        var updated = await _db.Orders
            .Where(x => x.Id == result.OrderId && x.Status == OrderStatuses.New)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Status, status), cancellationToken);

        if (updated == 0 && !await _db.Orders.AnyAsync(x => x.Id == result.OrderId, cancellationToken))
            throw new InvalidOperationException($"Заказ {result.OrderId} ещё не записан.");
    }
}
