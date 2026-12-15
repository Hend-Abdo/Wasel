using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wasel.Api.Data;
using Wasel.Api.Documents;
using Xunit;

namespace Wasel.Api.Tests;

/// <summary>
/// The optional pgvector path can only be exercised against a database that actually has the
/// extension. Most machines, including the demo laptop, do not, so these tests run only when
/// WASEL_TEST_CONNECTION points at such a database and do nothing when it is not set. That keeps a
/// plain `dotnet test` offline and green, and still lets the path be proven where it is installed:
///
///   WASEL_TEST_CONNECTION="Host=/tmp;Port=5433;Database=wasel_vec;Username=wasel" dotnet test
/// </summary>
public class PgVectorTests
{
    private static string? Connection => Environment.GetEnvironmentVariable("WASEL_TEST_CONNECTION");

    [Fact]
    public async Task A_text_parameter_cast_to_a_vector_is_ordered_by_cosine_distance()
    {
        if (string.IsNullOrWhiteSpace(Connection)) return;

        await using var connection = new NpgsqlConnection(Connection);
        await connection.OpenAsync();
        await using (var setup = connection.CreateCommand())
        {
            setup.CommandText =
                "DROP TABLE IF EXISTS \"PgVectorProbe\";" +
                "CREATE TABLE \"PgVectorProbe\" (id bigint primary key, v vector(3));" +
                "INSERT INTO \"PgVectorProbe\" VALUES (1, '[1,0,0]'), (2, '[0.9,0.1,0]'), (3, '[0,1,0]');";
            await setup.ExecuteNonQueryAsync();
        }

        // Exactly what PgVectorIndex.NearestAsync sends: an invariant text literal bound as a parameter
        // and cast to vector in SQL.
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM \"PgVectorProbe\" ORDER BY v <=> @query::vector LIMIT 2";
        command.Parameters.Add(new NpgsqlParameter("query", PgVectorIndex.Literal(new[] { 1.0, 0.0, 0.0 })));

        var ids = new List<long>();
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync()) ids.Add(reader.GetInt64(0));
        }

        Assert.Equal(new long[] { 1, 2 }, ids);

        await using var cleanup = connection.CreateCommand();
        cleanup.CommandText = "DROP TABLE IF EXISTS \"PgVectorProbe\";";
        await cleanup.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Detection_reports_the_index_as_in_use_when_the_column_is_there()
    {
        if (string.IsNullOrWhiteSpace(Connection)) return;

        await using var db = new WaselDbContext(new DbContextOptionsBuilder<WaselDbContext>().UseNpgsql(Connection).Options);
        var index = await PgVectorIndex.DetectAsync(db);

        Assert.True(index.Available);
        Assert.True(index.Enabled);
        Assert.Contains("vector index", index.Detail);
    }

    [Fact]
    public async Task Detection_reports_the_index_as_absent_on_a_database_without_the_extension()
    {
        var plain = Environment.GetEnvironmentVariable("WASEL_TEST_PLAIN_CONNECTION");
        if (string.IsNullOrWhiteSpace(plain)) return;

        await using var db = new WaselDbContext(new DbContextOptionsBuilder<WaselDbContext>().UseNpgsql(plain).Options);
        var index = await PgVectorIndex.DetectAsync(db);

        Assert.False(index.Available);
        Assert.False(index.Enabled);
        Assert.Contains("not installed", index.Detail);
    }

    [Fact]
    public async Task Switching_the_index_off_by_environment_leaves_the_array_path_in_charge()
    {
        if (string.IsNullOrWhiteSpace(Connection)) return;

        Environment.SetEnvironmentVariable("WASEL_PGVECTOR", "off");
        try
        {
            await using var db = new WaselDbContext(new DbContextOptionsBuilder<WaselDbContext>().UseNpgsql(Connection).Options);
            var index = await PgVectorIndex.DetectAsync(db);
            Assert.False(index.Enabled);
            Assert.Contains("switched off", index.Detail);
        }
        finally
        {
            Environment.SetEnvironmentVariable("WASEL_PGVECTOR", null);
        }
    }
}
