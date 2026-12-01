using System.Collections;
using QRCoder;

namespace Pulsar.Core;

/// <summary>
/// Rendered BGRA32 QR pixel buffer with pure black (#000000) modules on a pure white (#FFFFFF)
/// background and an ISO/IEC 18004 4-module white quiet zone on every side.
/// </summary>
public sealed record QrPixelBuffer(
    int Width,
    int Height,
    int TotalModules,
    int PixelsPerModule,
    int QuietZoneModules,
    byte[] BgraPixels);

/// <summary>
/// Standards-compliant ISO/IEC 18004 QR Code encoder backed by QRCoder.
/// Generates Byte-mode UTF-8 QR codes with ECC Level M, automatic optimal mask selection,
/// a 4-module white quiet zone on all four sides, and integer-scaled crisp pixel output.
/// </summary>
public static class QrCodeEncoder
{
    public const int QuietZoneModules = 4;
    public const int DefaultMinPixelDimension = 400;

    /// <summary>
    /// Encodes the payload into a square boolean module matrix (true = black, false = white),
    /// including a 4-module white quiet zone on every side.
    /// </summary>
    public static bool[,] Encode(string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);

        using var generator = new QRCodeGenerator();
        using QRCodeData qrData = generator.CreateQrCode(
            text,
            QRCodeGenerator.ECCLevel.M,
            forceUtf8: true,
            utf8BOM: false,
            eciMode: QRCodeGenerator.EciMode.Default);

        List<BitArray> rows = qrData.ModuleMatrix;
        int size = rows.Count;
        bool[,] matrix = new bool[size, size];
        for (int r = 0; r < size; r++)
        {
            BitArray row = rows[r];
            for (int c = 0; c < size; c++)
                matrix[r, c] = row[c];
        }

        return matrix;
    }

    /// <summary>
    /// Renders the payload into a pure black-on-white BGRA32 pixel buffer with exact integer
    /// pixels per module, at least <paramref name="minPixelDimension"/> × <paramref name="minPixelDimension"/>
    /// pixels, and a full 4-module white quiet zone on every side.
    /// </summary>
    public static QrPixelBuffer RenderBgra32(string text, int minPixelDimension = DefaultMinPixelDimension)
    {
        if (minPixelDimension < 64)
            throw new ArgumentOutOfRangeException(nameof(minPixelDimension), "Minimum pixel dimension must be at least 64.");

        bool[,] matrix = Encode(text);
        int totalModules = matrix.GetLength(0);
        int pixelsPerModule = Math.Max(1, (int)Math.Ceiling((double)minPixelDimension / totalModules));
        int dim = totalModules * pixelsPerModule;
        int stride = dim * 4;
        byte[] pixels = new byte[stride * dim];

        // Pure white (#FFFFFF, BGRA = 255,255,255,255) background and quiet zone
        Array.Fill(pixels, (byte)255);

        for (int r = 0; r < totalModules; r++)
        {
            int py0 = r * pixelsPerModule;
            for (int c = 0; c < totalModules; c++)
            {
                if (!matrix[r, c]) continue;
                int px0 = c * pixelsPerModule;
                for (int dy = 0; dy < pixelsPerModule; dy++)
                {
                    int rowOff = (py0 + dy) * stride;
                    for (int dx = 0; dx < pixelsPerModule; dx++)
                    {
                        int off = rowOff + (px0 + dx) * 4;
                        pixels[off] = 0x00;     // B
                        pixels[off + 1] = 0x00; // G
                        pixels[off + 2] = 0x00; // R
                        pixels[off + 3] = 0xFF; // A
                    }
                }
            }
        }

        return new QrPixelBuffer(dim, dim, totalModules, pixelsPerModule, QuietZoneModules, pixels);
    }
}
