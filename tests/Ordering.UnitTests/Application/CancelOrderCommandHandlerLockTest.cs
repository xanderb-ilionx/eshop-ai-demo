namespace eShop.Ordering.UnitTests.Application;

using eShop.Ordering.Domain.AggregatesModel.OrderAggregate;
using eShop.Ordering.UnitTests.Domain;

// Task 1.3 of add-cancel-after-payment: a cancel loads the order locked, so two cancels at the same time cannot both
// see it Paid. The lock itself is Postgres behaviour, tested in Ordering.GoldenMaster (ConcurrentCancelTests).
[TestClass]
public class CancelOrderCommandHandlerLockTest
{
    [TestMethod]
    public async Task Cancelling_loads_the_order_locked_for_the_rest_of_the_transaction()
    {
        var order = PaidOrder();
        var repository = Substitute.For<IOrderRepository>();
        repository.GetForUpdateAsync(1).Returns(order);
        repository.UnitOfWork.SaveEntitiesAsync(Arg.Any<CancellationToken>()).Returns(true);
        var handler = new CancelOrderCommandHandler(repository);

        var result = await handler.Handle(new CancelOrderCommand(1), CancellationToken.None);

        Assert.IsTrue(result);
        Assert.AreEqual(OrderStatus.Cancelled, order.OrderStatus);
        await repository.DidNotReceive().GetAsync(Arg.Any<int>());
    }

    private static Order PaidOrder()
    {
        var order = new Order("userId", "fakeName", new AddressBuilder().Build(), paymentToken: "pm_test_123", buyerId: 7);
        order.AddOrderItem(12, "Mug", 8.50m, 0m, string.Empty, units: 2);
        order.SetAwaitingValidationStatus();
        order.SetStockConfirmedStatus();
        order.SetPaidStatus();
        order.ClearDomainEvents();
        return order;
    }
}
