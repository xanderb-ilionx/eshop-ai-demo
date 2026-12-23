using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using eShop.EventBus.Abstractions;
using eShop.EventBus.Events;
using eShop.Ordering.API.Application.Commands;
using eShop.Ordering.API.Application.IntegrationEvents.Events;
using eShop.Ordering.Domain.AggregatesModel.OrderAggregate;
using eShop.Ordering.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace eShop.Ordering.GoldenMaster;

// Who may place, cancel and ship an order (openspec change restrict-order-access), asserted through the API against a
// real database. Buyer A is OrderingApp.UserId, the user of every request that names no other.
[Collection(PostgresCollection.Name)]
public sealed class OrderAccessTests(PostgresFixture postgres)
{
    private const string BuyerA = OrderingApp.UserId;
    private const string BuyerB = "5d1c7a52-0f0e-4b0e-9a55-3f7f3f1f0b02";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // AC-1.1.1
    [Fact]
    public async Task An_order_for_another_buyer_is_refused()
    {
        await using var app = AppFor("place_other");
        using var client = app.CreateClient();

        using var response = await PlaceAsync(client, NewOrder(BuyerB));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await OrderCountAsync(client, BuyerA));
        Assert.Equal(0, await OrderCountAsync(client, BuyerB));
        Assert.Empty(app.Events.TakePublished());
    }

    // AC-1.1.2
    [Fact]
    public async Task An_order_with_the_id_of_the_buyer_is_placed()
    {
        await using var app = AppFor("place_own");
        using var client = app.CreateClient();

        using var response = await PlaceAsync(client, NewOrder(BuyerA));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await OrderCountAsync(client, BuyerA));
    }

    // AC-1.1.3
    [Theory]
    [InlineData("missing")]
    [InlineData("null")]
    [InlineData("empty")]
    public async Task An_order_without_a_user_id_is_placed_for_the_signed_in_buyer(string userId)
    {
        await using var app = AppFor("place_without_id_" + userId);
        using var client = app.CreateClient();
        var order = NewOrder(userId == "empty" ? "" : null);
        if (userId == "missing")
        {
            order.Remove("userId");
        }

        using var response = await PlaceAsync(client, order);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await OrderCountAsync(client, BuyerA));
        var started = Assert.Single(app.Events.TakePublished().OfType<OrderStartedIntegrationEvent>());
        Assert.Equal(BuyerA, started.UserId);
    }

    // AC-1.1.4
    [Fact]
    public async Task A_refused_order_can_be_corrected_with_the_same_request_id()
    {
        await using var app = AppFor("place_corrected");
        using var client = app.CreateClient();
        var requestId = Guid.NewGuid();
        using (var refused = await PlaceAsync(client, NewOrder(BuyerB), requestId: requestId))
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        using var response = await PlaceAsync(client, NewOrder(BuyerA), requestId: requestId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await OrderCountAsync(client, BuyerA));
        Assert.Equal(0, await OrderCountAsync(client, BuyerB));
    }

    // AC-1.1.5
    [Theory]
    [InlineData(null)]
    [InlineData(BuyerB)]
    public async Task A_token_without_a_user_places_no_order(string? userId)
    {
        await using var app = AppFor("place_no_user_" + (userId is null ? "without_id" : "with_id"));
        using var client = app.CreateClient();

        using var response = await PlaceAsync(client, NewOrder(userId), OrderingApp.NoUser);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await InDatabaseAsync(app, context => context.Orders.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Empty(app.Events.TakePublished());
    }

    // AC-1.2.1 and AC-1.2.2: both answers are the same, so the answer does not show that the order exists.
    [Theory]
    [InlineData("Submitted")]
    [InlineData("Paid")]
    public async Task Another_buyer_gets_the_answer_of_an_order_that_does_not_exist(string status)
    {
        await using var app = AppFor("cancel_other_" + status.ToLowerInvariant());
        using var client = app.CreateClient();
        await PlaceOrder1Async(app, client);
        if (status == "Paid")
        {
            await PayOrder1Async(app, app);
        }

        using var response = await CancelAsync(client, 1, BuyerB);
        using var unknown = await CancelAsync(client, 999999, BuyerB);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(
            await unknown.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(status, await StatusOfOrder1Async(client));
        Assert.Empty(app.Events.TakePublished());
    }

    // AC-1.2.3
    [Fact]
    public async Task The_buyer_cancels_their_own_order()
    {
        await using var app = AppFor("cancel_own");
        using var client = app.CreateClient();
        await PlaceOrder1Async(app, client);

        using var response = await CancelAsync(client, 1, BuyerA);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Cancelled", await StatusOfOrder1Async(client));
    }

    // AC-1.2.4
    [Fact]
    public async Task Only_the_buyer_learns_that_a_shipped_order_cannot_be_cancelled()
    {
        await using var app = AppFor("cancel_shipped");
        using var client = app.CreateClient();
        await PlaceOrder1Async(app, client);
        await PayOrder1Async(app, app);
        using (var shipped = await ShipAsync(client, 1, OrderingApp.OrderManager))
        {
            Assert.Equal(HttpStatusCode.OK, shipped.StatusCode);
        }

        using var other = await CancelAsync(client, 1, BuyerB);
        using var own = await CancelAsync(client, 1, BuyerA);

        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, own.StatusCode);
        Assert.Equal("Cancel order failed to process.", await DetailAsync(own));
        Assert.Equal("Shipped", await StatusOfOrder1Async(client));
    }

    // AC-1.2.5
    [Fact]
    public async Task Another_buyer_does_not_get_the_answer_to_a_repeated_request()
    {
        await using var app = AppFor("cancel_repeated");
        using var client = app.CreateClient();
        await PlaceOrder1Async(app, client);
        var requestId = Guid.NewGuid();
        using (var own = await CancelAsync(client, 1, BuyerA, requestId))
        {
            Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        }

        using var other = await CancelAsync(client, 1, BuyerB, requestId);

        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
    }

    // AC-1.2.6
    [Fact]
    public async Task A_refused_cancel_does_not_use_up_the_request_id()
    {
        await using var app = AppFor("cancel_request_id");
        using var client = app.CreateClient();
        await PlaceOrder1Async(app, client);
        var requestId = Guid.NewGuid();
        using (var other = await CancelAsync(client, 1, BuyerB, requestId))
        {
            Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        }

        using var own = await CancelAsync(client, 1, BuyerA, requestId);

        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal("Cancelled", await StatusOfOrder1Async(client));
    }

    // AC-1.2.7: the cancel of buyer B is sent and answered while the cancel of buyer A is about to save.
    [Fact]
    public async Task Another_buyer_who_cancels_at_the_same_time_changes_nothing()
    {
        await using var app = AppFor("cancel_same_time");
        var pause = new PauseBeforeCancelIsSaved();
        await using var paused = app.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.ConfigureDbContext<OrderingContext>(options => options.AddInterceptors(pause))));
        using var client = paused.CreateClient();
        await PlaceOrder1Async(app, client);
        await PayOrder1Async(app, paused);

        var own = CancelAsync(client, 1, BuyerA);
        await pause.Reached.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        using var otherResponse = await CancelAsync(client, 1, BuyerB);
        Assert.False(own.IsCompleted, "The cancel of buyer A was not held until buyer B had an answer.");
        pause.Continue();
        using var ownResponse = await own;

        Assert.Equal(HttpStatusCode.NotFound, otherResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ownResponse.StatusCode);
        Assert.Equal("Cancelled", await StatusOfOrder1Async(client));
        Assert.Single(app.Events.TakePublished().OfType<OrderRefundRequestedIntegrationEvent>());
    }

    // AC-1.2.8
    [Fact]
    public async Task An_order_is_not_cancelled_when_its_buyer_cannot_be_looked_up()
    {
        await using var app = AppFor("cancel_lookup_fails");
        var failure = new FailNextBuyerLookup();
        await using var failing = app.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.ConfigureDbContext<OrderingContext>(options => options.AddInterceptors(failure))));
        using var client = failing.CreateClient();
        await PlaceOrder1Async(app, client);
        await PayOrder1Async(app, failing);

        failure.Arm();
        using var response = await CancelAsync(client, 1, BuyerA);

        // The lookup before the cancel, not the later one of the handler that publishes the cancellation.
        Assert.StartsWith("SELECT EXISTS", failure.FailedQuery);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("Paid", await StatusOfOrder1Async(client));
        Assert.Empty(app.Events.TakePublished());
    }

    // AC-1.2.9
    [Fact]
    public async Task A_token_without_a_user_cancels_no_order()
    {
        await using var app = AppFor("cancel_no_user");
        using var client = app.CreateClient();
        await PlaceOrder1Async(app, client);
        var withoutBuyer = await InDatabaseAsync(app, async context =>
        {
            var order = new Order("nobody", "nobody", new Address("Neude 2", "Utrecht", "Utrecht", "NL", "3512 AE"), "pm_test_123");
            context.Orders.Add(order);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
            return order.Id;
        });

        using var response = await CancelAsync(client, 1, OrderingApp.NoUser);
        using var responseWithoutBuyer = await CancelAsync(client, withoutBuyer, OrderingApp.NoUser);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, responseWithoutBuyer.StatusCode);
        var statuses = await InDatabaseAsync(app, context =>
            context.Orders.Select(o => o.OrderStatus).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal([OrderStatus.Submitted, OrderStatus.Submitted], statuses);
    }

    // The confirmed assumption that the role gives no right to cancel.
    [Fact]
    public async Task An_order_manager_cannot_cancel_the_order_of_a_buyer()
    {
        await using var app = AppFor("cancel_manager");
        using var client = app.CreateClient();
        await PlaceOrder1Async(app, client);

        using var response = await CancelAsync(client, 1, OrderingApp.OrderManager);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Submitted", await StatusOfOrder1Async(client));
    }

    // AC-1.3.1
    [Theory]
    [InlineData(BuyerA)]
    [InlineData(BuyerB)]
    public async Task A_buyer_cannot_ship_an_order(string buyer)
    {
        await using var app = AppFor("ship_buyer_" + (buyer == BuyerA ? "a" : "b"));
        using var client = app.CreateClient();
        await PlaceOrder1Async(app, client);
        await PayOrder1Async(app, app);

        using var response = await ShipAsync(client, 1, buyer);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("Paid", await StatusOfOrder1Async(client));
        Assert.Empty(app.Events.TakePublished());
    }

    // AC-1.3.2 and AC-1.3.5
    [Fact]
    public async Task An_order_manager_ships_a_paid_order_also_after_a_refusal_with_the_same_request_id()
    {
        await using var app = AppFor("ship_manager");
        using var client = app.CreateClient();
        await PlaceOrder1Async(app, client);
        await PayOrder1Async(app, app);
        var requestId = Guid.NewGuid();
        using (var refused = await ShipAsync(client, 1, BuyerA, requestId))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using var response = await ShipAsync(client, 1, OrderingApp.OrderManager, requestId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Shipped", await StatusOfOrder1Async(client));
        Assert.Single(app.Events.TakePublished().OfType<OrderStatusChangedToShippedIntegrationEvent>());
    }

    // AC-1.3.3
    [Fact]
    public async Task Only_an_order_manager_learns_that_an_order_to_ship_does_not_exist()
    {
        await using var app = AppFor("ship_unknown");
        using var client = app.CreateClient();

        using var buyer = await ShipAsync(client, 999999, BuyerA);
        using var manager = await ShipAsync(client, 999999, OrderingApp.OrderManager);

        Assert.Equal(HttpStatusCode.Forbidden, buyer.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, manager.StatusCode);
        Assert.Equal("Ship order failed to process.", await DetailAsync(manager));
    }

    // AC-1.3.4: through the real token validation of the service; only the signing key is replaced.
    [Fact]
    public async Task The_role_comes_from_the_access_token()
    {
        await using var app = AppFor("ship_token");
        var key = new SymmetricSecurityKey(Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray());
        await using var withKey = app.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(new OpenIdConnectConfiguration());
                options.TokenValidationParameters.IssuerSigningKey = key;
            })));
        using var client = withKey.CreateClient();
        await PlaceOrder1Async(app, client);
        await PayOrder1Async(app, withKey);

        using var withoutRole = await ShipWithTokenAsync(client, Token(key, role: null));
        using var withRole = await ShipWithTokenAsync(client, Token(key, "order-manager"));

        Assert.Equal(HttpStatusCode.Forbidden, withoutRole.StatusCode);
        Assert.Equal(HttpStatusCode.OK, withRole.StatusCode);
        Assert.Equal("Shipped", await StatusOfOrder1Async(client));
    }

    private static string Token(SecurityKey key, string? role)
    {
        var claims = new Dictionary<string, object> { ["sub"] = "warehouse-1" };
        if (role is not null)
        {
            claims["role"] = role;
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "http://localhost:1",
            Audience = "orders",
            Claims = claims,
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
        });
    }

    // Holds a cancel just before it saves, until the test lets it continue.
    private sealed class PauseBeforeCancelIsSaved : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _continue = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reached => _reached.Task;

        public void Continue() => _continue.TrySetResult();

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var cancelling = eventData.Context?.ChangeTracker.Entries<Order>()
                .Any(e => e.State == EntityState.Modified && e.Entity.OrderStatus == OrderStatus.Cancelled) ?? false;
            if (cancelling)
            {
                _reached.TrySetResult();
                // The limit only matters when the other cancel waits for this one: then this one completes first, which the
                // test refuses.
                await Task.WhenAny(_continue.Task, Task.Delay(TimeSpan.FromSeconds(10), cancellationToken));
            }

            return result;
        }
    }

    // Once armed, fails the first query that reads the buyers table.
    private sealed class FailNextBuyerLookup : DbCommandInterceptor
    {
        private int _armed;

        public string? FailedQuery { get; private set; }

        public void Arm() => _armed = 1;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("buyers", StringComparison.Ordinal) && Interlocked.Exchange(ref _armed, 0) == 1)
            {
                FailedQuery = command.CommandText;
                throw new InvalidOperationException("The buyer cannot be looked up.");
            }

            return ValueTask.FromResult(result);
        }
    }

    private OrderingApp AppFor(string test) => new($"{postgres.ConnectionString};Database=oa_{test}");

    private static async Task<T> InDatabaseAsync<T>(WebApplicationFactory<Program> factory, Func<OrderingContext, Task<T>> read)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<OrderingContext>());
    }

    private static async Task PlaceOrder1Async(OrderingApp app, HttpClient client)
    {
        using var response = await PlaceAsync(client, NewOrder(BuyerA));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        app.Events.TakePublished();
    }

    // Moves order 1 to Paid, as the grace period, Catalog and PaymentProcessor would.
    private static async Task PayOrder1Async(OrderingApp app, WebApplicationFactory<Program> factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        foreach (var @event in new IntegrationEvent[]
        {
            new GracePeriodConfirmedIntegrationEvent(1),
            new OrderStockConfirmedIntegrationEvent(1),
            new OrderPaymentSucceededIntegrationEvent(1),
        })
        {
            foreach (var handler in scope.ServiceProvider.GetKeyedServices<IIntegrationEventHandler>(@event.GetType()))
            {
                await handler.Handle(@event);
            }
        }

        app.Events.TakePublished();
    }

    private static Task<HttpResponseMessage> PlaceAsync(HttpClient client, JsonObject order, string userId = BuyerA, Guid? requestId = null) =>
        SendAsync(client, HttpMethod.Post, "/api/orders", order, userId, requestId);

    private static Task<HttpResponseMessage> CancelAsync(HttpClient client, int orderNumber, string userId, Guid? requestId = null) =>
        SendAsync(client, HttpMethod.Put, "/api/orders/cancel", new CancelOrderCommand(orderNumber), userId, requestId);

    private static Task<HttpResponseMessage> ShipAsync(HttpClient client, int orderNumber, string userId, Guid? requestId = null) =>
        SendAsync(client, HttpMethod.Put, "/api/orders/ship", new ShipOrderCommand(orderNumber), userId, requestId);

    private static Task<HttpResponseMessage> ShipWithTokenAsync(HttpClient client, string token) =>
        SendAsync(client, HttpMethod.Put, "/api/orders/ship", new ShipOrderCommand(1), BuyerA, token: token);

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpMethod method, string path, object? body, string userId, Guid? requestId = null, string? token = null)
    {
        using var request = new HttpRequestMessage(method, path + "?api-version=1.0");
        request.Headers.Add(OrderingApp.UserHeader, userId);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: Json);
            request.Headers.Add("x-requestid", (requestId ?? Guid.NewGuid()).ToString());
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<int> OrderCountAsync(HttpClient client, string userId)
    {
        using var response = await SendAsync(client, HttpMethod.Get, "/api/orders", null, userId);
        return (await response.Content.ReadFromJsonAsync<JsonArray>(TestContext.Current.CancellationToken))!.Count;
    }

    private static async Task<string?> StatusOfOrder1Async(HttpClient client)
    {
        using var response = await SendAsync(client, HttpMethod.Get, "/api/orders/1", null, BuyerA);
        return (await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.Current.CancellationToken))!["status"]!.GetValue<string>();
    }

    private static async Task<string?> DetailAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.Current.CancellationToken))!["detail"]!.GetValue<string>();

    private static JsonObject NewOrder(string? userId) => new()
    {
        ["userId"] = userId,
        ["userName"] = "alice",
        ["city"] = "Utrecht",
        ["street"] = "Oudegracht 1",
        ["state"] = "Utrecht",
        ["country"] = "NL",
        ["zipCode"] = "3511 AA",
        ["paymentToken"] = "pm_test_123",
        ["buyer"] = "alice",
        ["items"] = new JsonArray(new JsonObject
        {
            ["id"] = "b1",
            ["productId"] = 12,
            ["productName"] = "Mug",
            ["unitPrice"] = 8.50m,
            ["oldUnitPrice"] = 8.50m,
            ["quantity"] = 2,
            ["pictureUrl"] = "12.webp",
        }),
    };
}
