using Wasel.Api.Documents;
using Xunit;

namespace Wasel.Api.Tests;

/// <summary>
/// Document search has to work with no model key, and it has to work in Arabic. These tests pin the
/// two things that used to fail: a question spelled with different alef forms or with diacritics never
/// matched the page, and a single common word was enough to make a passage look like an answer.
/// </summary>
public class DocumentSearchTests
{
    [Theory]
    [InlineData("أسعار", "اسعار")]
    [InlineData("إلى", "الي")]
    [InlineData("آخر", "اخر")]
    [InlineData("مدرسة", "مدرسه")]
    [InlineData("مُتَأَخِّر", "متاخر")]
    [InlineData("سعـر", "سعر")]
    public void Normalize_folds_the_spelling_variants_of_the_same_arabic_word(string written, string expected)
    {
        Assert.Equal(expected, TextSearch.Normalize(written));
    }

    [Theory]
    [InlineData("١٢٣", "123")]
    [InlineData("السعر: 320 جنيه.", "السعر 320 جنيه")]
    [InlineData("Rice, 5kg!", "rice 5kg")]
    public void Normalize_lowercases_latin_and_turns_punctuation_into_spaces(string written, string expected)
    {
        Assert.Equal(expected, TextSearch.Normalize(written));
    }

    [Fact]
    public void Tokenize_drops_stopwords_in_both_languages()
    {
        var tokens = TextSearch.Tokenize("What does the contract say about penalties");
        Assert.DoesNotContain("what", tokens);
        Assert.DoesNotContain("the", tokens);
        Assert.Contains("contract", tokens);
        Assert.Contains("penalties", tokens);

        var arabic = TextSearch.Tokenize("ايه اللي في العقد عن الغرامة");
        Assert.DoesNotContain("في", arabic);
        Assert.DoesNotContain("عن", arabic);
        // The definite article is dropped for matching, so the word is compared as "غرامه".
        Assert.Contains("غرامه", arabic);
    }

    [Fact]
    public void Tokenize_keeps_short_arabic_words_and_drops_short_latin_fragments()
    {
        var tokens = TextSearch.Tokenize("كم سعر ال kg");
        Assert.Contains("كم", tokens);
        Assert.DoesNotContain("kg", tokens);
    }

    [Fact]
    public void A_question_with_diacritics_finds_a_passage_written_plainly()
    {
        var passages = new[]
        {
            "سياسة الاستبدال: البضاعة التالفة تُستبدل خلال أسبوع من الاستلام.",
            "قائمة أسعار الأرز: كيس 5 كيلو بسعر 320 جنيه.",
        };

        var scores = TextSearch.Rank(passages, "أسعار الارز");

        Assert.True(scores[1] > 0, "the rice price page should match");
        Assert.True(scores[0] == 0, "the returns policy page should not match");
        Assert.True(scores[1] > scores[0]);
    }

    [Fact]
    public void The_definite_article_does_not_have_to_be_written_the_same_way()
    {
        var passages = new[] { "اسعار الارز محدثة في يناير", "مواعيد التسليم كل يوم" };
        Assert.True(TextSearch.Rank(passages, "الأسعار")[0] > 0);
        Assert.True(TextSearch.Rank(new[] { "الأسعار محدثة", "مواعيد التسليم" }, "اسعار")[0] > 0);
    }

    [Fact]
    public void A_rare_word_outweighs_a_word_that_appears_everywhere()
    {
        var passages = new[]
        {
            "قائمة اسعار عامة للمورد",           // "اسعار" appears in all three
            "قائمة اسعار الارز",                  // plus the rare word
            "قائمة اسعار الزيت",
        };

        var scores = TextSearch.Rank(passages, "اسعار الارز");

        Assert.True(scores[1] > scores[0], "the passage with the rare word must rank first");
        Assert.True(scores[2] > 0, "a passage with only the common word still matches, but lower");
    }

