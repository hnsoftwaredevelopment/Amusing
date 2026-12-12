using System.Text;
using SkiaSharp;

namespace Amusing.Shared;

public static class LegacyChoirImage
{
    public const int MaxStoredBytes = 16 * 1024 * 1024;

    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];

    public static string? Preview(byte[]? stored) =>
        Read(stored) is { } image ? $"data:{image.ContentType};base64,{Convert.ToBase64String(image.Bytes)}" : null;

    public static (byte[] Bytes, string ContentType)? Read(byte[]? stored, long maxPixels = long.MaxValue)
    {
        if (stored is null || stored.Length == 0 || stored.Length > MaxStoredBytes)
            return null;

        var bytes = stored;
        var contentType = DetectContentType(bytes);
        if (contentType is null)
        {
            var text = Encoding.UTF8.GetString(bytes).Trim();
            if (text.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                var comma = text.IndexOf(',');
                if (comma < 0 || !text[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
                    return null;
                text = text[(comma + 1)..];
            }

            try
            {
                bytes = Convert.FromBase64String(text);
            }
            catch (FormatException)
            {
                return null;
            }

            contentType = DetectContentType(bytes);
            if (contentType is null)
                return null;
        }

        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0 ||
            (long)codec.Info.Width * codec.Info.Height > maxPixels)
            return null;

        return (bytes, contentType);
    }

    private static string? DetectContentType(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(PngSignature)) return "image/png";
        if (bytes.Length >= 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255) return "image/jpeg";
        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8)) return "image/gif";
        if (bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8)) return "image/webp";
        return null;
    }
}
