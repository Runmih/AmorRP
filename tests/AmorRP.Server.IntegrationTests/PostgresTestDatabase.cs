using AmorRP.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

[assembly: AssemblyFixture(typeof(AmorRP.Server.IntegrationTests.PostgresDatabaseTemplate))]

namespace AmorRP.Server.IntegrationTests;

public sealed class PostgresDatabaseTemplate : IAsyncDisposable
{
    public const string EmptySchemaTrait = "Empty schema";
    private readonly SemaphoreSlim templateLock = new(1);
    private string? template;

    private static NpgsqlConnectionStringBuilder Configuration()
    {
        var configured = Environment.GetEnvironmentVariable("AMORRP_TEST_DATABASE")
            ?? throw new InvalidOperationException("Configure the disposable AMORRP_TEST_DATABASE.");
        var connection = new NpgsqlConnectionStringBuilder(configured);
        if (connection.Database?.StartsWith("amorrp_test", StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Refusing a non-test database.");
        return connection;
    }

    internal async Task<(string Name, string Connection)> CreateAsync(bool empty, CancellationToken ct)
    {
        var connection = Configuration();
        var name = "amorrp_test_" + Guid.NewGuid().ToString("N");
        var source = empty ? "" : $" TEMPLATE \"{await GetTemplateAsync(ct)}\"";
        await ExecuteAsync($"CREATE DATABASE \"{name}\"{source}", ct);
        connection.Database = name;
        return (name, connection.ConnectionString);
    }

    private async Task<string> GetTemplateAsync(CancellationToken ct)
    {
        await templateLock.WaitAsync(ct);
        try
        {
            if (template != null) return template;
            var name = "amorrp_test_template_" + Guid.NewGuid().ToString("N");
            await ExecuteAsync($"CREATE DATABASE \"{name}\"", ct);
            try
            {
                // PostgreSQL requires all connections to the template to close before cloning.
                var connection = Configuration();
                connection.Database = name;
                connection.Pooling = false;
                var options = new DbContextOptionsBuilder<AmorDbContext>().UseNpgsql(connection.ConnectionString).Options;
                await using (var db = new AmorDbContext(options))
                    await db.Database.MigrateAsync(ct);
                template = name;
                return name;
            }
            catch
            {
                await DropAsync(name);
                throw;
            }
        }
        finally { templateLock.Release(); }
    }

    internal static Task DropAsync(string name) =>
        ExecuteAsync($"DROP DATABASE \"{name}\" WITH (FORCE)", CancellationToken.None);

    private static async Task ExecuteAsync(string sql, CancellationToken ct)
    {
        await using var admin = new NpgsqlConnection(Configuration().ConnectionString);
        await admin.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, admin);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (template != null) await DropAsync(template);
        templateLock.Dispose();
    }
}

public abstract class PostgresTestDatabase(PostgresDatabaseTemplate template) : IAsyncLifetime
{
    protected string Connection { get; private set; } = "";
    private string? database;

    public async ValueTask InitializeAsync()
    {
        var empty = TestContext.Current.Test?.Traits.ContainsKey(PostgresDatabaseTemplate.EmptySchemaTrait) == true;
        (database, Connection) = await template.CreateAsync(empty, TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (database == null) return;
        await using var pool = new NpgsqlConnection(Connection);
        NpgsqlConnection.ClearPool(pool);
        await PostgresDatabaseTemplate.DropAsync(database);
    }
}
