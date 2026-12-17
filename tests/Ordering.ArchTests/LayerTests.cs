using System.Reflection;
using eShop.EventBus.Abstractions;
using eShop.Ordering.API.Application.IntegrationEvents;
using eShop.Ordering.Domain.AggregatesModel.OrderAggregate;
using eShop.Ordering.Infrastructure;
using NetArchTest.Rules;
using Xunit;

namespace eShop.Ordering.ArchTests;

// The layer and messaging rules of Ordering (see AGENTS.md). A failure lists the types that break the rule.
public sealed class LayerTests
{
    private static readonly Assembly Domain = typeof(Order).Assembly;
    private static readonly Assembly Infrastructure = typeof(OrderingContext).Assembly;
    private static readonly Assembly Api = typeof(OrderingIntegrationEventService).Assembly;

    [Fact]
    public void Domain_depends_on_no_other_layer_or_framework()
    {
        var result = Types.InAssembly(Domain).ShouldNot().HaveDependencyOnAny(
            "eShop.Ordering.Infrastructure", "eShop.Ordering.API", "eShop.EventBus", "eShop.IntegrationEventLogEF",
            "Microsoft.EntityFrameworkCore", "Npgsql", "Microsoft.AspNetCore").GetResult();

        AssertSuccessful(result, "Ordering.Domain must not reference infrastructure, the API, messaging or EF Core");
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_the_api()
    {
        var result = Types.InAssembly(Infrastructure).ShouldNot().HaveDependencyOnAny(
            "eShop.Ordering.API", "Microsoft.AspNetCore").GetResult();

        AssertSuccessful(result, "Ordering.Infrastructure must not reference the API layer or ASP.NET Core");
    }

    [Fact]
    public void Only_the_integration_event_service_publishes_to_the_event_bus()
    {
        // Integration events go through the event log (outbox) in the same transaction; nothing else talks to the bus.
        var result = Types.InAssembly(Api)
            .That().DoNotHaveName(nameof(OrderingIntegrationEventService), "Extensions")
            .ShouldNot().HaveDependencyOn(typeof(IEventBus).FullName!).GetResult();

        AssertSuccessful(result, "publish integration events through IOrderingIntegrationEventService, not IEventBus");
    }

    [Fact]
    public void Integration_event_handlers_live_together_and_say_what_they_are()
    {
        var result = Types.InAssembly(Api)
            .That().ImplementInterface(typeof(IIntegrationEventHandler<>)).And().AreClasses()
            .Should().ResideInNamespace("eShop.Ordering.API.Application.IntegrationEvents.EventHandling")
            .And().HaveNameEndingWith("IntegrationEventHandler").GetResult();

        AssertSuccessful(result, "integration event handlers belong in Application/IntegrationEvents/EventHandling");
    }

    private static void AssertSuccessful(NetArchTest.Rules.TestResult result, string rule)
    {
        var offenders = result.FailingTypeNames ?? [];
        Assert.True(result.IsSuccessful, $"{rule}. Offending types: {string.Join(", ", offenders)}");
    }
}
