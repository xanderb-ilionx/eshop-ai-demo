using eShop.Ordering.API.Application.Commands;
using eShop.Ordering.API.Application.IntegrationEvents.Events;
using eShop.Ordering.API.Application.Models;

namespace eShop.Ordering.GoldenMaster;

// Golden master of the Ordering service: records what the API returns and which integration events it publishes,
// step by step through the order life cycle, so a change in behaviour shows up as a snapshot diff. These tests
// describe the current behaviour, right or wrong; a diff is a behaviour change to explain, not a test to update.
[Collection(PostgresCollection.Name)]
public sealed class OrderFlowTests(PostgresFixture postgres)
{
    [Fact]
    public async Task An_order_goes_from_submitted_to_shipped()
    {
        await using var app = AppFor(nameof(An_order_goes_from_submitted_to_shipped));
        var scenario = new Scenario(app);

        await scenario.PostAsync("place the order", "/api/orders", NewOrder());
        await scenario.GetAsync("list my orders", "/api/orders");
        await scenario.DeliverAsync("grace period ends", new GracePeriodConfirmedIntegrationEvent(1));
        await scenario.DeliverAsync("stock is confirmed", new OrderStockConfirmedIntegrationEvent(1));
        await scenario.DeliverAsync("payment succeeds", new OrderPaymentSucceededIntegrationEvent(1));
        await scenario.PutAsUserAsync("another buyer cancels the order", "/api/orders/cancel", new CancelOrderCommand(1), "another-buyer");
        await scenario.PutAsync("the buyer ships the order", "/api/orders/ship", new ShipOrderCommand(1));
        await scenario.PutAsUserAsync("ship the order", "/api/orders/ship", new ShipOrderCommand(1), OrderingApp.OrderManager);
        await scenario.GetAsync("get the order", "/api/orders/1");
        await scenario.GetAsUserAsync("another buyer gets the order", "/api/orders/1", "another-buyer");

        scenario.Verify();
    }

    [Fact]
    public async Task An_order_without_stock_is_cancelled()
    {
        await using var app = AppFor(nameof(An_order_without_stock_is_cancelled));
        var scenario = new Scenario(app);

        await scenario.PostAsync("place the order", "/api/orders", NewOrder());
        await scenario.DeliverAsync("grace period ends", new GracePeriodConfirmedIntegrationEvent(1));
        await scenario.DeliverAsync("stock is rejected for one product", new OrderStockRejectedIntegrationEvent(1,
            [new ConfirmedOrderStockItem(12, hasStock: true), new ConfirmedOrderStockItem(27, hasStock: false)]));
        await scenario.GetAsync("get the order", "/api/orders/1");

        scenario.Verify();
    }

    [Fact]
    public async Task An_order_whose_payment_fails_is_cancelled()
    {
        await using var app = AppFor(nameof(An_order_whose_payment_fails_is_cancelled));
        var scenario = new Scenario(app);

        await scenario.PostAsync("place the order", "/api/orders", NewOrder());
        await scenario.DeliverAsync("grace period ends", new GracePeriodConfirmedIntegrationEvent(1));
        await scenario.DeliverAsync("stock is confirmed", new OrderStockConfirmedIntegrationEvent(1));
        await scenario.DeliverAsync("payment fails", new OrderPaymentFailedIntegrationEvent(1));
        await scenario.GetAsync("get the order", "/api/orders/1");

        scenario.Verify();
    }

    [Fact]
    public async Task A_customer_cancels_before_and_after_payment()
    {
        await using var app = AppFor(nameof(A_customer_cancels_before_and_after_payment));
        var scenario = new Scenario(app);

        await scenario.PostAsync("place order 1", "/api/orders", NewOrder());
        await scenario.PutAsync("cancel order 1 while submitted", "/api/orders/cancel", new CancelOrderCommand(1));
        await scenario.PostAsync("place order 2", "/api/orders", NewOrder());
        await scenario.DeliverAsync("grace period of order 2 ends", new GracePeriodConfirmedIntegrationEvent(2));
        await scenario.DeliverAsync("stock of order 2 is confirmed", new OrderStockConfirmedIntegrationEvent(2));
        await scenario.DeliverAsync("payment of order 2 succeeds", new OrderPaymentSucceededIntegrationEvent(2));
        await scenario.PutAsync("cancel order 2 after payment", "/api/orders/cancel", new CancelOrderCommand(2));
        await scenario.PutAsUserAsync("ship order 2", "/api/orders/ship", new ShipOrderCommand(2), OrderingApp.OrderManager);
        await scenario.PutAsync("cancel order 2 after shipping", "/api/orders/cancel", new CancelOrderCommand(2));
        await scenario.GetAsync("list my orders", "/api/orders");

        scenario.Verify();
    }

    [Fact]
    public async Task A_draft_order_totals_the_basket()
    {
        await using var app = AppFor(nameof(A_draft_order_totals_the_basket));
        var scenario = new Scenario(app);

        await scenario.PostAsync("draft from the basket", "/api/orders/draft", new CreateOrderDraftCommand(OrderingApp.UserId, Items()));

        scenario.Verify();
    }

    private OrderingApp AppFor(string scenario)
    {
        var database = "gm_" + string.Concat(scenario.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        return new OrderingApp($"{postgres.ConnectionString};Database={database[..Math.Min(database.Length, 60)]}");
    }

    private static CreateOrderRequest NewOrder() => new(
        UserId: OrderingApp.UserId, UserName: "alice", City: "Utrecht", Street: "Oudegracht 1", State: "Utrecht",
        Country: "NL", ZipCode: "3511 AA", PaymentToken: "pm_test_123", Buyer: "alice", Items: Items());

    private static List<BasketItem> Items() =>
    [
        new() { Id = "b1", ProductId = 12, ProductName = "Mug", UnitPrice = 8.50m, OldUnitPrice = 8.50m, Quantity = 2, PictureUrl = "12.webp" },
        new() { Id = "b2", ProductId = 27, ProductName = "Hoodie", UnitPrice = 39.95m, OldUnitPrice = 44.95m, Quantity = 1, PictureUrl = "27.webp" },
    ];
}
