using eShop.EventBus.Abstractions;
using eShop.EventBus.Events;

namespace eShop.Ordering.GoldenMaster;

// Stands in for the message broker: keeps every integration event Ordering publishes, in order.
public sealed class RecordingEventBus : IEventBus
{
    private readonly List<IntegrationEvent> _published = [];
    private readonly Lock _gate = new();

    public Task PublishAsync(IntegrationEvent @event)
    {
        lock (_gate)
        {
            _published.Add(@event);
        }

        return Task.CompletedTask;
    }

    // The events published since the previous call.
    public IReadOnlyList<IntegrationEvent> TakePublished()
    {
        lock (_gate)
        {
            var taken = _published.ToList();
            _published.Clear();
            return taken;
        }
    }
}
