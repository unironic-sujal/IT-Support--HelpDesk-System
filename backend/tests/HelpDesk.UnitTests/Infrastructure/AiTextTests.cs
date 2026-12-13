using HelpDesk.Api.Infrastructure.Ai;
using Xunit;

namespace HelpDesk.UnitTests.Infrastructure;

public class AiTextTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   \t ", "")]
    public void Nothing_in_gives_nothing_out(string? input, string expected) => Assert.Equal(expected, AiText.Clean(input));

    [Fact]
    public void Invisible_format_characters_are_removed()
    {
        Assert.Equal("ignore", AiText.Clean("ig\u200Bno\u202Ere\u2060"));
    }

    [Fact]
    public void Control_characters_become_a_space_and_blanks_collapse()
    {
        Assert.Equal("a b c", AiText.Clean("a\u0000\u0007b    \t c"));
    }

    [Fact]
    public void Line_breaks_are_kept_once_and_trimmed()
    {
        Assert.Equal("one\ntwo", AiText.Clean("\r\n one \r\n\r\n\n two \n"));
    }

    [Fact]
    public void The_length_is_capped()
    {
        Assert.Equal(AiText.MaxInputLength, AiText.Clean(new string('x', 5000)).Length);
        Assert.Equal(10, AiText.Clean(new string('x', 50), 10).Length);
    }
}
