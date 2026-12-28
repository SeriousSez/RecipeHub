using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using PhotoSauce.MagicScaler;

namespace RecipeHub.Api.Services;

internal static class CollectionCover
{
    // One WIC pipeline per worker. Never queue large request bodies behind a busy decoder.
    private static readonly SemaphoreSlim Decoder = new(1, 1);
    public const int MaxBytes = 3 * 1024 * 1024;

    private static bool WithinBudget(int width, int height) =>
        width is > 0 and <= 6000 && height is > 0 and <= 6000 && (long)width * height <= 12_000_000;

    public static bool TryNormalize(string input, out byte[] jpeg)
    {
        jpeg = null;
        if (string.IsNullOrEmpty(input) || input.Length > MaxBytes * 4 / 3 || !Decoder.Wait(0)) return false;
        try
        {
            var bytes = Convert.FromBase64String(input);
            if (bytes.Length < 12) return false;
            var data = bytes.AsSpan();
            if (data.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            {
                var length = StripPngMetadata(data);
                if (length == 0) return false;
                data = data[..length];
            }
            else if (data[0] != 255 || data[1] != 216 || data[2] != 255 || data[^2] != 255 || data[^1] != 217)
                return false;

            var info = ImageFileInfo.Load(data);
            if (info.MimeType is not ("image/jpeg" or "image/png") || info.Frames.Count != 1 ||
                !WithinBudget(info.Frames[0].Width, info.Frames[0].Height)) return false;

            var settings = new ProcessImageSettings {
                ResizeMode = CropScaleMode.Max, Width = 1600, Height = 1600,
                OrientationMode = OrientationMode.Normalize, ColorProfileMode = ColorProfileMode.Ignore,
                MetadataNames = Array.Empty<string>(), MatteColor = System.Drawing.Color.White,
                EncoderOptions = new JpegEncoderOptions(84, ChromaSubsampleMode.Subsample420, false)
            };
            if (!settings.TrySetEncoderFormat("image/jpeg")) return false;
            using var output = new MemoryStream();
            MagicImageProcessor.ProcessImage(data, output, settings);
            if (output.Length is 0 or > MaxBytes) return false;
            jpeg = output.ToArray();
            return true;
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or InvalidOperationException or
            NotSupportedException or ArgumentException or IOException or OverflowException or COMException)
        {
            return false;
        }
        finally { Decoder.Release(); }
    }

    // Drop compressed text and profiles before WIC can inflate them. Keep only the pixel
    // stream, palette and transparency. Reject animation, trailing data and broken framing.
    private static int StripPngMetadata(Span<byte> bytes)
    {
        int written = 8;
        bool pixels = false;
        for (int pos = 8; pos <= bytes.Length - 12;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(bytes[pos..]);
            if (length < 0 || length > bytes.Length - pos - 12) return 0;
            var chunk = bytes.Slice(pos, length + 12);
            var kind = chunk.Slice(4, 4);
            bool end = kind.SequenceEqual("IEND"u8);
            if (pos == 8)
            {
                if (!kind.SequenceEqual("IHDR"u8) || length != 13 ||
                    !WithinBudget(BinaryPrimitives.ReadInt32BigEndian(chunk[8..]),
                                  BinaryPrimitives.ReadInt32BigEndian(chunk[12..]))) return 0;
            }
            else if (kind.SequenceEqual("IDAT"u8)) pixels = true;
            else if (end)
            {
                if (length != 0 || !pixels || pos + 12 != bytes.Length) return 0;
            }
            else if (!kind.SequenceEqual("PLTE"u8) && !kind.SequenceEqual("tRNS"u8))
            {
                if ((kind[0] & 32) == 0 || kind.SequenceEqual("acTL"u8)) return 0;
                pos += chunk.Length;
                continue;
            }
            chunk.CopyTo(bytes[written..]);
            written += chunk.Length;
            if (end) return written;
            pos += chunk.Length;
        }
        return 0;
    }
}
