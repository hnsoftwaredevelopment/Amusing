using System.Text;
using Amusing.Shared;
using Xunit;

namespace Beheer.Tests;

public class LegacyChoirImageTests
{
    private const string Gif = "R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7";

    [Fact]
    public void PreviewRecognizesBinaryBase64AndDataUrls()
    {
        var expected = $"data:image/gif;base64,{Gif}";
        Assert.Equal(expected, LegacyChoirImage.Preview(Convert.FromBase64String(Gif)));
        Assert.Equal(expected, LegacyChoirImage.Preview(Encoding.UTF8.GetBytes($" {Gif}\r\n")));
        Assert.Equal(expected, LegacyChoirImage.Preview(Encoding.UTF8.GetBytes($"data:image/png;base64,{Gif}")));
    }

    [Theory]
    [InlineData("data:image/svg+xml;base64,PHN2Zy8+")]
    [InlineData("data:image/gif,not-base64")]
    [InlineData("R0lGODlh")]
    [InlineData("invalid image")]
    public void InvalidOrUnsupportedImagesHaveNoPreview(string stored)
        => Assert.Null(LegacyChoirImage.Preview(Encoding.UTF8.GetBytes(stored)));
}
