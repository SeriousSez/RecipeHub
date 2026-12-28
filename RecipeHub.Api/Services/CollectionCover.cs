using System;
using System.IO;
using System.Threading;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace RecipeHub.Api.Services;

internal static class CollectionCover
{
    // Bound decoded memory on the x86 worker, including simultaneous uploads.
    private static readonly SemaphoreSlim Decoder = new(1, 1);
    public const int MaxBytes = 3 * 1024 * 1024;

    public static bool TryNormalize(string input, out byte[] jpeg)
    {
        jpeg = null;
        if (input.Length > MaxBytes * 4 / 3 || !Decoder.Wait(0)) return false;
        try
        {
            var bytes = Convert.FromBase64String(input);
            var options = new DecoderOptions { MaxFrames = 1 };
            if (Image.DetectFormat(bytes).Name is not ("JPEG" or "PNG")) return false;
            var info = Image.Identify(options, bytes);
            if (info.Width < 1 || info.Height < 1 || (long)info.Width * info.Height > 12_000_000 ||
                info.Width > 6000 || info.Height > 6000) return false;

            using var photo = Image.Load<Rgb24>(options, bytes);
            photo.Mutate(x => x.AutoOrient());
            if (photo.Width > 1600 || photo.Height > 1600)
                photo.Mutate(x => x.Resize(new ResizeOptions {
                    Mode = ResizeMode.Max, Size = new Size(1600, 1600), Sampler = KnownResamplers.Bicubic
                }));
            using var output = new MemoryStream();
            photo.Save(output, new JpegEncoder { Quality = 84, SkipMetadata = true });
            if (output.Length > MaxBytes) return false;
            jpeg = output.ToArray();
            return true;
        }
        catch (Exception ex) when (ex is FormatException or ImageFormatException or
            NotSupportedException or ArgumentException or IOException or OverflowException)
        {
            return false;
        }
        finally { Decoder.Release(); }
    }
}
