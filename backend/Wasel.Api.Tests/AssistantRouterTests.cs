using Wasel.Api.Assistant;
using Xunit;

namespace Wasel.Api.Tests;

/// <summary>
/// The deterministic router is the assistant's fallback whenever no model is configured or the provider
/// fails, so it has to pick the same tool a person would for the questions the product promises to
/// answer, in English and in Arabic.
/// </summary>
public class AssistantRouterTests
{
    [Theory]
    [InlineData("Which products are most likely to run out soon?", "stockout_risk")]
    [InlineData("Where is our stockout risk highest?", "stockout_risk")]
    [InlineData("What should I order this week?", "replenishment")]
    [InlineData("How much should we replenish?", "replenishment")]
    [InlineData("Which products are moving slowly?", "slow_moving")]
    [InlineData("Show me the dead stock", "slow_moving")]
    [InlineData("Where do we hold excess stock?", "excess_stock")]
    [InlineData("We have too much overstock in Tanta", "excess_stock")]
    [InlineData("What is the stock value on hand?", "stock_health")]
    [InlineData("How many units do we hold?", "stock_health")]
    [InlineData("Tell me about the business", "overview")]
    [InlineData("", "overview")]
    public void English_questions_pick_the_expected_tool(string question, string expected)
        => Assert.Equal(expected, AssistantRouter.Choose(question));

    [Theory]
    [InlineData("ايه المنتجات اللي بتخلص بسرعة؟", "stockout_risk")]
    [InlineData("ايه المنتجات اللي راكدة؟", "slow_moving")]
    [InlineData("عايز أطلب ايه الأسبوع ده؟", "replenishment")]
    [InlineData("فين عندنا مخزون فائض؟", "excess_stock")]
    [InlineData("ايه قيمة المخزون؟", "stock_health")]
    public void Arabic_questions_pick_the_expected_tool(string question, string expected)
        => Assert.Equal(expected, AssistantRouter.Choose(question));

    [Theory]
    [InlineData("كام غرامة التأخير في التوريد؟", "search_documents")]
    [InlineData("إيه شروط الاستبدال؟", "search_documents")]
    [InlineData("بند الغرامة في الاتفاقية", "search_documents")]
    [InlineData("وريني أسعار المورد", "search_documents")]
    [InlineData("ايه مواعيد التسليم في عقد التوريد؟", "search_documents")]
    public void Arabic_document_questions_reach_the_document_tool(string question, string expected)
        => Assert.Equal(expected, AssistantRouter.Choose(question));

    [Theory]
    [InlineData("excess stock and slow moving items", "excess_stock")]
    [InlineData("what should I order because of stockout risk", "stockout_risk")]
    [InlineData("slow moving stock that is also overstock", "excess_stock")]
    public void When_a_question_fits_two_tools_the_more_specific_one_wins(string question, string expected)
        => Assert.Equal(expected, AssistantRouter.Choose(question));

    [Fact]
    public void The_choice_does_not_depend_on_letter_case()
    {
        Assert.Equal(AssistantRouter.Choose("which products are SLOW MOVING?"),
                     AssistantRouter.Choose("which products are slow moving?"));
    }
}
