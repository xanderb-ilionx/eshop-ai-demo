using eShop.Identity.API.Data;
using eShop.Identity.API.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;

namespace eShop.Identity.FunctionalTests;

// Who gets the role order-manager, and in which token (openspec change issue-order-manager-role).
public sealed class OrderManagerRoleTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string OrderManager = "ordermanager";
    private const string Role = "order-manager";

    // AC-1.1.1
    [Fact]
    public async Task The_order_manager_has_the_role_in_a_token_for_orders()
    {
        await using var app = new IdentityApp(postgres.NewDatabase());

        var tokens = await app.SignInAsync(OrderManager, "openid profile orders basket");

        Assert.Equal([Role], RolesIn(tokens.Access));
        Assert.Empty(RolesIn(tokens.Id));
    }

    // AC-1.1.2
    [Theory]
    [InlineData("alice")]
    [InlineData("bob")]
    public async Task A_customer_has_no_role(string userName)
    {
        await using var app = new IdentityApp(postgres.NewDatabase());

        var tokens = await app.SignInAsync(userName, "openid profile orders");

        Assert.Contains("orders", tokens.Access.Claims.Where(c => c.Type == "scope").Select(c => c.Value));
        Assert.Empty(RolesIn(tokens.Access));
    }

    // AC-1.1.3
    [Fact]
    public async Task A_token_that_is_not_for_orders_has_no_role()
    {
        await using var app = new IdentityApp(postgres.NewDatabase());

        var tokens = await app.SignInAsync(OrderManager, "openid profile basket");

        Assert.Empty(RolesIn(tokens.Access));
    }

    // AC-1.1.6
    [Fact]
    public async Task The_seed_adds_the_role_once_to_a_database_that_has_alice_and_bob()
    {
        var database = postgres.NewDatabase();
        string[] customersBefore;
        await using (var app = new IdentityApp(database))
        {
            // Back to the state before this change: alice and bob, no order manager and no role.
            await using var scope = app.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await context.Users.Where(u => u.UserName == OrderManager).ExecuteDeleteAsync(TestContext.Current.CancellationToken);
            await context.Roles.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
            Assert.Empty(await context.UserRoles.ToListAsync(TestContext.Current.CancellationToken));
            customersBefore = await CustomersAsync(context);
            Assert.Equal(2, customersBefore.Length);
        }

        for (var start = 1; start <= 2; start++)
        {
            await using var app = new IdentityApp(database);
            await using var scope = app.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

            Assert.Equal([Role], await context.Roles.Select(r => r.Name).ToListAsync(TestContext.Current.CancellationToken));
            Assert.Equal([OrderManager], (await users.GetUsersInRoleAsync(Role)).Select(u => u.UserName));
            Assert.Equal(customersBefore, await CustomersAsync(context));
        }
    }

    private static string[] RolesIn(JsonWebToken token) => [.. token.Claims.Where(c => c.Type == "role").Select(c => c.Value)];

    // The stamps change with every update of a user, so they show that the seed did not touch them.
    private static async Task<string[]> CustomersAsync(ApplicationDbContext context) =>
        [.. (await context.Users.AsNoTracking().Where(u => u.UserName != OrderManager).OrderBy(u => u.UserName).ToListAsync())
            .Select(u => $"{u.UserName} {u.Id} {u.PasswordHash} {u.SecurityStamp} {u.ConcurrencyStamp}")];
}
