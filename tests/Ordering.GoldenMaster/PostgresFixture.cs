using Aspire.Hosting;

namespace eShop.Ordering.GoldenMaster;

// One PostgreSQL container for the whole run (through Aspire, as the functional tests do); every scenario gets its
// own database on it, so ids do not depend on which scenario ran first.
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly DistributedApplication _app;
    private readonly IResourceBuilder<PostgresServerResource> _postgres;

    public PostgresFixture()
    {
        var options = new DistributedApplicationOptions { AssemblyName = typeof(PostgresFixture).Assembly.FullName, DisableDashboard = true };
        var builder = DistributedApplication.CreateBuilder(options);
        _postgres = builder.AddPostgres("GoldenMasterDB");
        _app = builder.Build();
    }

    public string ConnectionString { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        await _app.StartAsync();
        ConnectionString = await _postgres.Resource.GetConnectionStringAsync() ?? throw new InvalidOperationException("PostgreSQL has no connection string.");
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
