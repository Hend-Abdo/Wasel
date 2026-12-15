using Microsoft.EntityFrameworkCore;
using Wasel.Api.Assistant;
using Wasel.Api.Auth;
using Wasel.Api.Data;
using Wasel.Api.Documents;
using Wasel.Api.Domain;

namespace Wasel.Api.Endpoints;

/// <summary>
/// Uploading and listing the documents the assistant may read. Everything here is scoped to the
/// caller's company, and nothing here is readable by a stock endpoint: the two worlds stay apart.
/// </summary>
public static class DocumentEndpoints
{
    public sealed record SearchHit(long DocumentId, string FileName, int PageNumber, string Content, double Score, bool Semantic);

    /// <summary>How many passages were skipped because their embeddings came from another model.</summary>
    public static int LastSkippedForModel { get; private set; }
    public static string LastEmbeddingModel { get; private set; } = EmbeddingClient.DefaultModel;

    /// <summary>"pgvector" when the optional index answered, "in-memory" when the API compared the arrays.</summary>
    public static string LastSearchBackend { get; private set; } = "in-memory";

    /// <summary>
    /// How much an exact keyword match can add to a passage that already scored by meaning. Small on
    /// purpose: it breaks ties towards the passage that contains the words actually asked about, and
    /// never lifts an unrelated passage over a semantically closer one.
    /// </summary>
    private const double KeywordBoost = 0.08;

    public static void MapDocumentEndpoints(this WebApplication app)
    {
        app.MapGet("/api/documents", async (HttpContext http, WaselDbContext db, LanguageModelOptions options) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            db.TenantCompanyId = tenant.CompanyId;

            var documents = await db.SupplierDocuments.AsNoTracking()
                .OrderByDescending(d => d.UploadedAt)
                .Select(d => new
                {
                    d.SupplierDocumentId,
                    d.FileName,
                    d.ContentType,
                    d.PageCount,
                    d.ChunkCount,
                    d.CharacterCount,
                    d.IsSample,
                    d.UploadedAt
                })
                .ToListAsync();

            var embedded = await db.DocumentChunks.AsNoTracking()
                .CountAsync(c => c.Embedding.Length > 0);
            var vectorIndex = await PgVectorIndex.DetectAsync(db);

            return Results.Ok(new
            {
                count = documents.Count,
                semanticSearch = embedded > 0,
                embeddingModel = EmbeddingClient.ModelFor(options),
                embeddingDimensions = EmbeddingClient.Dimensions,
                vectorIndex = new
                {
                    available = vectorIndex.Available,
                    enabled = vectorIndex.Enabled,
                    candidates = vectorIndex.Candidates,
                    detail = vectorIndex.Detail
                },
                documents
            });
        }).RequireAuthorization("WaselUser");

