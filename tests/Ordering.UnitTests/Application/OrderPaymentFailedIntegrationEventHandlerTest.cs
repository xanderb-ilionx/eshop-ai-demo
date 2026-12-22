using eShop.Ordering.API.Application.IntegrationEvents.EventHandling;
using eShop.Ordering.API.Application.IntegrationEvents.Events;
using eShop.Ordering.Domain.AggregatesModel.OrderAggregate;
using eShop.Ordering.UnitTests.Domain;
using Microsoft.Extensions.Logging.Abstractions;

namespace eShop.Ordering.UnitTests.Application;

// Task 1.4 of add-cancel-after-payment: a payment failure that arrives after the order was paid changes nothing.
[TestClass]
public class OrderPaymentFailedIntegrationEventHandlerTest
{
    private const int OrderId = 1;

    [TestMethod]
    public async Task A_late_payment_failure_keeps_a_Paid_order_Paid_and_raises_no_event()
    {
        var order = OrderIn(OrderStatus.Paid);

        await HandlePaymentFailed(order);

        Assert.AreEqual(OrderStatus.Paid, order.OrderStatus);
        Assert.IsEmpty(order.DomainEvents ?? []);
    }

    [TestMethod]
    public async Task A_payment_failure_still_cancels_a_StockConfirmed_order_without_a_refund()
    {
        var order = OrderIn(OrderStatus.StockConfirmed);

        await HandlePaymentFailed(order);

        Assert.AreEqual(OrderStatus.Cancelled, order.OrderStatus);
        Assert.HasCount(1, order.DomainEvents);
        Assert.IsInstanceOfType<OrderCancelledDomainEvent>(order.DomainEvents.Single());
    }

    private static async Task HandlePaymentFailed(Order order)
    {
        var repository = Substitute.For<IOrderRepository>();
        repository.GetForUpdateAsync(OrderId).Returns(order);
        repository.UnitOfWork.SaveEntitiesAsync(Arg.Any<CancellationToken>()).Returns(true);

        // The mediator hands each command to the handler the application registers for it.
        var commandHandler = new SetPaymentFailedOrderStatusCommandHandler(repository);
        var cancelHandler = new CancelOrderCommandHandler(repository);
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<IRequest<bool>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<IRequest<bool>>() switch
            {
                SetPaymentFailedOrderStatusCommand command => commandHandler.Handle(command, CancellationToken.None),
                CancelOrderCommand command => cancelHandler.Handle(command, CancellationToken.None),
                _ => throw new InvalidOperationException("Unexpected command."),
            });

        var handler = new OrderPaymentFailedIntegrationEventHandler(
            mediator, NullLogger<OrderPaymentFailedIntegrationEventHandler>.Instance);

        await handler.Handle(new OrderPaymentFailedIntegrationEvent(OrderId));
    }

    private static Order OrderIn(OrderStatus status)
    {
        var order = new Order("userId", "fakeName", new AddressBuilder().Build(), paymentToken: "pm_test_123", buyerId: 7);
        order.AddOrderItem(12, "Mug", 8.50m, 0m, string.Empty, units: 2);
        order.SetAwaitingValidationStatus();
        order.SetStockConfirmedStatus();
        if (status == OrderStatus.Paid)
        {
            order.SetPaidStatus();
        }

        order.ClearDomainEvents();
        return order;
    }
}
