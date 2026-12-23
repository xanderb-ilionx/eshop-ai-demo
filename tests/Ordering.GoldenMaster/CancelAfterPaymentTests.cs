using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using eShop.EventBus.Events;
using eShop.Ordering.API.Application.Commands;
using eShop.Ordering.API.Application.IntegrationEvents.Events;
using eShop.Ordering.API.Application.Models;

namespace eShop.Ordering.GoldenMaster;

// Cancel after payment (openspec change add-cancel-after-payment, task 1.2), asserted through the API: the response,
// the order's status and the integration events Ordering publishes.
[Collection(PostgresCollection.Name)]
public sealed class CancelAfterPaymentTests(PostgresFixture postgres)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task A_paid_order_is_cancelled_and_its_total_refunded()
    {
        await using var app = AppFor(nameof(A_paid_order_is_cancelled_and_its_total_refunded));
        using var client = app.CreateClient();
        await PlaceOrderAsync(app, client);
        await PayAsync(app);

        using var response = await CancelAsync(client, NewRequestId());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Cancelled", await StatusOfOrder1Async(client));
        var published = app.Events.TakePublished();
        Assert.Single(published.OfType<OrderStatusChangedToCancelledIntegrationEvent>());
        var refund = Assert.Single(published.OfType<OrderRefundRequestedIntegrationEvent>());
        Assert.Equal(1, refund.OrderId);
        Assert.Equal(OrderingApp.UserId, refund.BuyerIdentityGuid);
        Assert.Equal(56.95m, refund.Amount);
        Assert.Equal(2, published.Count);
    }

    [Fact]
    public async Task A_submitted_order_is_cancelled_without_a_refund()
    {
        await using var app = AppFor(nameof(A_submitted_order_is_cancelled_without_a_refund));
        using var client = app.CreateClient();
        await PlaceOrderAsync(app, client);

        using var response = await CancelAsync(client, NewRequestId());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Cancelled", await StatusOfOrder1Async(client));
        var published = app.Events.TakePublished();
        Assert.Single(published.OfType<OrderStatusChangedToCancelledIntegrationEvent>());
        Assert.Empty(published.OfType<OrderRefundRequestedIntegrationEvent>());
    }

    [Fact]
    public async Task A_shipped_order_cannot_be_cancelled()
    {
        await using var app = AppFor(nameof(A_shipped_order_cannot_be_cancelled));
        using var client = app.CreateClient();
        await PlaceOrderAsync(app, client);
        await PayAsync(app);
        using (var ship = await SendAsync(client, "/api/orders/ship", new ShipOrderCommand(1), NewRequestId()))
        {
            Assert.Equal(HttpStatusCode.OK, ship.StatusCode);
        }
        app.Events.TakePublished();

        using var response = await CancelAsync(client, NewRequestId());

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("Cancel order failed to process.", problem.GetProperty("detail").GetString());
        Assert.Equal("Shipped", await StatusOfOrder1Async(client));
        Assert.Empty(app.Events.TakePublished());
    }

    [Fact]
    public async Task Cancelling_a_cancelled_paid_order_again_requests_no_second_refund()
    {
        await using var app = AppFor(nameof(Cancelling_a_cancelled_paid_order_again_requests_no_second_refund));
        using var client = app.CreateClient();
        await PlaceOrderAsync(app, client);
        await PayAsync(app);
        var requestId = NewRequestId();
        using (var first = await CancelAsync(client, requestId))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }
        Assert.Single(app.Events.TakePublished().OfType<OrderRefundRequestedIntegrationEvent>());

        using (var sameRequestId = await CancelAsync(client, requestId))
        {
            Assert.Equal(HttpStatusCode.OK, sameRequestId.StatusCode);
        }
        using (var newRequestId = await CancelAsync(client, NewRequestId()))
        {
            Assert.Equal(HttpStatusCode.OK, newRequestId.StatusCode);
        }

        Assert.Equal("Cancelled", await StatusOfOrder1Async(client));
        Assert.Empty(app.Events.TakePublished().OfType<OrderRefundRequestedIntegrationEvent>());
    }

    private OrderingApp AppFor(string test)
    {
        var database = "ca_" + string.Concat(test.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        return new OrderingApp($"{postgres.ConnectionString};Database={database[..Math.Min(database.Length, 60)]}");
    }

    private static async Task PlaceOrderAsync(OrderingApp app, HttpClient client)
    {
        using var response = await SendAsync(client, "/api/orders", NewOrder(), NewRequestId(), HttpMethod.Post);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        app.Events.TakePublished();
    }

    // Moves order 1 to Paid, as the grace period, Catalog and PaymentProcessor would.
    private static async Task PayAsync(OrderingApp app)
    {
        await app.DeliverAsync(new GracePeriodConfirmedIntegrationEvent(1));
        await app.DeliverAsync(new OrderStockConfirmedIntegrationEvent(1));
        await app.DeliverAsync(new OrderPaymentSucceededIntegrationEvent(1));
        app.Events.TakePublished();
    }

    private static Task<HttpResponseMessage> CancelAsync(HttpClient client, string requestId) =>
        SendAsync(client, "/api/orders/cancel", new CancelOrderCommand(1), requestId);

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, object body, string requestId, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Put, path + "?api-version=1.0")
        {
            Content = JsonContent.Create(body, body.GetType(), options: Json),
        };
        request.Headers.Add("x-requestid", requestId);
        if (body is ShipOrderCommand)
        {
            request.Headers.Add(OrderingApp.UserHeader, OrderingApp.OrderManager);
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<string?> StatusOfOrder1Async(HttpClient client)
    {
        var order = await client.GetFromJsonAsync<JsonElement>("/api/orders/1?api-version=1.0", TestContext.Current.CancellationToken);
        return order.GetProperty("status").GetString();
    }

    private static string NewRequestId() => Guid.NewGuid().ToString();

    private static CreateOrderRequest NewOrder() => new(
        UserId: OrderingApp.UserId, UserName: "alice", City: "Utrecht", Street: "Oudegracht 1", State: "Utrecht",
        Country: "NL", ZipCode: "3511 AA", PaymentToken: "pm_test_123", Buyer: "alice",
        Items:
        [
            new() { Id = "b1", ProductId = 12, ProductName = "Mug", UnitPrice = 8.50m, OldUnitPrice = 8.50m, Quantity = 2, PictureUrl = "12.webp" },
            new() { Id = "b2", ProductId = 27, ProductName = "Hoodie", UnitPrice = 39.95m, OldUnitPrice = 44.95m, Quantity = 1, PictureUrl = "27.webp" },
        ]);
}
