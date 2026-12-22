namespace eShop.Ordering.Domain.Events;

/// <summary>
/// Raised when the payment of an order has to be refunded.
/// </summary>
public class OrderRefundRequestedDomainEvent : INotification
{
    public Order Order { get; }

    public OrderRefundRequestedDomainEvent(Order order)
    {
        Order = order;
    }
}
