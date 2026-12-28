using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace MotorWatch.Service.Data;

/// <summary>Creates the database the first time the service runs.</summary>
public sealed class Database(string connectionString, ILogger<Database> logger)
{
    private const int StartupAttempts = 30;

    static Database()
    {
        SqlMapper.RemoveTypeMap(typeof(DateTime));
        SqlMapper.AddTypeHandler(new UtcDateTimeHandler());
    }

    public async Task<SqlConnection> OpenAsync(CancellationToken ct = default)
    {
        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct);
        return connection;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await CreateDatabaseAsync(ct);

        await using var connection = await OpenAsync(ct);
        if (await connection.ExecuteScalarAsync<int?>("SELECT OBJECT_ID('motors')") is not null)
        {
            return;
        }

        using var stream = typeof(Database).Assembly.GetManifestResourceStream("schema.sql")!;
        using var reader = new StreamReader(stream);
        var schema = await reader.ReadToEndAsync(ct);

        await using var transaction = await connection.BeginTransactionAsync(ct);
        await connection.ExecuteAsync(schema, transaction: transaction);
        await transaction.CommitAsync(ct);
    }

    private async Task CreateDatabaseAsync(CancellationToken ct)
    {
        var settings = new SqlConnectionStringBuilder(connectionString);
        var name = settings.InitialCatalog;
        settings.InitialCatalog = "master";

        // In Docker, SQL Server takes a while to start, so keep trying.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var connection = new SqlConnection(settings.ConnectionString);
                await connection.OpenAsync(ct);
                await connection.ExecuteAsync(
                    """
                    IF DB_ID(@name) IS NULL
                    BEGIN
                        DECLARE @sql nvarchar(300) = N'CREATE DATABASE ' + QUOTENAME(@name);
                        EXEC sp_executesql @sql;
                    END
                    """,
                    new { name });
                return;
            }
            catch (SqlException ex) when (attempt < StartupAttempts)
            {
                logger.LogInformation("Waiting for SQL Server ({Attempt}): {Problem}", attempt, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }
    }

    /// <summary>Every time in the database is UTC. This marks it that way when it is read.</summary>
    private sealed class UtcDateTimeHandler : SqlMapper.TypeHandler<DateTime>
    {
        public override void SetValue(IDbDataParameter parameter, DateTime value)
        {
            parameter.DbType = DbType.DateTime2;
            parameter.Value = value;
        }

        public override DateTime Parse(object value) => DateTime.SpecifyKind((DateTime)value, DateTimeKind.Utc);
    }
}
