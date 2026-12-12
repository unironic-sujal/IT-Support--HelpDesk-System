using System.Text;
using HelpDesk.Api.Services.Attachments;
using Xunit;

namespace HelpDesk.UnitTests.Services.Attachments;

public class FileSignaturesTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10];
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n");
    private static readonly byte[] Exe = [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00];

    [Theory]
    [InlineData("png", "image/png")]
    [InlineData("PNG", "image/png")]
    public void A_real_png_is_recognised(string extension, string expected) => Assert.Equal(expected, FileSignatures.Detect(Png, extension));

    [Theory]
    [InlineData("jpg")]
    [InlineData("jpeg")]
    public void A_real_jpeg_is_recognised_under_both_extensions(string extension) => Assert.Equal("image/jpeg", FileSignatures.Detect(Jpeg, extension));

    [Fact]
    public void A_real_pdf_is_recognised() => Assert.Equal("application/pdf", FileSignatures.Detect(Pdf, "pdf"));

    [Fact]
    public void A_pdf_may_have_a_few_bytes_before_its_header() =>
        Assert.Equal("application/pdf", FileSignatures.Detect([.. "junk\r\n"u8.ToArray(), .. Pdf], "pdf"));

    [Theory]
    [InlineData("txt")]
    [InlineData("log")]
    public void Plain_text_is_recognised(string extension) =>
        Assert.Equal("text/plain", FileSignatures.Detect(Encoding.UTF8.GetBytes("2026-12-01 09:00 ERROR\tdisk full\r\nrétry\n"), extension));

    [Fact]
    public void Text_with_ansi_colour_codes_is_still_text() =>
        Assert.Equal("text/plain", FileSignatures.Detect(Encoding.UTF8.GetBytes("\u001b[31mfailed\u001b[0m\n"), "log"));

    [Fact]
    public void Text_saved_as_utf16_with_a_byte_order_mark_is_text() =>
        Assert.Equal("text/plain", FileSignatures.Detect([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("hello")], "txt"));

    [Theory]
    [InlineData("png")]
    [InlineData("jpg")]
    [InlineData("pdf")]
    [InlineData("txt")]
    [InlineData("log")]
    public void A_program_renamed_to_an_allowed_extension_is_refused(string extension) => Assert.Null(FileSignatures.Detect(Exe, extension));

    [Fact]
    public void A_real_file_under_the_wrong_extension_is_refused()
    {
        Assert.Null(FileSignatures.Detect(Png, "jpg"));
        Assert.Null(FileSignatures.Detect(Jpeg, "png"));
        Assert.Null(FileSignatures.Detect(Pdf, "png"));
        Assert.Null(FileSignatures.Detect(Png, "txt"));
    }

    [Fact]
    public void Text_with_a_nul_byte_is_binary() => Assert.Null(FileSignatures.Detect([0x68, 0x69, 0x00, 0x21], "txt"));

    [Theory]
    [InlineData("exe")]
    [InlineData("html")]
    [InlineData("svg")]
    [InlineData("")]
    public void An_extension_we_do_not_handle_is_never_accepted(string extension) => Assert.Null(FileSignatures.Detect(Encoding.UTF8.GetBytes("<html></html>"), extension));
}
