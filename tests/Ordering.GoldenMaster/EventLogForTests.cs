using eShop.EventBus.Events;
using eShop.IntegrationEventLogEF;
using eShop.IntegrationEventLogEF.Services;
using eShop.Ordering.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace eShop.Ordering.GoldenMaster;

// IntegrationEventLogService finds event types in Assembly.GetEntryAssembly(), which is the test host here, not
// Ordering.API, so it cannot read back the events it saved. This stand-in does the same query and resolves the type
// from Ordering.API; everything else goes to the real service. Production code is unchanged.
public sealed class EventLogForTests(OrderingContext context) : IIntegrationEventLogService
{
    private readonly IntegrationEventLogService<OrderingContext> _inner = new(context);

    public async Task<IEnumerable<IntegrationEventLogEntry>> RetrieveEventLogsPendingToPublishAsync(Guid transactionId)
    {
        var pending = await context.Set<IntegrationEventLogEntry>()
            .Where(e => e.TransactionId == transactionId && e.State == EventStateEnum.NotPublished)
            .ToListAsync();
        return pending.OrderBy(e => e.CreationTime)
            .Select(e => e.DeserializeJsonContent(typeof(Program).Assembly.GetType(e.EventTypeName)
                ?? throw new InvalidOperationException($"Unknown integration event type {e.EventTypeName}.")))
            .ToList();
    }

    public Task SaveEventAsync(IntegrationEvent @event, IDbContextTransaction transaction) => _inner.SaveEventAsync(@event, transaction);

    public Task MarkEventAsPublishedAsync(Guid eventId) => _inner.MarkEventAsPublishedAsync(eventId);

    public Task MarkEventAsInProgressAsync(Guid eventId) => _inner.MarkEventAsInProgressAsync(eventId);

    public Task MarkEventAsFailedAsync(Guid eventId) => _inner.MarkEventAsFailedAsync(eventId);
}
