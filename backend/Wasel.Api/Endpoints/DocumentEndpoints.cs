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

            return Results.Ok(new
            {
                count = documents.Count,
                semanticSearch = embedded > 0,
                embeddingModel = EmbeddingClient.ModelFor(options),
                embeddingDimensions = EmbeddingClient.Dimensions,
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
    /// similarity; without them it ranks by keyword overlap, so the feature still works with no key.
    /// Every hit carries its file name and page so an answer can cite them.
    /// </summary>
    public static async Task<List<SearchHit>> SearchAsync(WaselDbContext db, LanguageModelOptions options, int companyId, string question, int take, CancellationToken ct = default)
    {
        db.TenantCompanyId = companyId;
        var chunks = await db.DocumentChunks.AsNoTracking()
            .Include(c => c.Document)
            .Where(c => c.CompanyId == companyId)
            .ToListAsync(ct);
        if (chunks.Count == 0) return new List<SearchHit>();

        var embedder = new EmbeddingClient(options);
        var queryVectors = embedder.IsConfigured ? await embedder.EmbedAsync(new[] { question }, ct) : new List<double[]>();
        var semantic = queryVectors.Count == 1 && queryVectors[0].Length > 0;
        var currentModel = embedder.Model;
        // A document embedded by a different model is never scored against this query vector: its
        // numbers mean something else. Those passages are still searched by keyword and counted, so
        // the answer can say that part of the corpus is on an older embedding.
        var skippedForModel = 0;

        var terms = question.ToLowerInvariant()
            .Split(new[] { ' ', '\n', '\r', '\t', ',', '.', '?', '!', '،', '؛', ':', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length > 2)
            .Distinct()
            .ToList();

        var hits = new List<SearchHit>();
        foreach (var chunk in chunks)
        {
            double score;
            var sameModel = semantic
                            && chunk.Embedding.Length == queryVectors[0].Length
                            && string.Equals(chunk.Document?.EmbeddingModel, currentModel, StringComparison.OrdinalIgnoreCase);
            if (semantic && !sameModel && chunk.Embedding.Length > 0) skippedForModel++;
            if (sameModel)
                score = Cosine(queryVectors[0], chunk.Embedding);
            else
            {
                var text = chunk.Content.ToLowerInvariant();
                score = terms.Count == 0 ? 0 : terms.Count(t => text.Contains(t)) / (double)terms.Count;
            }
            if (score <= 0) continue;
            hits.Add(new SearchHit(chunk.SupplierDocumentId, chunk.Document?.FileName ?? "document", chunk.PageNumber, chunk.Content, score, semantic));
        }

        LastSkippedForModel = skippedForModel;
        LastEmbeddingModel = currentModel;
        return hits.OrderByDescending(h => h.Score).Take(take).ToList();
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
