
namespace eShop.Identity.API;

public class UsersSeed(ILogger<UsersSeed> logger, UserManager<ApplicationUser> userManager, RoleManager<IdentityRole> roleManager) : IDbSeeder<ApplicationDbContext>
{
    // The role that Ordering.API asks for to ship an order (OrdersApi.OrderManagerRole).
    private const string OrderManagerRole = "order-manager";

    public async Task SeedAsync(ApplicationDbContext context)
    {
        var alice = await userManager.FindByNameAsync("alice");

        if (alice == null)
        {
            alice = new ApplicationUser
            {
                UserName = "alice",
                Email = "AliceSmith@email.com",
                EmailConfirmed = true,
                City = "Redmond",
                Country = "U.S.",
                Id = Guid.NewGuid().ToString(),
                LastName = "Smith",
                Name = "Alice",
                PhoneNumber = "1234567890",
                ZipCode = "98052",
                State = "WA",
                Street = "15703 NE 61st Ct"
            };

            var result = await userManager.CreateAsync(alice, "Pass123$");

            if (!result.Succeeded)
            {
                throw new Exception(result.Errors.First().Description);
            }

            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug("alice created");
            }
        }
        else
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug("alice already exists");
            }
        }

        var bob = await userManager.FindByNameAsync("bob");

        if (bob == null)
        {
            bob = new ApplicationUser
            {
                UserName = "bob",
                Email = "BobSmith@email.com",
                EmailConfirmed = true,
                City = "Redmond",
                Country = "U.S.",
                Id = Guid.NewGuid().ToString(),
                LastName = "Smith",
                Name = "Bob",
                PhoneNumber = "1234567890",
                ZipCode = "98052",
                State = "WA",
                Street = "15703 NE 61st Ct"
            };

            var result = await userManager.CreateAsync(bob, "Pass123$");

            if (!result.Succeeded)
            {
                throw new Exception(result.Errors.First().Description);
            }

            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug("bob created");
            }
        }
        else
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug("bob already exists");
            }
        }

        await SeedOrderManagerAsync();
    }

    // Every step checks for itself, so a start that failed halfway is completed by the next one.
    private async Task SeedOrderManagerAsync()
    {
        if (!await roleManager.RoleExistsAsync(OrderManagerRole))
        {
            ThrowIfFailed(await roleManager.CreateAsync(new IdentityRole(OrderManagerRole)));
        }

        var orderManager = await userManager.FindByNameAsync("ordermanager");

        if (orderManager == null)
        {
            orderManager = new ApplicationUser
            {
                UserName = "ordermanager",
                Email = "OrderManager@email.com",
                EmailConfirmed = true,
                City = "Redmond",
                Country = "U.S.",
                Id = Guid.NewGuid().ToString(),
                LastName = "Manager",
                Name = "Order",
                PhoneNumber = "1234567890",
                ZipCode = "98052",
                State = "WA",
                Street = "15703 NE 61st Ct"
            };

            ThrowIfFailed(await userManager.CreateAsync(orderManager, "Pass123$"));
        }

        if (!await userManager.IsInRoleAsync(orderManager, OrderManagerRole))
        {
            ThrowIfFailed(await userManager.AddToRoleAsync(orderManager, OrderManagerRole));
        }
    }

    private static void ThrowIfFailed(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new Exception(result.Errors.First().Description);
        }
    }
}
