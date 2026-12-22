namespace eShop.Ordering.UnitTests.Domain;

using eShop.Ordering.Domain.AggregatesModel.OrderAggregate;

[TestClass]
public class OrderCancelAfterPaymentTest
{
    [TestMethod]
    public void Cancelling_a_paid_order_cancels_it_and_requests_one_refund_of_the_order_total()
    {
        var order = OrderIn(OrderStatus.Paid);

        order.SetCancelledStatus();

        Assert.AreEqual(OrderStatus.Cancelled, order.OrderStatus);
        Assert.HasCount(1, order.DomainEvents.OfType<OrderCancelledDomainEvent>());
        var refunds = order.DomainEvents.OfType<OrderRefundRequestedDomainEvent>().ToList();
        Assert.HasCount(1, refunds);
        Assert.AreSame(order, refunds[0].Order);
        Assert.AreEqual(56.95m, refunds[0].Order.GetTotal());
    }

    [TestMethod]
    [DataRow(nameof(OrderStatus.Submitted))]
    [DataRow(nameof(OrderStatus.AwaitingValidation))]
    [DataRow(nameof(OrderStatus.StockConfirmed))]
    public void Cancelling_an_unpaid_order_cancels_it_without_a_refund(string status)
    {
        var order = OrderIn(Enum.Parse<OrderStatus>(status));

        order.SetCancelledStatus();

        Assert.AreEqual(OrderStatus.Cancelled, order.OrderStatus);
        Assert.HasCount(1, order.DomainEvents.OfType<OrderCancelledDomainEvent>());
        Assert.IsEmpty(order.DomainEvents.OfType<OrderRefundRequestedDomainEvent>());
    }

    [TestMethod]
    public void Cancelling_a_shipped_order_is_refused_and_changes_nothing()
    {
        var order = OrderIn(OrderStatus.Shipped);

        Assert.ThrowsExactly<OrderingDomainException>(order.SetCancelledStatus);

        Assert.AreEqual(OrderStatus.Shipped, order.OrderStatus);
        Assert.IsEmpty(order.DomainEvents ?? []);
    }

    [TestMethod]
    public void Cancelling_a_cancelled_paid_order_again_requests_no_second_refund()
    {
        var order = OrderIn(OrderStatus.Paid);
        order.SetCancelledStatus();
        order.ClearDomainEvents();

        order.SetCancelledStatus();

        Assert.AreEqual(OrderStatus.Cancelled, order.OrderStatus);
        Assert.IsEmpty(order.DomainEvents.OfType<OrderRefundRequestedDomainEvent>());
    }

    // Walks a fresh order of total 56.95 through the life cycle to the status asked for, then forgets the events
    // raised on the way.
    private static Order OrderIn(OrderStatus status)
    {
        var order = new Order("userId", "fakeName", new AddressBuilder().Build(), paymentToken: "pm_test_123", buyerId: 7);
        order.AddOrderItem(12, "Mug", 8.50m, 0m, string.Empty, units: 2);
        order.AddOrderItem(27, "Hoodie", 39.95m, 0m, string.Empty, units: 1);

        if (status >= OrderStatus.AwaitingValidation) order.SetAwaitingValidationStatus();
        if (status >= OrderStatus.StockConfirmed) order.SetStockConfirmedStatus();
        if (status >= OrderStatus.Paid) order.SetPaidStatus();
        if (status >= OrderStatus.Shipped) order.SetShippedStatus();

        Assert.AreEqual(status, order.OrderStatus);
        order.ClearDomainEvents();
        return order;
    }
}
