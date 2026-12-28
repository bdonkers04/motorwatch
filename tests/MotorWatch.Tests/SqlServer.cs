using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using MotorWatch.Service.Data;

namespace MotorWatch.Tests;

/// <summary>Marks a test that needs SQL Server. It is skipped when MOTORWATCH_TEST_SQL isn't set.</summary>
public sealed class SqlFactAttribute : FactAttribute
{
    public const string Variable = "MOTORWATCH_TEST_SQL";

    public SqlFactAttribute()
    {
        // On GitHub, a missing database should fail the run and not quietly skip tests.
        if (Environment.GetEnvironmentVariable(Variable) is null && Environment.GetEnvironmentVariable("CI") is null)
        {
            Skip = $"Set {Variable} to a SQL Server connection string to run this test.";
        }
    }
}

/// <summary>A new, empty database that is dropped after the test.</summary>
public sealed class TestDatabase : IAsyncDisposable
{
    public string ConnectionString { get; } = new SqlConnectionStringBuilder(
        Environment.GetEnvironmentVariable(SqlFactAttribute.Variable)
        ?? throw new InvalidOperationException($"{SqlFactAttribute.Variable} is not set."))
    {
        InitialCatalog = $"MotorWatchTest_{Guid.NewGuid():N}",
    }.ToString();

    public async Task<MotorRepository> CreateRepositoryAsync()
    {
        var database = new Database(ConnectionString, NullLogger<Database>.Instance);
        await database.InitializeAsync();
        return new MotorRepository(database);
    }

    public async ValueTask DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        var settings = new SqlConnectionStringBuilder(ConnectionString);
        var name = settings.InitialCatalog;
        settings.InitialCatalog = "master";
        await using var connection = new SqlConnection(settings.ToString());
        await connection.OpenAsync();
        await using var drop = connection.CreateCommand();
        drop.CommandText =
            $"IF DB_ID('{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END";
        await drop.ExecuteNonQueryAsync();
    }
}
