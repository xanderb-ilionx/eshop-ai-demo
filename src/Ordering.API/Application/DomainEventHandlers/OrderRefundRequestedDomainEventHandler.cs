namespace eShop.Ordering.API.Application.DomainEventHandlers;

public class OrderRefundRequestedDomainEventHandler : INotificationHandler<OrderRefundRequestedDomainEvent>
{
    private readonly IBuyerRepository _buyerRepository;
    private readonly IOrderingIntegrationEventService _orderingIntegrationEventService;

    public OrderRefundRequestedDomainEventHandler(
        IBuyerRepository buyerRepository,
        IOrderingIntegrationEventService orderingIntegrationEventService)
    {
        _buyerRepository = buyerRepository ?? throw new ArgumentNullException(nameof(buyerRepository));
        _orderingIntegrationEventService = orderingIntegrationEventService ?? throw new ArgumentNullException(nameof(orderingIntegrationEventService));
    }

    public async Task Handle(OrderRefundRequestedDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        var order = domainEvent.Order;
        var buyer = await _buyerRepository.FindByIdAsync(order.BuyerId.Value);

        var integrationEvent = new OrderRefundRequestedIntegrationEvent(order.Id, buyer.IdentityGuid, order.GetTotal());

        // Saved to the integration event log in the order's transaction; published after the commit.
        await _orderingIntegrationEventService.AddAndSaveEventAsync(integrationEvent);
    }
}
