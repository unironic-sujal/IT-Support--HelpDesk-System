using HelpDesk.Api.Services.Attachments;
using Xunit;

namespace HelpDesk.UnitTests.Services.Attachments;

public class FileNameCleanerTests
{
    [Theory]
    [InlineData("dock-diag.log", "dock-diag.log")]
    [InlineData("../../x.txt", "x.txt")]
    [InlineData("..\\..\\windows\\x.txt", "x.txt")]
    [InlineData("C:\\Users\\me\\Desktop\\screen.png", "screen.png")]
    [InlineData("/etc/passwd.txt", "passwd.txt")]
    [InlineData("na<me>:?*\".log", "name.log")]
    [InlineData("tab\tand\nnewline.txt", "tabandnewline.txt")]
    [InlineData("  spaced name .txt  ", "spaced name .txt")]
    [InlineData("report.pdf.", "report.pdf")]
    public void Path_and_control_characters_are_removed(string given, string expected) => Assert.Equal(expected, FileNameCleaner.Clean(given));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("../")]
    [InlineData("...")]
    public void A_name_with_nothing_left_becomes_file(string? given) => Assert.Equal("file", FileNameCleaner.Clean(given));

    [Fact]
    public void A_very_long_name_is_cut_but_keeps_its_extension()
    {
        var cleaned = FileNameCleaner.Clean(new string('a', 400) + ".png");

        Assert.Equal(255, cleaned.Length);
        Assert.EndsWith(".png", cleaned);
    }

    [Fact]
    public void A_name_that_fits_is_left_alone_and_a_longer_one_is_cut_to_the_width_keeping_its_extension()
    {
        Assert.Equal("screen.png", FileNameCleaner.Shorten("screen.png", 100));
        Assert.Equal(new string('a', 100), FileNameCleaner.Shorten(new string('a', 100), 100));

        var cut = FileNameCleaner.Shorten(new string('a', 300) + ".log", 100);

        Assert.Equal(100, cut.Length);
        Assert.EndsWith(".log", cut);
    }
}
