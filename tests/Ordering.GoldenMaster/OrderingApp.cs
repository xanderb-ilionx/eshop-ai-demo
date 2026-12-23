using System.Security.Claims;
using eShop.EventBus.Abstractions;
using eShop.EventBus.Events;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace eShop.Ordering.GoldenMaster;

// The Ordering API in-process, with its own database, a recording event bus instead of RabbitMQ, and a fixed
// signed-in user. Stock (Catalog), payment (PaymentProcessor) and the grace period (OrderProcessor) are played by
// the test: it delivers their integration events to Ordering's handlers, as the broker would.
public sealed class OrderingApp(string connectionString) : WebApplicationFactory<Program>
{
    public const string UserId = "9e3163b9-1ae6-4652-9dc6-7898ab7b7a00";

    // A request with this header is signed in as that user instead of UserId.
    public const string UserHeader = "x-test-user";

    // The user that has the role order-manager; no other user has a role.
    public const string OrderManager = "order-manager-1";

    // Signed in, but with a token that names no user: it has no sub claim.
    public const string NoUser = "no-user";

    public RecordingEventBus Events { get; } = new();

    protected override IHost CreateHost(IHostBuilder builder)
    {
        builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:orderingdb"] = connectionString,
            ["ConnectionStrings:eventbus"] = "amqp://localhost:1",
            ["Identity:Url"] = "http://localhost:1",
        }));
        builder.ConfigureServices(services =>
        {
            // RabbitMQEventBus is both the IEventBus and a hosted service that connects on start: replace both.
            services.RemoveAll<IEventBus>();
            services.AddSingleton<IEventBus>(Events);
            var rabbit = services.Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationFactory is not null
                && (d.ImplementationFactory.Method.DeclaringType?.FullName ?? "").Contains("RabbitMq", StringComparison.Ordinal)).ToList();
            foreach (var descriptor in rabbit)
            {
                services.Remove(descriptor);
            }

            services.RemoveAll<eShop.IntegrationEventLogEF.Services.IIntegrationEventLogService>();
            services.AddTransient<eShop.IntegrationEventLogEF.Services.IIntegrationEventLogService, EventLogForTests>();
            services.AddSingleton<IStartupFilter, SignedInUser>();
        });
        return base.CreateHost(builder);
    }

    // Delivers an integration event to Ordering's subscribed handlers, as the event bus would.
    public async Task DeliverAsync<TEvent>(TEvent @event) where TEvent : IntegrationEvent
    {
        await using var scope = Services.CreateAsyncScope();
        var handlers = scope.ServiceProvider.GetKeyedServices<IIntegrationEventHandler>(typeof(TEvent)).ToList();
        if (handlers.Count == 0)
        {
            throw new InvalidOperationException($"Ordering does not subscribe to {typeof(TEvent).Name}.");
        }

        foreach (var handler in handlers)
        {
            await handler.Handle(@event);
        }
    }

    private sealed class SignedInUser : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                var identity = new ClaimsIdentity("golden-master");
                var userId = context.Request.Headers.TryGetValue(UserHeader, out var user) && !string.IsNullOrEmpty(user)
                    ? user.ToString()
                    : UserId;
                if (userId != NoUser)
                {
                    identity.AddClaim(new Claim("sub", userId));
                }

                if (userId == OrderManager)
                {
                    identity.AddClaim(new Claim(ClaimTypes.Role, "order-manager"));
                }

                identity.AddClaim(new Claim("unique_name", userId));
                identity.AddClaim(new Claim(ClaimTypes.Name, userId));
                context.User = new ClaimsPrincipal(identity);
                await nextMiddleware(context);
            });
            next(app);
        };
    }
}
