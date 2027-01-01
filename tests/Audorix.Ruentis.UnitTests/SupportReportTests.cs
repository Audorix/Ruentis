using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Domain.Conversations;

namespace Audorix.Ruentis.UnitTests;

/// <summary>Phase 100: every topic can become a tag.</summary>
public sealed class SupportReportTests
{
    [Theory]
    [InlineData(" Late  #Delivery\n", "late delivery")]
    [InlineData("questions about opening hours on sundays", "questions about opening hours on")]
    [InlineData("donaudampfschifffahrtsgesellschaftskapitän", "donaudampfschifffahrtsgesellscha")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa👋👋", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData(" # ", null)]
    [InlineData(null, null)]
    public void A_topic_is_shortened_to_a_tag(string? text, string? topic)
    {
        Assert.Equal(topic, SupportReportService.CleanTopic(text));
        if (topic is not null)
        {
            Assert.Equal(topic, Conversation.NormalizeSupportTag(topic));
        }
    }
}