        app.MapPost("/api/documents", async (HttpContext http, WaselDbContext db, LanguageModelOptions options, IFormFile file, bool? sample) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            if (!tenant.CanManageCatalog)
                return Results.Json(new { error = "Only an owner, operations manager or warehouse manager can add documents." }, statusCode: 403);
            db.TenantCompanyId = tenant.CompanyId;

            if (file is null || file.Length == 0)
                return Results.BadRequest(new { error = "Choose a file to upload." });
            if (file.Length > 8 * 1024 * 1024)
                return Results.BadRequest(new { error = "That file is larger than the 8 MB limit." });

            using var stream = new MemoryStream();
            await file.CopyToAsync(stream);
            var bytes = stream.ToArray();

            var extracted = DocumentIngest.Extract(file.FileName, file.ContentType ?? string.Empty, bytes, out var text, out var pages);
            if (!extracted.Ok)
                return Results.BadRequest(new { error = extracted.Error });

            var ingest = new DocumentIngest(db, options);
            var result = await ingest.StoreAsync(tenant.CompanyId, tenant.UserId, file.FileName,
                string.IsNullOrWhiteSpace(file.ContentType) ? "text/plain" : file.ContentType,
                text, pages, sample ?? false);

            if (!result.Ok) return Results.BadRequest(new { error = result.Error });

            db.AuditLogs.Add(new AuditLog
            {
                CompanyId = tenant.CompanyId,
                ActorType = ActorType.User,
                ActorUserId = tenant.UserId,
                EventType = "document.uploaded",
                EntityType = "SupplierDocument",
                EntityId = result.DocumentId,
                DetailsJson = $"{{\"fileName\":\"{file.FileName.Replace("\"", "'")}\",\"chunks\":{result.ChunkCount},\"embedded\":{result.Embedded.ToString().ToLowerInvariant()}}}",
                OccurredAt = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified)
            });
            await db.SaveChangesAsync();

            return Results.Ok(new
            {
                documentId = result.DocumentId,
                fileName = file.FileName,
                chunks = result.ChunkCount,
                pages = result.PageCount,
                embedded = result.Embedded,
                note = result.Embedded
                    ? "Indexed with embeddings: document questions will search it by meaning."
                    : "Stored without embeddings (no model key): document questions will search it by keyword."
            });
        }).RequireAuthorization("ManageCatalog").DisableAntiforgery();

        app.MapDelete("/api/documents/{documentId:long}", async (long documentId, HttpContext http, WaselDbContext db) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            if (!tenant.CanManageCatalog)
                return Results.Json(new { error = "Only an owner, operations manager or warehouse manager can remove documents." }, statusCode: 403);
            db.TenantCompanyId = tenant.CompanyId;

            var document = await db.SupplierDocuments.FirstOrDefaultAsync(d => d.SupplierDocumentId == documentId);
            if (document is null) return Results.NotFound(new { error = "That document is not in your company." });

            var chunks = await db.DocumentChunks.Where(c => c.SupplierDocumentId == documentId).ToListAsync();
            db.DocumentChunks.RemoveRange(chunks);
            db.SupplierDocuments.Remove(document);
            db.AuditLogs.Add(new AuditLog
            {
                CompanyId = tenant.CompanyId,
                ActorType = ActorType.User,
                ActorUserId = tenant.UserId,
                EventType = "document.removed",
                EntityType = "SupplierDocument",
                EntityId = documentId,
                OccurredAt = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified)
            });
            await db.SaveChangesAsync();
            return Results.Ok(new { documentId, removed = true });
        }).RequireAuthorization("ManageCatalog");
    }

    /// <summary>
    /// Finds the passages that answer a document question. With embeddings it ranks by cosine
    /// similarity, nudged by an exact keyword match; without them it ranks by keyword alone, which is
    /// what makes the feature work with no key. Every hit carries its file name and page so an answer
    /// can cite them. When the optional pgvector column is present the nearest passages come from the
    /// database; otherwise the company's passages are loaded and compared here, exactly as before.
    /// </summary>
    public static async Task<List<SearchHit>> SearchAsync(WaselDbContext db, LanguageModelOptions options, int companyId, string question, int take, CancellationToken ct = default)
    {
        db.TenantCompanyId = companyId;

        var embedder = new EmbeddingClient(options);
        var queryVectors = embedder.IsConfigured ? await embedder.EmbedAsync(new[] { question }, ct) : new List<double[]>();
        var semantic = queryVectors.Count == 1 && queryVectors[0].Length > 0;
        var currentModel = embedder.Model;

        var index = await PgVectorIndex.DetectAsync(db, ct);
        var chunks = await LoadChunksAsync(db, companyId, index, semantic ? queryVectors[0] : null, ct);

        LastSkippedForModel = 0;
        LastEmbeddingModel = currentModel;
        LastSearchBackend = index.Enabled && semantic ? "pgvector" : "in-memory";
        if (chunks.Count == 0) return new List<SearchHit>();

        // Keyword scores for the whole candidate set. They are the only score when there is no query
        // vector, and a tie-break towards the exact words when there is one.
        var keyword = TextSearch.Rank(chunks.Select(c => c.Content).ToList(), question ?? string.Empty);
        var bestKeyword = keyword.Length == 0 ? 0 : keyword.Max();

        // A document embedded by a different model is never scored against this query vector: its
        // numbers mean something else. Those passages are still searched by keyword and counted, so
        // the answer can say that part of the corpus is on an older embedding.
        var skippedForModel = 0;
        var hits = new List<SearchHit>();
        for (var i = 0; i < chunks.Count; i++)
        {
            var chunk = chunks[i];
            var sameModel = semantic
                            && chunk.Embedding.Length == queryVectors[0].Length
                            && string.Equals(chunk.Document?.EmbeddingModel, currentModel, StringComparison.OrdinalIgnoreCase);
            if (semantic && !sameModel && chunk.Embedding.Length > 0) skippedForModel++;

            double score;
            if (sameModel)
            {
                score = Cosine(queryVectors[0], chunk.Embedding);
                if (bestKeyword > 0 && keyword[i] > 0) score += KeywordBoost * (keyword[i] / bestKeyword);
            }
            else
            {
                score = bestKeyword > 0 ? keyword[i] : 0;
            }

            if (score <= 0) continue;
            hits.Add(new SearchHit(chunk.SupplierDocumentId, chunk.Document?.FileName ?? "document", chunk.PageNumber, chunk.Content, score, sameModel));
        }

        LastSkippedForModel = skippedForModel;
        return TextSearch.Diverse(hits.OrderByDescending(h => h.Score).ToList(), take, h => (h.DocumentId, h.PageNumber));
    }

    /// <summary>
    /// The passages worth scoring. With the optional vector index in use the database returns the
    /// nearest ones, and passages that have no embedding, or one from an older model, are added back
    /// because keyword is the only way they can match. Without it, this is the whole company corpus,
    /// which is what the array path has always done.
    /// </summary>
    private static async Task<List<DocumentChunk>> LoadChunksAsync(WaselDbContext db, int companyId, PgVectorIndex index, double[]? queryVector, CancellationToken ct)
    {
        if (index.Enabled && queryVector is not null)
        {
            var ids = await index.NearestAsync(db, companyId, queryVector, ct);
            if (ids.Count > 0)
            {
                var nearest = await db.DocumentChunks.AsNoTracking()
                    .Include(c => c.Document)
                    .Where(c => c.CompanyId == companyId && ids.Contains(c.DocumentChunkId))
                    .ToListAsync(ct);

                var seen = nearest.Select(c => c.DocumentChunkId).ToHashSet();
                var keywordOnly = await db.DocumentChunks.AsNoTracking()
                    .Include(c => c.Document)
                    .Where(c => c.CompanyId == companyId && c.Embedding.Length == 0)
                    .ToListAsync(ct);
                nearest.AddRange(keywordOnly.Where(c => !seen.Contains(c.DocumentChunkId)));
                return nearest;
            }
        }

        return await db.DocumentChunks.AsNoTracking()
            .Include(c => c.Document)
            .Where(c => c.CompanyId == companyId)
            .ToListAsync(ct);
    }

    private static double Cosine(double[] a, double[] b)
    {
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        if (na == 0 || nb == 0) return 0;
        return dot / (Math.Sqrt(na) * Math.Sqrt(nb));
    }
}
