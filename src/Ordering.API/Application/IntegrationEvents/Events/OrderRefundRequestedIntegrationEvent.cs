namespace eShop.Ordering.API.Application.IntegrationEvents.Events;

public record OrderRefundRequestedIntegrationEvent : IntegrationEvent
{
    public int OrderId { get; }
    public string BuyerIdentityGuid { get; }
    public decimal Amount { get; }

    public OrderRefundRequestedIntegrationEvent(int orderId, string buyerIdentityGuid, decimal amount)
    {
        OrderId = orderId;
        BuyerIdentityGuid = buyerIdentityGuid;
        Amount = amount;
    }
}
