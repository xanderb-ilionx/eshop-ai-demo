using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using eShop.EventBus.Abstractions;
using eShop.EventBus.Events;
using eShop.IntegrationEventLogEF.Services;
using eShop.Ordering.API.Application.Commands;
using eShop.Ordering.API.Application.IntegrationEvents;
using eShop.Ordering.API.Application.IntegrationEvents.Events;
using eShop.Ordering.API.Application.Models;
using eShop.Ordering.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace eShop.Ordering.GoldenMaster;

// Task 1.5 of add-cancel-after-payment: when the refund request cannot be saved, the cancel changes nothing, and a
// later cancel, once saving works, cancels the order and requests one refund.
[Collection(PostgresCollection.Name)]
public sealed class RefundSaveFailureTests(PostgresFixture postgres)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task A_paid_order_stays_paid_when_its_refund_request_cannot_be_saved()
    {
        var database = "rf_refund_cannot_be_saved";
        await using var app = new OrderingApp($"{postgres.ConnectionString};Database={database}");
        var failure = new RefundSaveFailure();
        await using var failing = app.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(failure);
            services.RemoveAll<IOrderingIntegrationEventService>();
            services.AddTransient<IOrderingIntegrationEventService, RefundFailingEventService>();
        }));
        using var client = failing.CreateClient();
        await PlaceOrderAsync(app, client);
        await PayAsync(failing, app);
        Assert.Equal("Paid", await StatusOfOrder1Async(client));
        var requestId = Guid.NewGuid().ToString();

        failure.Failing = true;
        using (var failed = await CancelAsync(client, requestId))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        }

        Assert.Equal("Paid", await StatusOfOrder1Async(client));
        Assert.Empty(app.Events.TakePublished());

        // The client retries with the same x-requestid, as an idempotent retry would.
        failure.Failing = false;
        using (var retried = await CancelAsync(client, requestId))
        {
            Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        }

        Assert.Equal("Cancelled", await StatusOfOrder1Async(client));
        var published = app.Events.TakePublished();
        Assert.Single(published.OfType<OrderStatusChangedToCancelledIntegrationEvent>());
        var refund = Assert.Single(published.OfType<OrderRefundRequestedIntegrationEvent>());
        Assert.Equal(56.95m, refund.Amount);
    }

    private sealed class RefundSaveFailure
    {
        public volatile bool Failing;
    }

    // Ordering's integration event service, except that saving a refund request fails while Failing is set.
    private sealed class RefundFailingEventService(
        IEventBus eventBus,
        OrderingContext context,
        IIntegrationEventLogService eventLog,
        ILogger<OrderingIntegrationEventService> logger,
        RefundSaveFailure failure) : IOrderingIntegrationEventService
    {
        private readonly OrderingIntegrationEventService _inner = new(eventBus, context, eventLog, logger);

        public Task AddAndSaveEventAsync(IntegrationEvent @event) =>
            failure.Failing && @event is OrderRefundRequestedIntegrationEvent
                ? throw new InvalidOperationException("Saving the refund request failed.")
                : _inner.AddAndSaveEventAsync(@event);

        public Task PublishEventsThroughEventBusAsync(Guid transactionId) => _inner.PublishEventsThroughEventBusAsync(transactionId);
    }

    private static async Task PlaceOrderAsync(OrderingApp app, HttpClient client)
    {
        using var response = await SendAsync(client, "/api/orders", NewOrder(), Guid.NewGuid().ToString(), HttpMethod.Post);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        app.Events.TakePublished();
    }

    // Moves order 1 to Paid, as the grace period, Catalog and PaymentProcessor would.
    private static async Task PayAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> failing, OrderingApp app)
    {
        await using var scope = failing.Services.CreateAsyncScope();
        foreach (var @event in new IntegrationEvent[]
        {
            new GracePeriodConfirmedIntegrationEvent(1),
            new OrderStockConfirmedIntegrationEvent(1),
            new OrderPaymentSucceededIntegrationEvent(1),
        })
        {
            foreach (var handler in scope.ServiceProvider.GetKeyedServices<eShop.EventBus.Abstractions.IIntegrationEventHandler>(@event.GetType()))
            {
                await handler.Handle(@event);
            }
        }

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
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<string?> StatusOfOrder1Async(HttpClient client)
    {
        var order = await client.GetFromJsonAsync<JsonElement>("/api/orders/1?api-version=1.0", TestContext.Current.CancellationToken);
        return order.GetProperty("status").GetString();
    }

    private static CreateOrderRequest NewOrder() => new(
        UserId: OrderingApp.UserId, UserName: "alice", City: "Utrecht", Street: "Oudegracht 1", State: "Utrecht",
        Country: "NL", ZipCode: "3511 AA", PaymentToken: "pm_test_123", Buyer: "alice",
        Items:
        [
            new() { Id = "b1", ProductId = 12, ProductName = "Mug", UnitPrice = 8.50m, OldUnitPrice = 8.50m, Quantity = 2, PictureUrl = "12.webp" },
            new() { Id = "b2", ProductId = 27, ProductName = "Hoodie", UnitPrice = 39.95m, OldUnitPrice = 44.95m, Quantity = 1, PictureUrl = "27.webp" },
        ]);
}
