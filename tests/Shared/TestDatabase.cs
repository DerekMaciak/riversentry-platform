using Microsoft.Data.SqlClient;

namespace RiverSentry.Testing;

/// <summary>
/// A throwaway database name on a real SQL Server. The API creates it at startup
/// (migrate and seed); disposing drops it.
/// LocalDB by default; set RIVERSENTRY_TEST_SQL to a server connection string to use another server.
/// </summary>
public sealed class TestDatabase : IAsyncDisposable
{
    public const string EnvironmentVariable = "RIVERSENTRY_TEST_SQL";

    public string Name { get; } = "RiverSentryTest_" + Guid.NewGuid().ToString("N");
    public string ConnectionString { get; }
    private readonly string _masterConnectionString;

    public TestDatabase()
    {
        var server = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrWhiteSpace(server))
            server = @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true";

        var builder = new SqlConnectionStringBuilder(server) { InitialCatalog = Name };
        ConnectionString = builder.ConnectionString;
        builder.InitialCatalog = "master";
        _masterConnectionString = builder.ConnectionString;
    }

    public async ValueTask DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(_masterConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        // The name is generated above, never supplied from outside.
        command.CommandText = $"""
            IF DB_ID(N'{Name}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{Name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{Name}];
            END
            """;
        await command.ExecuteNonQueryAsync();
    }
}
