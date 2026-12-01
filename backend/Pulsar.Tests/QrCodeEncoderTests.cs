using System.Text.Json;
using Pulsar.Core;
using Xunit;
using ZXing;
using ZXing.Common;

namespace Pulsar.Tests;

public sealed class QrCodeEncoderTests
{
    private static string DecodeBgra32WithZxing(QrPixelBuffer buffer)
    {
        // Convert BGRA32 -> RGB24 for ZXing.Net RGBLuminanceSource
        byte[] rgb = new byte[buffer.Width * buffer.Height * 3];
        for (int i = 0, j = 0; i < buffer.BgraPixels.Length; i += 4, j += 3)
        {
            rgb[j] = buffer.BgraPixels[i + 2];     // R
            rgb[j + 1] = buffer.BgraPixels[i + 1]; // G
            rgb[j + 2] = buffer.BgraPixels[i];     // B
        }

        var luminance = new RGBLuminanceSource(rgb, buffer.Width, buffer.Height, RGBLuminanceSource.BitmapFormat.RGB24);
        var bitmap = new BinaryBitmap(new HybridBinarizer(luminance));
        var reader = new MultiFormatReader();
        var hints = new Dictionary<DecodeHintType, object>
        {
            [DecodeHintType.POSSIBLE_FORMATS] = new List<BarcodeFormat> { BarcodeFormat.QR_CODE },
            [DecodeHintType.TRY_HARDER] = true,
            [DecodeHintType.CHARACTER_SET] = "UTF-8"
        };

        Result result = reader.decode(bitmap, hints);
        Assert.NotNull(result);
        Assert.Equal(BarcodeFormat.QR_CODE, result.BarcodeFormat);
        return result.Text;
    }

    [Fact]
    public void PairingQrPayload_RendersCrisp400PlusPureBlackOnWhite_WithFourModuleQuietZone_AndDecodesExactlyWithZxing()
    {
        var payload = new PairingQrPayload(
            V: 1,
            HostId: "11111111-2222-3333-4444-555555555555",
            Address: "192.168.1.42",
            Port: 44312,
            CertSha256: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijk012345",
            InviteSecret: "secret_token_0123456789_ABCDEFGHIJKLMNOPQRSTUVWXYZ",
            ExpiresAt: DateTimeOffset.Parse("2026-12-01T15:00:00Z"));

        string json = JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        QrPixelBuffer buffer = QrCodeEncoder.RenderBgra32(json);

        // 1. Dimensions >= 400x400 and square
        Assert.Equal(buffer.Width, buffer.Height);
        Assert.True(buffer.Width >= 400, $"Expected QR width >= 400 px, got {buffer.Width}");
        Assert.Equal(buffer.TotalModules * buffer.PixelsPerModule, buffer.Width);
        Assert.Equal(4, buffer.QuietZoneModules);

        // 2. Pure black (#000000) or pure white (#FFFFFF) pixels only — zero antialiasing / grey values
        for (int i = 0; i < buffer.BgraPixels.Length; i += 4)
        {
            byte b = buffer.BgraPixels[i];
            byte g = buffer.BgraPixels[i + 1];
            byte r = buffer.BgraPixels[i + 2];
            byte a = buffer.BgraPixels[i + 3];
            Assert.Equal(0xFF, a);
            bool isBlack = r == 0x00 && g == 0x00 && b == 0x00;
            bool isWhite = r == 0xFF && g == 0xFF && b == 0xFF;
            Assert.True(isBlack || isWhite, $"Unexpected non-binary pixel RGB=({r},{g},{b})");
        }

        // 3. Full 4-module pure white quiet zone on all four sides
        int quietPx = buffer.QuietZoneModules * buffer.PixelsPerModule;
        int stride = buffer.Width * 4;
        for (int y = 0; y < buffer.Height; y++)
        {
            for (int x = 0; x < buffer.Width; x++)
            {
                bool inQuietZone =
                    y < quietPx ||
                    y >= buffer.Height - quietPx ||
                    x < quietPx ||
                    x >= buffer.Width - quietPx;
                if (!inQuietZone) continue;

                int off = y * stride + x * 4;
                Assert.Equal(0xFF, buffer.BgraPixels[off]);
                Assert.Equal(0xFF, buffer.BgraPixels[off + 1]);
                Assert.Equal(0xFF, buffer.BgraPixels[off + 2]);
            }
        }

        // 4. Independent ZXing decode must match the exact original JSON string byte-for-byte
        string decoded = DecodeBgra32WithZxing(buffer);
        Assert.Equal(json, decoded);
    }

    [Fact]
    public void QrCodeEncoder_MatrixIncludesFourModuleQuietZoneAndFinderPattern()
    {
        bool[,] matrix = QrCodeEncoder.Encode("{\"v\":1,\"address\":\"10.0.0.5\"}");
        int n = matrix.GetLength(0);
        Assert.Equal(n, matrix.GetLength(1));
        Assert.True(n >= 29); // Version 1 (21) + 8 quiet zone

        // Outer 4-module quiet zone is all false (white)
        for (int i = 0; i < n; i++)
        {
            for (int q = 0; q < 4; q++)
            {
                Assert.False(matrix[q, i]);
                Assert.False(matrix[n - 1 - q, i]);
                Assert.False(matrix[i, q]);
                Assert.False(matrix[i, n - 1 - q]);
            }
        }

        // Top-left 7x7 finder pattern starts at (4,4)
        Assert.True(matrix[4, 4]);
        Assert.True(matrix[4, 10]);
        Assert.True(matrix[10, 4]);
        Assert.True(matrix[7, 7]);
    }
}
