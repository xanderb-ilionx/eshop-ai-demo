using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using eShop.EventBus.Events;
using eShop.IntegrationEventLogEF;
using eShop.Ordering.API.Application.Commands;
using eShop.Ordering.API.Application.IntegrationEvents.Events;
using eShop.Ordering.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace eShop.Ordering.GoldenMaster;

// The delivery instruction of an order, through the running Ordering API: what is stored and returned, what is
// refused, and that the instruction reaches neither the logs nor any integration event.
[Collection(PostgresCollection.Name)]
public sealed class DeliveryInstructionTests(PostgresFixture postgres)
{
    private const string Secret = "Key is under the mat";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task An_order_placed_with_an_instruction_returns_it_in_the_details()
    {
        await using var app = AppFor("di_placed_with_instruction");
        using var client = app.CreateClient();

        using var response = await PostOrderAsync(client, "Leave it with the neighbours at number 12", Guid.NewGuid());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var order = await GetOrderAsync(client, 1);
        Assert.Equal("Leave it with the neighbours at number 12", order["deliveryInstruction"]?.GetValue<string>());
        Assert.Equal(8.5m, order["total"]!.GetValue<decimal>());
    }

    [Fact]
    public async Task An_instruction_of_200_characters_is_stored_whole()
    {
        await using var app = AppFor("di_200_characters");
        using var client = app.CreateClient();
        var instruction = new string('a', 199) + "z";

        using var response = await PostOrderAsync(client, instruction, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var order = await GetOrderAsync(client, 1);
        Assert.Equal(instruction, order["deliveryInstruction"]?.GetValue<string>());
    }

    [Fact]
    public async Task An_instruction_of_201_characters_is_refused_and_creates_nothing()
    {
        await using var app = AppFor("di_201_characters");
        using var client = app.CreateClient();

        using var response = await PostOrderAsync(client, new string('a', 201), Guid.NewGuid());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetOrdersAsync(client));
        Assert.Empty(app.Events.TakePublished());
        Assert.Empty(await SavedEventsAsync(app));
    }

    [Fact]
    public async Task A_refused_order_sent_again_with_the_same_request_id_is_refused_again()
    {
        await using var app = AppFor("di_refused_sent_again");
        using var client = app.CreateClient();
        var requestId = Guid.NewGuid();

        using (var first = await PostOrderAsync(client, new string('a', 201), requestId))
        {
            Assert.Equal(HttpStatusCode.BadRequest, first.StatusCode);
        }

        using (var second = await PostOrderAsync(client, new string('a', 201), requestId))
        {
            Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        }

        Assert.Empty(await GetOrdersAsync(client));
        Assert.Empty(app.Events.TakePublished());
    }

    [Fact]
    public async Task A_refused_instruction_does_not_reach_the_logs()
    {
        var logs = new LogRecorder();
        await using var app = AppFor("di_refused_not_logged");
        await using var logged = WithLogs(app, logs);
        using var client = logged.CreateClient();

        using var response = await PostOrderAsync(client, Secret + new string('!', 201 - Secret.Length), Guid.NewGuid());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        // The recorder did see the refused command, so a leak would have shown up.
        Assert.Contains(logs.Lines, line => line.Contains("Validation errors", StringComparison.Ordinal));
        Assert.Empty(logs.Lines.Where(line => line.Contains(Secret, StringComparison.Ordinal)).Select(LeakSite));
    }

    [Fact]
    public async Task Whitespace_around_the_instruction_is_removed_before_it_is_counted()
    {
        await using var app = AppFor("di_whitespace_around");
        using var client = app.CreateClient();

        using var response = await PostOrderAsync(client, "  Ring twice  " + new string(' ', 195), Guid.NewGuid());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var order = await GetOrderAsync(client, 1);
        Assert.Equal("Ring twice", order["deliveryInstruction"]?.GetValue<string>());
    }

