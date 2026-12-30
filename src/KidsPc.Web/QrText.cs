using QRCoder;

namespace KidsPc.Web;

/// <summary>Draws a QR code with text, two rows of squares to a line.</summary>
public static class QrText
{
    /// <summary>
    /// The lines, with the light border that a camera needs. Print them in black on white: a filled half of a
    /// character is a dark square.
    /// </summary>
    public static string[] Lines(string text)
    {
        using var generator = new QRCodeGenerator();
        using var code = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var rows = code.ModuleMatrix;
        return [.. Enumerable.Range(0, (rows.Count + 1) / 2).Select(line =>
            string.Concat(Enumerable.Range(0, rows.Count).Select(column =>
                (rows[2 * line][column], 2 * line + 1 < rows.Count && rows[2 * line + 1][column]) switch
                {
                    (true, true) => '█',
                    (true, false) => '▀',
                    (false, true) => '▄',
                    _ => ' ',
                })))];
    }
}
