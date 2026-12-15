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
    /// Reads text out of an upload. PDFs go through PdfPig; if a PDF cannot be parsed the upload is
    /// refused with a plain message and nothing is stored, so a bad file can never break the screen.
    /// Plain text, markdown and csv are read directly.
    /// </summary>
    public static Result Extract(string fileName, string contentType, byte[] bytes, out string text, out int pageCount)
    {
        text = string.Empty;
        pageCount = 0;
        if (bytes.Length == 0)
            return new Result(false, "That file is empty.", null, 0, 0, false);

        var isPdf = contentType.Contains("pdf", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
        if (isPdf)
        {
            var pages = ReadPdf(bytes, out var error);
            if (error is not null)
                return new Result(false, error, null, 0, 0, false);
            if (pages.Count == 0)
                return new Result(false, "That PDF has no readable text. Scanned PDFs need OCR, which this build does not do.", null, 0, 0, false);
            pageCount = pages.Count;
            // Pages are joined with a form feed so the chunker can keep page numbers without guessing.
            text = string.Join("\f", pages);
            return new Result(true, null, null, 0, pageCount, false);
        }

        text = Decode(bytes);
        if (string.IsNullOrWhiteSpace(text))
            return new Result(false, "No readable text was found in that file.", null, 0, 0, false);
        pageCount = 1;
        return new Result(true, null, null, 0, 1, false);
    }

    /// <summary>Extracts one string per PDF page. Any parse failure becomes a readable message.</summary>
    private static List<string> ReadPdf(byte[] bytes, out string? error)
    {
        error = null;
        var pages = new List<string>();
        try
        {
            using var document = UglyToad.PdfPig.PdfDocument.Open(bytes);
            foreach (var page in document.GetPages())
            {
                var builder = new StringBuilder();
                foreach (var word in page.GetWords())
                {
                    builder.Append(word.Text).Append(' ');
                }
                pages.Add(builder.ToString().Trim());
            }
        }
        catch (Exception ex)
        {
            pages.Clear();
            error = "That PDF could not be read (" + ex.GetType().Name + "). Upload a text file, or a PDF with selectable text.";
        }
        return pages;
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

        var embedder = new EmbeddingClient(_options);
        var embedded = embedder.IsConfigured;

        var document = new SupplierDocument
        {
            CompanyId = companyId,
            FileName = fileName,
            ContentType = contentType,
            FileSizeBytes = Encoding.UTF8.GetByteCount(text),
            PageCount = pageCount,
            CharacterCount = text.Length,
            ChunkCount = chunks.Count,
            EmbeddingModel = embedded ? embedder.Model : null,
            IsSample = isSample,
            UploadedByUserId = userId,
            UploadedAt = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified)
        };
        _db.SupplierDocuments.Add(document);
        await _db.SaveChangesAsync(ct);

        var vectors = embedded
            ? await embedder.EmbedAsync(chunks.Select(c => c.Content).ToList(), ct)
            : new List<double[]>();

        var saved = new List<DocumentChunk>(chunks.Count);
        for (var i = 0; i < chunks.Count; i++)
        {
            var chunk = new DocumentChunk
            {
                CompanyId = companyId,
                SupplierDocumentId = document.SupplierDocumentId,
                ChunkIndex = i,
                PageNumber = chunks[i].Page,
                Content = chunks[i].Content,
                Embedding = embedded && i < vectors.Count ? vectors[i] : Array.Empty<double>()
            };
            _db.DocumentChunks.Add(chunk);
            saved.Add(chunk);
        }
        await _db.SaveChangesAsync(ct);

        // The array column is the record. When the operator has enabled pgvector, the same vectors are
        // copied into the optional vector column so retrieval can ask the database for nearest passages.
        // A failure there leaves the document indexed by array, which is why it cannot fail the upload.
        if (embedded && vectors.Count > 0)
        {
            var index = await PgVectorIndex.DetectAsync(_db, ct);
            if (index.Enabled)
                await index.WriteAsync(_db, saved.Select((c, i) => (c.DocumentChunkId, i < vectors.Count ? vectors[i] : Array.Empty<double>())).ToList(), ct);
        }

        return new Result(true, null, document.SupplierDocumentId, chunks.Count, pageCount, embedded);
    }
}