    [Fact]
    public async Task An_order_without_an_instruction_returns_null()
    {
        await using var app = AppFor("di_without_instruction");
        using var client = app.CreateClient();

        using var response = await PostOrderAsync(client, null, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var order = await GetOrderAsync(client, 1);
        Assert.True(order.ContainsKey("deliveryInstruction"));
        Assert.Null(order["deliveryInstruction"]);
    }

    [Fact]
    public async Task An_instruction_of_only_spaces_counts_as_none()
    {
        await using var app = AppFor("di_only_spaces");
        using var client = app.CreateClient();

        using var response = await PostOrderAsync(client, "   ", Guid.NewGuid());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var order = await GetOrderAsync(client, 1);
        Assert.True(order.ContainsKey("deliveryInstruction"));
        Assert.Null(order["deliveryInstruction"]);
    }

    [Fact]
    public async Task An_order_stored_before_the_migration_keeps_no_instruction()
    {
        var connectionString = $"{postgres.ConnectionString};Database=di_stored_before_migration";
        var options = new DbContextOptionsBuilder<OrderingContext>().UseNpgsql(connectionString).Options;
        await using (var context = new OrderingContext(options))
        {
            var migrations = context.Database.GetMigrations().ToList();
            var previous = migrations[migrations.IndexOf(migrations.Single(m => m.EndsWith("_AddOrderDeliveryInstruction", StringComparison.Ordinal))) - 1];
            await context.GetService<IMigrator>().MigrateAsync(previous, TestContext.Current.CancellationToken);
            await context.Database.ExecuteSqlRawAsync("""
                INSERT INTO ordering.buyers ("Id", "IdentityGuid", "Name") VALUES (7, 'earlier-buyer', 'bob');
                INSERT INTO ordering.orders ("Id", "Address_Street", "Address_City", "Address_State", "Address_Country", "Address_ZipCode",
                    "OrderStatus", "Description", "BuyerId", "OrderDate")
                VALUES (70, 'Neude 2', 'Utrecht', 'Utrecht', 'NL', '3512 AE', 'Shipped', 'The order was shipped.', 7, '2025-03-01T10:00:00Z');
                """, TestContext.Current.CancellationToken);
        }

        // Starting the service applies the new migration.
        await using var app = new OrderingApp(connectionString);
        using var client = app.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/orders/70?api-version=1.0");
        request.Headers.Add(OrderingApp.UserHeader, "earlier-buyer");
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var order = (await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.Current.CancellationToken))!;
        Assert.True(order.ContainsKey("deliveryInstruction"));
        Assert.Null(order["deliveryInstruction"]);
        Assert.Equal("Shipped", order["status"]!.GetValue<string>());
        Assert.Equal("The order was shipped.", order["description"]!.GetValue<string>());
        Assert.Equal("Neude 2", order["street"]!.GetValue<string>());

        await using var after = new OrderingContext(options);
        Assert.Empty(await after.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, await after.Orders.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Rolling_back_the_migration_refuses_while_an_instruction_is_stored()
    {
        var connectionString = $"{postgres.ConnectionString};Database=di_rollback_with_instruction";
        var options = new DbContextOptionsBuilder<OrderingContext>().UseNpgsql(connectionString).Options;
        await using var context = new OrderingContext(options);
        await context.Database.MigrateAsync(TestContext.Current.CancellationToken);
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO ordering.buyers ("Id", "IdentityGuid", "Name") VALUES (8, 'rollback-buyer', 'carol');
            INSERT INTO ordering.orders ("Id", "Address_Street", "Address_City", "Address_State", "Address_Country", "Address_ZipCode",
                "OrderStatus", "Description", "BuyerId", "OrderDate", "DeliveryInstruction")
            VALUES (80, 'Neude 2', 'Utrecht', 'Utrecht', 'NL', '3512 AE', 'Submitted', 'Submitted', 8, '2025-03-01T10:00:00Z', 'Key is under the mat');
            """, TestContext.Current.CancellationToken);
        var migrations = context.Database.GetMigrations().ToList();
        var previous = migrations[migrations.IndexOf(migrations.Single(m => m.EndsWith("_AddOrderDeliveryInstruction", StringComparison.Ordinal))) - 1];

        var refused = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => context.GetService<IMigrator>().MigrateAsync(previous, TestContext.Current.CancellationToken));
        Assert.Equal("P0001", refused.SqlState);
        Assert.Contains("Rollback refused", refused.MessageText, StringComparison.Ordinal);

        await using var after = new OrderingContext(options);
        Assert.Empty(await after.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken));
        var stored = await after.Database.SqlQueryRaw<string>("""SELECT "DeliveryInstruction" AS "Value" FROM ordering.orders WHERE "Id" = 80""")
            .SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Key is under the mat", stored);
    }

    [Fact]
    public void The_migration_only_adds_a_nullable_column_of_at_most_200_characters()
    {
        var type = typeof(OrderingContext).Assembly.GetType("Ordering.Infrastructure.Migrations.AddOrderDeliveryInstruction");
        Assert.NotNull(type);
        var migration = (Migration)Activator.CreateInstance(type)!;

        var operation = Assert.IsType<AddColumnOperation>(Assert.Single(migration.UpOperations));
        Assert.Equal("ordering", operation.Schema);
        Assert.Equal("orders", operation.Table);
        Assert.Equal("DeliveryInstruction", operation.Name);
        Assert.True(operation.IsNullable);
        Assert.Equal(200, operation.MaxLength);
        Assert.Null(operation.DefaultValue);
        Assert.Null(operation.DefaultValueSql);
    }

    [Fact]
    public async Task An_instruction_does_not_reach_the_logs()
    {
        var logs = new LogRecorder();
        await using var app = AppFor("di_not_logged");
        await using var logged = WithLogs(app, logs);
        using var client = logged.CreateClient();

        await PlaceAndShipAsync(logged, client, Secret);

        // The recorder saw the order being created and the destructured events, so a leak would have shown up.
        Assert.Contains(logs.Lines, line => line.Contains("CreateOrderCommand", StringComparison.Ordinal));
        Assert.Contains(logs.Lines, line => line.Contains("\"buyerName\":\"alice\"", StringComparison.Ordinal));
        Assert.Empty(logs.Lines.Where(line => line.Contains(Secret, StringComparison.Ordinal)).Select(LeakSite));
    }

    [Fact]
    public async Task An_instruction_is_in_no_integration_event_of_the_order()
    {
        await using var app = AppFor("di_not_in_events");
        using var client = app.CreateClient();

        var published = await PlaceAndShipAsync(app, client, Secret);

        Assert.Contains(published, e => e is OrderStartedIntegrationEvent);
        Assert.Contains(published, e => e is OrderStatusChangedToSubmittedIntegrationEvent);
        Assert.Contains(published, e => e is OrderStatusChangedToShippedIntegrationEvent);
        var serialized = published.Select(e => JsonSerializer.Serialize(e, e.GetType(), Json)).ToList();
        // The serialized events carry order data, so a leaked instruction would have shown up.
        Assert.Contains(serialized, e => e.Contains("\"buyerName\":\"alice\"", StringComparison.Ordinal));
        Assert.DoesNotContain(serialized, e => e.Contains(Secret, StringComparison.Ordinal));
        var saved = await SavedEventsAsync(app);
        Assert.Equal(published.Count, saved.Count);
        Assert.DoesNotContain(saved, e => e.Content.Contains(Secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_same_order_sent_twice_with_one_request_id_is_stored_once()
    {
        await using var app = AppFor("di_sent_twice");
        using var client = app.CreateClient();
        var requestId = Guid.NewGuid();

        using (var first = await PostOrderAsync(client, "Leave it with the neighbours at number 12", requestId))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        using (var second = await PostOrderAsync(client, "Leave it with the neighbours at number 12", requestId))
        {
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        }

        var orders = await GetOrdersAsync(client);
        var summary = Assert.Single(orders);
        var order = await GetOrderAsync(client, summary!["orderNumber"]!.GetValue<int>());
        Assert.Equal("Leave it with the neighbours at number 12", order["deliveryInstruction"]?.GetValue<string>());
    }

    // The start of a log line that contains the instruction: its level, category and message, enough to find the call.
    private static string LeakSite(string line) => line[..Math.Min(line.Length, 160)];

    private OrderingApp AppFor(string database) => new($"{postgres.ConnectionString};Database={database}");

    private static WebApplicationFactory<Program> WithLogs(OrderingApp app, LogRecorder logs) =>
        app.WithWebHostBuilder(builder => builder.ConfigureLogging(logging =>
        {
            logging.AddProvider(logs);
            logging.AddFilter<LogRecorder>(null, LogLevel.Trace);
        }));

    // Places the order with the instruction and takes it through grace period, stock, payment and shipping, reading
    // the details on the way; returns every integration event published for it.
    private static async Task<List<IntegrationEvent>> PlaceAndShipAsync(WebApplicationFactory<Program> factory, HttpClient client, string instruction)
    {
        var events = factory.Services.GetRequiredService<eShop.EventBus.Abstractions.IEventBus>() as RecordingEventBus
            ?? throw new InvalidOperationException("The event bus is not the recording one.");
        using (var placed = await PostOrderAsync(client, instruction, Guid.NewGuid()))
        {
            Assert.Equal(HttpStatusCode.OK, placed.StatusCode);
        }

        Assert.Equal(instruction, (await GetOrderAsync(client, 1))["deliveryInstruction"]?.GetValue<string>());

        await using (var scope = factory.Services.CreateAsyncScope())
        {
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
        }

        using (var shipped = await SendAsync(client, HttpMethod.Put, "/api/orders/ship", new ShipOrderCommand(1), Guid.NewGuid()))
        {
            Assert.Equal(HttpStatusCode.OK, shipped.StatusCode);
        }

        await GetOrderAsync(client, 1);
        return events.TakePublished().ToList();
    }

    private static Task<HttpResponseMessage> PostOrderAsync(HttpClient client, string? instruction, Guid requestId) =>
        SendAsync(client, HttpMethod.Post, "/api/orders", new JsonObject
        {
            ["userId"] = OrderingApp.UserId,
            ["userName"] = "alice",
            ["city"] = "Utrecht",
            ["street"] = "Oudegracht 1",
            ["state"] = "Utrecht",
            ["country"] = "NL",
            ["zipCode"] = "3511 AA",
            ["paymentToken"] = "pm_test_123",
            ["buyer"] = "alice",
            ["deliveryInstruction"] = instruction,
            ["items"] = new JsonArray(new JsonObject
            {
                ["id"] = "b1",
                ["productId"] = 12,
                ["productName"] = "Mug",
                ["unitPrice"] = 8.50m,
                ["oldUnitPrice"] = 8.50m,
                ["quantity"] = 1,
                ["pictureUrl"] = "12.webp",
            }),
        }, requestId);

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object body, Guid requestId)
    {
        using var request = new HttpRequestMessage(method, path + "?api-version=1.0")
        {
            Content = JsonContent.Create(body, body.GetType(), options: Json),
        };
        request.Headers.Add("x-requestid", requestId.ToString());
        if (body is ShipOrderCommand)
        {
            request.Headers.Add(OrderingApp.UserHeader, OrderingApp.OrderManager);
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<JsonObject> GetOrderAsync(HttpClient client, int orderNumber)
    {
        using var response = await client.GetAsync($"/api/orders/{orderNumber}?api-version=1.0", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.Current.CancellationToken))!;
    }

    private static async Task<JsonArray> GetOrdersAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonArray>("/api/orders?api-version=1.0", TestContext.Current.CancellationToken))!;

    private static async Task<List<IntegrationEventLogEntry>> SavedEventsAsync(WebApplicationFactory<Program> factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<OrderingContext>();
        return await context.Set<IntegrationEventLogEntry>().AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    }

    // Keeps every log line the service writes, from every category and level. A value logged as {@Name} is written
    // as JSON, as a structured logging sink destructures it; any other value as its text; scopes and exceptions too.
    private sealed class LogRecorder : ILoggerProvider
    {
        private static readonly JsonSerializerOptions Destructure = new(JsonSerializerDefaults.Web)
        {
            ReferenceHandler = ReferenceHandler.IgnoreCycles,
        };

        private readonly ConcurrentQueue<string> _lines = new();

        public IReadOnlyCollection<string> Lines => _lines.ToArray();

        public ILogger CreateLogger(string categoryName) => new Recorder(this, categoryName);

        public void Dispose()
        {
        }

        private static string Render(object? state)
        {
            if (state is not IEnumerable<KeyValuePair<string, object?>> values)
            {
                return state?.ToString() ?? "";
            }

            return string.Join(" | ", values.Select(value => $"{value.Key}={Value(value.Key, value.Value)}"));
        }

        private static string Value(string key, object? value)
        {
            if (value is null || !key.StartsWith('@'))
            {
                return value?.ToString() ?? "";
            }

            try
            {
                return JsonSerializer.Serialize(value, value.GetType(), Destructure);
            }
            catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException)
            {
                return value.ToString() ?? "";
            }
        }

        private sealed class Recorder(LogRecorder owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            {
                owner._lines.Enqueue($"{category} scope: {Render(state)}");
                return null;
            }

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                owner._lines.Enqueue($"{logLevel} {category}: {formatter(state, exception)} | {Render(state)} | {exception}");
            }
        }
    }
}
