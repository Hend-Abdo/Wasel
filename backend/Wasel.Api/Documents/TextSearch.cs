using System.Text;

namespace Wasel.Api.Documents;

/// <summary>
/// Keyword matching for document passages. It exists because retrieval has to keep working with no
/// model key, and because many document questions are answered by an exact term - a SKU, a supplier
/// name, a penalty clause - that an embedding blurs. Everything here is deterministic and offline:
/// no model, no network, no new dependency.
///
/// Arabic needs more than a split on spaces. The same word is written with different alef forms, with
/// or without diacritics, with a ta marbuta or a ha, with a leading article or without one, and with
/// Arabic-Indic digits. Normalising those before matching is what makes a question about "أسعار الأرز"
/// find a page that says "اسعار الارز".
/// </summary>
public static class TextSearch
{
    private const double K1 = 1.2;
    private const double B = 0.75;

    /// <summary>
    /// Words that carry no subject, in either language, so they never earn a passage a score. Written
    /// in the normalised form (see <see cref="Normalize"/>), so "على" appears as "علي" and "إلى" as "الي".
    /// </summary>
    private static readonly HashSet<string> Stopwords = new(StringComparer.Ordinal)
    {
        // English
        "the","a","an","of","to","in","on","for","and","or","is","are","was","were","be","been","being",
        "what","which","how","does","do","did","say","says","said","about","with","that","this","these","those",
        "it","its","we","our","us","i","you","your","they","their","them","from","at","by","as","if","then",
        "than","there","here","when","why","who","whom","can","could","should","would","will","not","no","any",
        "all","more","most","much","many","me","my","he","she","his","her","have","has","had","please","tell",
        // Arabic, normalised
        "من","في","علي","الي","عن","او","ثم","ما","لا","هل","هو","هي","هم","هما","كان","كانت","هذا","هذه",
        "ذلك","تلك","التي","الذي","مع","كل","بعض","عند","بعد","قبل","بين","لكن","حتي","قد","لقد","يا","ان",
        "اذا","لي","له","لها","به","بها","منه","منها","كما","اي","كيف","لماذا","متي","يعني","دي","ده","دا",
        "هنا","هناك","عليها","عليه","فيه","فيها","انتم","انت","انا","نحن","كانوا","يكون","تكون"
    };

    /// <summary>
    /// Folds the spelling differences that mean the same word: diacritics and tatweel are dropped, the
    /// alef and ya variants collapse to one letter, a ta marbuta is matched as a ha, Arabic-Indic digits
    /// become 0-9, and anything that is not a letter or a digit becomes a space.
    /// </summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var builder = new StringBuilder(text.Length);
        foreach (var raw in text)
        {
            var c = raw;
            if (c == '\u0640') continue;                          // tatweel
            if (c >= '\u064B' && c <= '\u065F') continue;          // harakat and tanween
            if (c == '\u0670') continue;                           // superscript alef
            if (c >= '\u06D6' && c <= '\u06ED') continue;          // quranic annotation marks
            if (c == '\u200E' || c == '\u200F' || c == '\uFEFF') continue; // bidi and byte-order marks

            switch (c)
            {
                case '\u0622':                                     // alef with madda
                case '\u0623':                                     // alef with hamza above
                case '\u0625':                                     // alef with hamza below
                case '\u0671':                                     // alef wasla
                    c = '\u0627';
                    break;
                case '\u0649':                                     // alef maqsura
                case '\u0626':                                     // ya with hamza
                    c = '\u064A';
                    break;
                case '\u0624':                                     // waw with hamza
                    c = '\u0648';
                    break;
                case '\u0629':                                     // ta marbuta
                    c = '\u0647';
                    break;
            }

            if (c >= '\u0660' && c <= '\u0669') c = (char)('0' + (c - '\u0660'));      // ٠-٩
            else if (c >= '\u06F0' && c <= '\u06F9') c = (char)('0' + (c - '\u06F0')); // ۰-۹

            if (char.IsLetterOrDigit(c)) builder.Append(char.ToLowerInvariant(c));
            else builder.Append(' ');
        }