    [Fact]
    public void A_passage_with_none_of_the_query_words_scores_zero_and_is_never_quoted()
    {
        var scores = TextSearch.Rank(new[] { "مواعيد التسليم كل يوم", "الغرامة 5000 جنيه" }, "العقد");
        Assert.All(scores, s => Assert.Equal(0, s));
    }

    [Fact]
    public void An_exact_phrase_beats_the_same_words_scattered()
    {
        var scattered = "الغرامة تخص التأخير في العقد عند التوريد المتأخر جدا";
        var together = "العقد ينص على غرامة التأخير في التوريد";
        var scores = TextSearch.Rank(new[] { scattered, together }, "غرامة التأخير");
        Assert.True(scores[1] > scores[0]);
    }

    [Fact]
    public void An_english_question_still_matches_an_english_passage()
    {
        var scores = TextSearch.Rank(new[]
        {
            "Delivery notes must be signed at the gate.",
            "Rice 5kg costs 320 EGP per case. Lead time 7 days.",
        }, "What is the lead time for rice?");

        Assert.True(scores[1] > 0);
        Assert.Equal(0, scores[0]);
    }

    [Fact]
    public void A_question_of_nothing_but_stopwords_does_not_throw_and_matches_nothing_useless()
    {
        var scores = TextSearch.Rank(new[] { "قائمة اسعار الارز" }, "ما هو");
        Assert.Equal(0, scores[0]);
    }

    [Fact]
    public void An_empty_corpus_or_query_returns_zero_scores()
    {
        Assert.Empty(TextSearch.Rank(Array.Empty<string>(), "rice"));
        Assert.Equal(0, TextSearch.Rank(new[] { "rice 320" }, "")[0]);
    }

    private sealed record Hit(long Document, int Page, double Score);

    [Fact]
    public void One_dense_page_cannot_fill_every_slot_while_other_pages_go_unread()
    {
        var hits = new List<Hit>
        {
            new(1, 1, 9.0),
            new(1, 1, 8.0),
            new(1, 1, 7.0),
            new(2, 4, 6.0),
            new(3, 2, 5.0),
        };

        var picked = TextSearch.Diverse(hits, 4, h => (h.Document, h.Page));

        Assert.Equal(4, picked.Count);
        Assert.Equal(2, picked.Count(h => h.Document == 1 && h.Page == 1));
        Assert.Contains(picked, h => h.Document == 2);
        Assert.Contains(picked, h => h.Document == 3);
        // The first passages are still the highest scoring ones, in order.
        Assert.Equal(9.0, picked[0].Score);
    }

    [Fact]
    public void A_single_page_still_returns_as_many_passages_as_asked_for()
    {
        var hits = new List<Hit> { new(1, 1, 9.0), new(1, 1, 8.0), new(1, 1, 7.0) };
        var picked = TextSearch.Diverse(hits, 3, h => (h.Document, h.Page));
        Assert.Equal(3, picked.Count);
    }

    [Fact]
    public void Diversity_never_invents_a_passage_or_exceeds_the_request()
    {
        var hits = new List<Hit> { new(1, 1, 9.0), new(2, 1, 8.0) };
        Assert.Equal(2, TextSearch.Diverse(hits, 8, h => (h.Document, h.Page)).Count);
        Assert.Empty(TextSearch.Diverse(Array.Empty<Hit>(), 4, h => (h.Document, h.Page)));
        Assert.Empty(TextSearch.Diverse(hits, 0, h => (h.Document, h.Page)));
    }

    [Fact]
    public void An_embedding_is_written_as_a_pgvector_literal_that_does_not_depend_on_the_locale()
    {
        var literal = PgVectorIndex.Literal(new[] { 0.5, -1.25, 3.0 });
        Assert.Equal("[0.5,-1.25,3]", literal);
        Assert.Empty(PgVectorIndex.Literal(Array.Empty<double>()).Trim('[', ']'));
    }
}
