using HelpDesk.Api.Infrastructure.Ai;
using Xunit;

namespace HelpDesk.UnitTests.Infrastructure;

public class AiPlaceholdersTests
{
    [Fact]
    public void Text_without_a_bracketed_token_is_fine() =>
        Assert.True(AiPlaceholders.OnlyKnown("Please restart the laptop.", ["Mail me on [EMAIL_1]"]));

    [Fact]
    public void A_placeholder_the_input_had_is_known_in_any_case() =>
        Assert.True(AiPlaceholders.OnlyKnown("I will write to [email_1].", ["Mail me on [EMAIL_1]", "other"]));

    [Theory]
    [InlineData("I will write to [EMAIL_2].")]
    [InlineData("Regards, [Your name]")]
    [InlineData("See [link] for details.")]
    public void A_token_the_input_never_had_is_not_known(string output) =>
        Assert.False(AiPlaceholders.OnlyKnown(output, ["Mail me on [EMAIL_1]"]));

    [Fact]
    public void A_token_is_not_known_when_there_was_no_input_at_all() =>
        Assert.False(AiPlaceholders.OnlyKnown("Hello [NAME_1]", []));
}