        return Collapse(builder.ToString());
    }

    /// <summary>
    /// The words a passage or a question is matched on: normalised, without stopwords, without the
    /// Arabic definite article, and without tokens too short to mean anything on their own. A two
    /// letter token is kept only when it is Arabic, because Arabic prepositions and short words like
    /// "في" and "هل" are real words, while a two letter Latin fragment is noise.
    /// </summary>
    public static List<string> Tokenize(string? text, bool dropStopwords = true)
    {
        var tokens = new List<string>();
        foreach (var raw in Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var token = StripArticle(raw);
            if (token.Length < 2) continue;
            if (token.Length == 2 && !HasArabicLetter(token)) continue;
            if (dropStopwords && Stopwords.Contains(token)) continue;
            tokens.Add(token);
        }
        return tokens;
    }

    /// <summary>
    /// Scores every passage against the question with BM25: a word that appears in many passages counts
    /// for less than a rare one, a passage that repeats a word gains less each time, and a long passage
    /// is not rewarded for its length. A passage with no query word scores zero, so it is never quoted.
    /// A passage that contains the query as a phrase gets a small bonus.
    /// </summary>
    public static double[] Rank(IReadOnlyList<string> passages, string? query) =>
        Rank(passages, query, out _);

    /// <inheritdoc cref="Rank(IReadOnlyList{string}, string?)"/>
    public static double[] Rank(IReadOnlyList<string> passages, string? query, out List<string> terms)
    {
        terms = Tokenize(query);
        // A question made only of stopwords ("what is it about") still has to match something, so the
        // stopwords are kept for that case rather than returning nothing at all.
        if (terms.Count == 0) terms = Tokenize(query, dropStopwords: false);

        var scores = new double[passages.Count];
        if (passages.Count == 0 || terms.Count == 0) return scores;

        var tokens = new List<string>[passages.Count];
        var lengths = new double[passages.Count];
        var totalLength = 0.0;
        for (var i = 0; i < passages.Count; i++)
        {
            tokens[i] = Tokenize(passages[i]);
            lengths[i] = tokens[i].Count;
            totalLength += lengths[i];
        }
        var averageLength = Math.Max(1.0, totalLength / passages.Count);

        foreach (var term in terms.Distinct(StringComparer.Ordinal))
        {
            var documentFrequency = 0;
            foreach (var list in tokens)
                if (list.Contains(term)) documentFrequency++;
            if (documentFrequency == 0) continue;

            var idf = Math.Log(1 + (passages.Count - documentFrequency + 0.5) / (documentFrequency + 0.5));
            for (var i = 0; i < passages.Count; i++)
            {
                var frequency = 0;
                foreach (var token in tokens[i])
                    if (token == term) frequency++;
                if (frequency == 0) continue;
                scores[i] += idf * (frequency * (K1 + 1)) / (frequency + K1 * (1 - B + B * lengths[i] / averageLength));
            }
        }

        if (terms.Count > 1)
        {
            var phrase = string.Join(' ', terms);
            for (var i = 0; i < scores.Length; i++)
                if (scores[i] > 0 && Normalize(passages[i]).Contains(phrase, StringComparison.Ordinal))
                    scores[i] *= 1.25;
        }

        return scores;
    }

    /// <summary>
    /// Picks the passages to quote, keeping at most <paramref name="perGroup"/> from the same page so one
    /// dense page cannot fill every slot while other pages go unread. When the capped pass cannot fill the
    /// request, the remaining slots are filled from the passages it set aside, in score order, so a company
    /// with a single page still gets as many passages as it used to.
    /// </summary>
    public static List<T> Diverse<T>(IReadOnlyList<T> ordered, int take, Func<T, (long Document, int Page)> group, int perGroup = 2)
    {
        var picked = new List<int>();
        if (take <= 0) return new List<T>();

        var used = new Dictionary<(long, int), int>();
        var setAside = new List<int>();
        for (var i = 0; i < ordered.Count && picked.Count < take; i++)
        {
            var key = group(ordered[i]);
            used.TryGetValue(key, out var count);
            if (count >= perGroup)
            {
                setAside.Add(i);
                continue;
            }
            used[key] = count + 1;
            picked.Add(i);
        }

        while (picked.Count < take && setAside.Count > 0)
        {
            picked.Add(setAside[0]);
            setAside.RemoveAt(0);
        }

        picked.Sort();
        return picked.Select(index => ordered[index]).ToList();
    }

    /// <summary>True when the text holds at least one Arabic letter, so short Arabic words are kept.</summary>
    public static bool HasArabicLetter(string text)
    {
        foreach (var c in text)
            if (c >= '\u0600' && c <= '\u06FF') return true;
        return false;
    }

    /// <summary>
    /// Drops a leading Arabic definite article so "الاسعار" and "اسعار" are the same word. Only applied
    /// to words long enough to still mean something afterwards, so "الله" is not turned into "له".
    /// </summary>
    private static string StripArticle(string token)
    {
        if (token.Length >= 4 && token.StartsWith("ال", StringComparison.Ordinal) && HasArabicLetter(token))
            return token.Substring(2);
        return token;
    }

    private static string Collapse(string text)
    {
        var builder = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text)
        {
            if (c == ' ')
            {
                space = true;
                continue;
            }
            if (space && builder.Length > 0) builder.Append(' ');
            space = false;
            builder.Append(c);
        }
        return builder.ToString();
    }
}
