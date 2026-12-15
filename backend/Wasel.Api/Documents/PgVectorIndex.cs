using System.Data;
using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wasel.Api.Data;

namespace Wasel.Api.Documents;

/// <summary>
/// The optional pgvector path. It is never required: the schema in the migrations stores embeddings as
/// an ordinary array, so a fresh clone on a plain PostgreSQL 16 runs exactly as before. When the
/// operator has installed the <c>vector</c> extension and run <c>scripts/enable-pgvector.sql</c>, the
/// same rows gain a real vector column and retrieval asks the database for the nearest passages
/// instead of pulling the whole corpus into the API.
///
/// Everything here is decided at runtime by looking at the database, so an install that has no
/// extension, or a database where the script was never run, takes the array path and reports why.
/// </summary>
public sealed class PgVectorIndex
{
    /// <summary>How many passages the database hands back before the API scores them in full.</summary>
    public int Candidates { get; private init; } = 200;

    /// <summary>True when the vector extension is installed in this database.</summary>
    public bool Available { get; private init; }

    /// <summary>True when the extension and the optional column are both there and nothing switched it off.</summary>
    public bool Enabled { get; private init; }

    /// <summary>A sentence fit for an API response or a log line, saying why the index is or is not in use.</summary>
    public string Detail { get; private init; } = string.Empty;

    private PgVectorIndex() { }

    /// <summary>
    /// Looks at the database once per request. Two catalogue queries, no writes, and any failure means
    /// the array path, because a missing index must never take document search down with it.
    /// </summary>
    public static async Task<PgVectorIndex> DetectAsync(WaselDbContext db, CancellationToken ct = default)
    {
        var candidates = 200;
        if (int.TryParse(Environment.GetEnvironmentVariable("WASEL_PGVECTOR_CANDIDATES"), out var configured) && configured > 0)
            candidates = Math.Min(configured, 2000);

        if (string.Equals(Environment.GetEnvironmentVariable("WASEL_PGVECTOR"), "off", StringComparison.OrdinalIgnoreCase))
            return new PgVectorIndex { Detail = "switched off by WASEL_PGVECTOR=off", Candidates = candidates };

        try
        {
            var extension = await ScalarAsync(db,
                "SELECT count(*) FROM pg_extension WHERE extname = 'vector'", ct);
            if (extension == 0)
                return new PgVectorIndex
                {
                    Detail = "the vector extension is not installed in this database, so embeddings are compared in the API",
                    Candidates = candidates
                };

            var column = await ScalarAsync(db,
                "SELECT count(*) FROM information_schema.columns WHERE table_name = 'DocumentChunk' AND column_name = 'EmbeddingVector'", ct);
            if (column == 0)
                return new PgVectorIndex
                {
                    Available = true,
                    Detail = "the vector extension is installed but scripts/enable-pgvector.sql has not been run, so embeddings are compared in the API",
                    Candidates = candidates
                };

            return new PgVectorIndex { Available = true, Enabled = true, Detail = "nearest passages are selected by the vector index", Candidates = candidates };
        }
        catch (Exception ex)
        {
            return new PgVectorIndex
            {
                Detail = "could not check for pgvector (" + ex.GetType().Name + "), so embeddings are compared in the API",
                Candidates = candidates
            };
        }
    }

    /// <summary>
    /// The ids of the passages nearest to the question, nearest first. Returns an empty list when the
    /// index is not in use or nothing has been written to it yet, and the caller then falls back to
    /// loading the company's passages as it always has.
    /// </summary>
    public async Task<List<long>> NearestAsync(WaselDbContext db, int companyId, double[] vector, CancellationToken ct = default)
    {
        if (!Enabled || vector.Length == 0) return new List<long>();

        var connection = await OpenAsync(db, ct);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT \"DocumentChunkId\" FROM \"DocumentChunk\" " +
            "WHERE \"CompanyId\" = @company AND \"EmbeddingVector\" IS NOT NULL " +
            "ORDER BY \"EmbeddingVector\" <=> @query::vector LIMIT @take";
        command.Parameters.Add(new NpgsqlParameter("company", companyId));
        command.Parameters.Add(new NpgsqlParameter("query", Literal(vector)));
        command.Parameters.Add(new NpgsqlParameter("take", Candidates));

        var ids = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) ids.Add(reader.GetInt64(0));
        return ids;
    }

    /// <summary>
    /// Copies already computed embeddings into the optional vector column. Called after an upload, so
    /// the index is filled as documents arrive. A failure here is not an upload failure: the array is
    /// still stored and search still works, so the count of written rows is returned and errors are
    /// swallowed deliberately.
    /// </summary>
    public async Task<int> WriteAsync(WaselDbContext db, IReadOnlyList<(long ChunkId, double[] Vector)> rows, CancellationToken ct = default)
    {
        if (!Enabled || rows.Count == 0) return 0;
        var written = 0;
        try
        {
            var connection = await OpenAsync(db, ct);
            foreach (var (chunkId, vector) in rows)
            {
                if (vector.Length == 0) continue;
                await using var command = connection.CreateCommand();
                command.CommandText = "UPDATE \"DocumentChunk\" SET \"EmbeddingVector\" = @vector::vector WHERE \"DocumentChunkId\" = @id";
                command.Parameters.Add(new NpgsqlParameter("vector", Literal(vector)));
                command.Parameters.Add(new NpgsqlParameter("id", chunkId));
                written += await command.ExecuteNonQueryAsync(ct);
            }
        }
        catch
        {
            // The vector column is an accelerator. The array is the record, and it is already saved.
        }
        return written;
    }

    /// <summary>
    /// Formats an embedding as the text literal pgvector accepts, invariant so a machine with an Arabic
    /// or a comma-decimal locale writes the same numbers as any other.
    /// </summary>
    public static string Literal(double[] vector)
    {
        var builder = new StringBuilder(vector.Length * 12);
        builder.Append('[');
        for (var i = 0; i < vector.Length; i++)
        {
            if (i > 0) builder.Append(',');
            builder.Append(vector[i].ToString("R", CultureInfo.InvariantCulture));
        }
        builder.Append(']');
        return builder.ToString();
    }

    private static async Task<System.Data.Common.DbConnection> OpenAsync(WaselDbContext db, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open) await connection.OpenAsync(ct);
        return connection;
    }

    private static async Task<long> ScalarAsync(WaselDbContext db, string sql, CancellationToken ct)
    {
        var connection = await OpenAsync(db, ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync(ct);
        return value is null or DBNull ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }
}
