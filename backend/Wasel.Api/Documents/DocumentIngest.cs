using System.Text;
using Microsoft.EntityFrameworkCore;
using Wasel.Api.Assistant;
using Wasel.Api.Data;
using Wasel.Api.Domain;

namespace Wasel.Api.Documents;

/// <summary>
/// Turns an uploaded document into page-numbered chunks and, when a model key is configured, an
/// embedding for each chunk. Nothing here touches inventory tables: a document can only ever answer
/// document questions.
/// </summary>
public sealed class DocumentIngest
{
    private const int TargetChunkChars = 1200;
    private const int ChunkOverlapChars = 150;

    private readonly WaselDbContext _db;
    private readonly LanguageModelOptions _options;

    public DocumentIngest(WaselDbContext db, LanguageModelOptions options)
    {
        _db = db;
        _options = options;
    }

    public sealed record Result(bool Ok, string? Error, long? DocumentId, int ChunkCount, int PageCount, bool Embedded);

    /// <summary>
    /// Reads plain text. PDFs are refused with a clear message rather than silently stored as
    /// gibberish: see the README for the current state of PDF support.
    /// </summary>
    public static Result Extract(string fileName, string contentType, byte[] bytes, out string text, out int pageCount)
    {
        text = string.Empty;
        pageCount = 0;
        var isPdf = contentType.Contains("pdf", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
        if (isPdf)
            return new Result(false, "PDF text extraction is not enabled in this build. Upload a .txt, .md or .csv file.", null, 0, 0, false);
        if (bytes.Length == 0)
            return new Result(false, "That file is empty.", null, 0, 0, false);

        text = Decode(bytes);
        if (string.IsNullOrWhiteSpace(text))
            return new Result(false, "No readable text was found in that file.", null, 0, 0, false);
        pageCount = 1;
        return new Result(true, null, null, 0, 1, false);
    }

    private static string Decode(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>Splits text into overlapping chunks, keeping a page number on each one.</summary>
    public static List<(int Page, string Content)> Chunk(string text)
    {
        var chunks = new List<(int, string)>();
        var pages = text.Split('\f'); // form feed: one page per part when the source has pages
        for (var p = 0; p < pages.Length; p++)
        {
            var page = pages[p];
            if (string.IsNullOrWhiteSpace(page)) continue;
            var index = 0;
            while (index < page.Length)
            {
                var length = Math.Min(TargetChunkChars, page.Length - index);
                var piece = page.Substring(index, length).Trim();
                if (piece.Length > 0) chunks.Add((p + 1, piece));
                if (index + length >= page.Length) break;
                index += Math.Max(1, length - ChunkOverlapChars);
            }
        }
        return chunks;
    }

    public async Task<Result> StoreAsync(int companyId, int userId, string fileName, string contentType, string text, int pageCount, bool isSample, CancellationToken ct = default)
    {
        var chunks = Chunk(text);
        if (chunks.Count == 0)
            return new Result(false, "That file has no text to index.", null, 0, pageCount, false);

        var document = new SupplierDocument
        {
            CompanyId = companyId,
            FileName = fileName,
            ContentType = contentType,
            FileSizeBytes = Encoding.UTF8.GetByteCount(text),
            PageCount = pageCount,
            CharacterCount = text.Length,
            ChunkCount = chunks.Count,
            IsSample = isSample,
            UploadedByUserId = userId,
            UploadedAt = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified)
        };
        _db.SupplierDocuments.Add(document);
        await _db.SaveChangesAsync(ct);

        var embedder = new EmbeddingClient(_options);
        var embedded = embedder.IsConfigured;
        var vectors = embedded
            ? await embedder.EmbedAsync(chunks.Select(c => c.Content).ToList(), ct)
            : new List<double[]>();

        for (var i = 0; i < chunks.Count; i++)
        {
            _db.DocumentChunks.Add(new DocumentChunk
            {
                CompanyId = companyId,
                SupplierDocumentId = document.SupplierDocumentId,
                ChunkIndex = i,
                PageNumber = chunks[i].Page,
                Content = chunks[i].Content,
                Embedding = embedded && i < vectors.Count ? vectors[i] : Array.Empty<double>()
            });
        }
        await _db.SaveChangesAsync(ct);
        return new Result(true, null, document.SupplierDocumentId, chunks.Count, pageCount, embedded);
    }
}
