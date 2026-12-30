using QRCoder;

namespace KidsPc.Web.Tests;

public class QrTextTests
{
    [Theory]
    [InlineData("https://192.168.1.50:8443")]
    [InlineData("https://192.168.100.100:8443")]
    public void TheDrawingHoldsExactlyTheCode(string url)
    {
        var lines = QrText.Lines(url);

        // Read it back into dark and light squares, as a camera would.
        var dark = lines.SelectMany(line => new[] { line.Select(c => c is '█' or '▀').ToArray(), line.Select(c => c is '█' or '▄').ToArray() }).ToList();
        using var code = new QRCodeGenerator().CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
        var size = code.ModuleMatrix.Count;
        Assert.InRange(dark.Count, size, size + 1);
        for (var row = 0; row < size; row++)
            Assert.Equal(code.ModuleMatrix[row].Cast<bool>(), dark[row]);

        // Four light squares all round, and no larger than a Command Prompt.
        Assert.All(dark.Take(4), row => Assert.DoesNotContain(true, row));
        Assert.All(dark.Skip(size - 4), row => Assert.DoesNotContain(true, row));
        Assert.All(dark, row => Assert.DoesNotContain(true, row[..4].Concat(row[^4..])));
        Assert.All(dark, row => Assert.Equal(size, row.Length));
        Assert.True(lines.Length <= 24 && size <= 80);
    }
}
