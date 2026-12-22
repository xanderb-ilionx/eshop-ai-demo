using eShop.Ordering.API.Application.DomainEventHandlers;
using eShop.Ordering.API.Application.IntegrationEvents;
using eShop.Ordering.API.Application.IntegrationEvents.Events;
using eShop.Ordering.Domain.AggregatesModel.OrderAggregate;
using eShop.Ordering.UnitTests.Domain;

namespace eShop.Ordering.UnitTests.Application;

[TestClass]
public class OrderRefundRequestedDomainEventHandlerTest
{
    private const int OrderId = 42;
    private const int BuyerId = 7;
    private const string BuyerIdentityGuid = "buyer-identity-guid";

    private readonly IBuyerRepository _buyerRepository = Substitute.For<IBuyerRepository>();
    private readonly IOrderingIntegrationEventService _integrationEventService = Substitute.For<IOrderingIntegrationEventService>();

    [TestMethod]
    public async Task Handle_saves_one_refund_request_with_order_id_buyer_identity_and_order_total()
    {
        var order = OrderWithTotal56_95();
        _buyerRepository.FindByIdAsync(BuyerId).Returns(new Buyer(BuyerIdentityGuid, "buyer name"));
        var handler = new OrderRefundRequestedDomainEventHandler(_buyerRepository, _integrationEventService);

        await handler.Handle(new OrderRefundRequestedDomainEvent(order), CancellationToken.None);

        // AddAndSaveEventAsync writes to the integration event log in the order's transaction (AC-1.1.2).
        var saved = _integrationEventService.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(IOrderingIntegrationEventService.AddAndSaveEventAsync))
            .Select(call => call.GetArguments()[0])
            .ToList();
        Assert.HasCount(1, saved);
        var refund = saved[0] as OrderRefundRequestedIntegrationEvent;
        Assert.IsNotNull(refund);
        Assert.AreEqual(OrderId, refund.OrderId);
        Assert.AreEqual(BuyerIdentityGuid, refund.BuyerIdentityGuid);
        Assert.AreEqual(56.95m, refund.Amount);
    }

    [TestMethod]
    public async Task Handle_does_not_publish_directly()
    {
        _buyerRepository.FindByIdAsync(BuyerId).Returns(new Buyer(BuyerIdentityGuid, "buyer name"));
        var handler = new OrderRefundRequestedDomainEventHandler(_buyerRepository, _integrationEventService);

        await handler.Handle(new OrderRefundRequestedDomainEvent(OrderWithTotal56_95()), CancellationToken.None);

        await _integrationEventService.DidNotReceiveWithAnyArgs().PublishEventsThroughEventBusAsync(default);
    }

    private static Order OrderWithTotal56_95()
    {
        var order = new Order("userId", "fakeName", new AddressBuilder().Build(), paymentToken: "pm_test_123", buyerId: BuyerId);
        order.AddOrderItem(1, "product one", 49.00m, 0m, string.Empty, units: 1);
        order.AddOrderItem(2, "product two", 7.95m, 0m, string.Empty, units: 1);
        typeof(Order).GetProperty(nameof(Order.Id))!.SetValue(order, OrderId);
        return order;
    }
}
