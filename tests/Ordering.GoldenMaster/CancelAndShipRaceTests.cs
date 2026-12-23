using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using eShop.Ordering.API.Application.Commands;
using eShop.Ordering.API.Application.IntegrationEvents.Events;
using eShop.Ordering.API.Application.Models;
using eShop.Ordering.Domain.AggregatesModel.OrderAggregate;
using eShop.Ordering.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace eShop.Ordering.GoldenMaster;

// Task 1.6 of add-cancel-after-payment: a cancel and a shipment of a Paid order at the same time; only one succeeds.
[Collection(PostgresCollection.Name)]
public sealed class CancelAndShipRaceTests(PostgresFixture postgres)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task A_paid_order_is_either_shipped_or_cancelled_with_a_refund()
    {
        await using var app = new OrderingApp($"{postgres.ConnectionString};Database=cs_cancel_and_ship_at_the_same_time");
        var rendezvous = new Rendezvous();
        // Each command waits, just before it saves, for the other to get there too. Without a lock on both sides, both
        // have read the order as Paid by then. With it, the first goes on alone after the wait and the second is refused.
        await using var racing = app.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.ConfigureDbContext<OrderingContext>(options => options.AddInterceptors(rendezvous))));
        using var client = racing.CreateClient();
        await PlaceOrderAsync(app, client);
        await PayAsync(racing, app);

        var cancel = SendAsync(client, "/api/orders/cancel", new CancelOrderCommand(1));
        var ship = SendAsync(client, "/api/orders/ship", new ShipOrderCommand(1));
        using var cancelResponse = await cancel;
        using var shipResponse = await ship;

        var cancelled = cancelResponse.StatusCode == HttpStatusCode.OK;
        Assert.Equal(cancelled ? HttpStatusCode.OK : HttpStatusCode.InternalServerError, cancelResponse.StatusCode);
        Assert.Equal(cancelled ? HttpStatusCode.InternalServerError : HttpStatusCode.OK, shipResponse.StatusCode);
        Assert.Equal(cancelled ? "Cancelled" : "Shipped", await StatusOfOrder1Async(client));
        var published = app.Events.TakePublished();
        Assert.Equal(cancelled ? 1 : 0, published.OfType<OrderRefundRequestedIntegrationEvent>().Count());
        Assert.Equal(cancelled ? 0 : 1, published.OfType<OrderStatusChangedToShippedIntegrationEvent>().Count());
    }

    private sealed class Rendezvous : SaveChangesInterceptor
    {
        private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(3);
        private readonly TaskCompletionSource _bothArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrivals;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var changing = eventData.Context?.ChangeTracker.Entries<Order>()
                .Any(e => e.State == EntityState.Modified && e.Entity.OrderStatus is OrderStatus.Cancelled or OrderStatus.Shipped) ?? false;
            if (changing)
            {
                if (Interlocked.Increment(ref _arrivals) >= 2)
                {
                    _bothArrived.TrySetResult();
                }

                await Task.WhenAny(_bothArrived.Task, Task.Delay(MaxWait, cancellationToken));
            }

            return result;
        }
    }

    private static async Task PlaceOrderAsync(OrderingApp app, HttpClient client)
    {
        using var response = await SendAsync(client, "/api/orders", NewOrder(), HttpMethod.Post);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        app.Events.TakePublished();
    }

    // Moves order 1 to Paid, as the grace period, Catalog and PaymentProcessor would.
    private static async Task PayAsync(WebApplicationFactory<Program> racing, OrderingApp app)
    {
        await using var scope = racing.Services.CreateAsyncScope();
        foreach (var @event in new eShop.EventBus.Events.IntegrationEvent[]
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

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, object body, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Put, path + "?api-version=1.0")
        {
            Content = JsonContent.Create(body, body.GetType(), options: Json),
        };
        request.Headers.Add("x-requestid", Guid.NewGuid().ToString());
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

    private static CreateOrderRequest NewOrder() => new(
        UserId: OrderingApp.UserId, UserName: "alice", City: "Utrecht", Street: "Oudegracht 1", State: "Utrecht",
        Country: "NL", ZipCode: "3511 AA", PaymentToken: "pm_test_123", Buyer: "alice",
        Items:
        [
            new() { Id = "b1", ProductId = 12, ProductName = "Mug", UnitPrice = 8.50m, OldUnitPrice = 8.50m, Quantity = 2, PictureUrl = "12.webp" },
            new() { Id = "b2", ProductId = 27, ProductName = "Hoodie", UnitPrice = 39.95m, OldUnitPrice = 44.95m, Quantity = 1, PictureUrl = "27.webp" },
        ]);
}
