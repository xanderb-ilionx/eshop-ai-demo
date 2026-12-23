namespace eShop.Ordering.FunctionalTests;

class AutoAuthorizeMiddleware
{
    public const string IDENTITY_ID = "9e3163b9-1ae6-4652-9dc6-7898ab7b7a00";

    // Lets a test act as another signed-in buyer; without the header every request is the default buyer.
    public const string USER_HEADER = "x-test-user";

    // The user that has the role order-manager; no other user has a role.
    public const string ORDER_MANAGER_ID = "order-manager-1";

    private readonly RequestDelegate _next;

    public AutoAuthorizeMiddleware(RequestDelegate rd)
    {
        _next = rd;
    }

    public async Task Invoke(HttpContext httpContext)
    {
        var identity = new ClaimsIdentity("cookies");
        var userId = httpContext.Request.Headers.TryGetValue(USER_HEADER, out var user) && !string.IsNullOrEmpty(user)
            ? user.ToString()
            : IDENTITY_ID;

        identity.AddClaim(new Claim("sub", userId));
        identity.AddClaim(new Claim("unique_name", userId));
        identity.AddClaim(new Claim(ClaimTypes.Name, userId));

        if (userId == ORDER_MANAGER_ID)
        {
            identity.AddClaim(new Claim(ClaimTypes.Role, "order-manager"));
        }

        httpContext.User = new ClaimsPrincipal(identity);

        await _next.Invoke(httpContext);
    }
}
