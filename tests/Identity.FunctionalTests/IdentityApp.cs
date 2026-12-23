using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using Aspire.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;

namespace eShop.Identity.FunctionalTests;

// One PostgreSQL container for the whole run (through Aspire); every test gets its own database on it.
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly DistributedApplication _app;
    private readonly IResourceBuilder<PostgresServerResource> _postgres;
    private string _connectionString = "";

    public PostgresFixture()
    {
        var options = new DistributedApplicationOptions { AssemblyName = typeof(PostgresFixture).Assembly.FullName, DisableDashboard = true };
        var builder = DistributedApplication.CreateBuilder(options);
        _postgres = builder.AddPostgres("IdentityTestDB");
        _app = builder.Build();
    }

    public string NewDatabase() => $"{_connectionString};Database=identity_{Guid.NewGuid():N}";

    public async ValueTask InitializeAsync()
    {
        await _app.StartAsync();
        _connectionString = await _postgres.Resource.GetConnectionStringAsync() ?? throw new InvalidOperationException("PostgreSQL has no connection string.");
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

// Identity.API in-process. Tokens come from the real login page and the code flow of the client "webapp".
public sealed class IdentityApp(string connectionString) : WebApplicationFactory<Program>
{
    // The password of every seeded demo user (UsersSeed).
    private const string DemoPassword = "Pass123$";
    private const string WebApp = "https://webapp.test";

    protected override IHost CreateHost(IHostBuilder builder)
    {
        builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:identitydb"] = connectionString,
            ["WebAppClient"] = WebApp,
        }));
        return base.CreateHost(builder);
    }

    public async Task<Tokens> SignInAsync(string userName, string scope)
    {
        // https, because the cookies of the login are secure.
        using var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });
        var redirectUri = WebApp + "/signin-oidc";
        var authorize = "/connect/authorize?client_id=webapp&response_type=code"
            + $"&redirect_uri={Uri.EscapeDataString(redirectUri)}&scope={Uri.EscapeDataString(scope)}";

        var loginUrl = await RedirectOfAsync(await client.GetAsync(authorize));
        var page = await client.GetStringAsync(loginUrl);
        var antiforgery = Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        var callback = await RedirectOfAsync(await client.PostAsync(loginUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Username"] = userName,
            ["Password"] = DemoPassword,
            ["ReturnUrl"] = HttpUtility.ParseQueryString(loginUrl.Query)["ReturnUrl"]!,
            ["button"] = "login",
            ["__RequestVerificationToken"] = antiforgery,
        })));
        var signedIn = await RedirectOfAsync(await client.GetAsync(callback));
        var code = HttpUtility.ParseQueryString(signedIn.Query)["code"];
        Assert.False(string.IsNullOrEmpty(code), $"No code in {signedIn}");

        using var response = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = "webapp",
            ["client_secret"] = "secret",
            ["redirect_uri"] = redirectUri,
            ["code"] = code,
        }));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        using var json = JsonDocument.Parse(body);
        return new Tokens(
            new JsonWebToken(json.RootElement.GetProperty("access_token").GetString()),
            new JsonWebToken(json.RootElement.GetProperty("id_token").GetString()));
    }

    private static async Task<Uri> RedirectOfAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.SeeOther, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            return new Uri(new Uri("https://localhost"), response.Headers.Location!);
        }
    }
}

public sealed record Tokens(JsonWebToken Access, JsonWebToken Id);
