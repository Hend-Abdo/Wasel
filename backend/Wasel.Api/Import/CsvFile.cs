using System.Text;

namespace Wasel.Api.Import;

/// <summary>
/// A small RFC 4180 reader. The import templates are plain comma separated files with a header row,
/// so a dependency is not worth it. Handles quoted fields, doubled quotes, CRLF, and a UTF-8 BOM.
/// </summary>
public sealed class CsvFile
{
    public IReadOnlyList<string> Headers { get; }
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; }

    private CsvFile(List<string> headers, List<IReadOnlyList<string>> rows)
    {
        Headers = headers;
        Rows = rows;
    }

    public static CsvFile Read(string path)
    {
        using var reader = new StreamReader(path, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        var records = Parse(reader.ReadToEnd());
        if (records.Count == 0)
            throw new InvalidDataException("The file is empty.");

        var headers = records[0].Select(h => h.Trim().Trim('\uFEFF')).ToList();
        var rows = records.Skip(1).Where(r => r.Any(v => !string.IsNullOrWhiteSpace(v))).Select(r => (IReadOnlyList<string>)r).ToList();
        return new CsvFile(headers, rows);
    }

    private static List<List<string>> Parse(string text)
    {
        var records = new List<List<string>>();
        var record = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(c);
                continue;
            }

            switch (c)
            {
                case '"':
                    inQuotes = true;
                    break;
                case ',':
                    record.Add(field.ToString());
                    field.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    record.Add(field.ToString());
                    field.Clear();
                    records.Add(record);
                    record = new List<string>();
                    break;
                default:
                    field.Append(c);
                    break;
            }
        }

        if (field.Length > 0 || record.Count > 0)
        {
            record.Add(field.ToString());
            records.Add(record);
        }

        return records;
    }
}
