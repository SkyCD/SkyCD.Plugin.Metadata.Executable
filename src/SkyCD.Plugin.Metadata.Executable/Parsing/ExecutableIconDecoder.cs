using System;
using SkiaSharp;
using SkyCD.Plugin.Metadata.Executable.Exceptions;
using SkyCD.Plugin.Metadata.Executable.Models;

namespace SkyCD.Plugin.Metadata.Executable.Parsing;

/// <summary>Decodes standalone PNG and JPEG icon images.</summary>
internal static class ExecutableIconDecoder
{
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>The start-of-image marker every JPEG file begins with.</summary>
    private static ReadOnlySpan<byte> JpegSignature => [0xFF, 0xD8, 0xFF];

    /// <summary>True when the data starts with a PNG signature or a JPEG start-of-image marker.</summary>
    public static bool HasEncodedImageSignature(ReadOnlySpan<byte> data) => HasPngSignature(data) ||
        (data.Length >= JpegSignature.Length && data[..JpegSignature.Length].SequenceEqual(JpegSignature));

    /// <summary>
    /// Decodes a standalone PNG or JPEG image, such as an <c>.icns</c> payload, an AppImage <c>.DirIcon</c>
    /// or a launcher's icon file. The pixel bound is checked against the header before any raster exists.
    /// </summary>
    public static ExecutableIconImage DecodeEncodedImage(ReadOnlySpan<byte> data, int maximumPixels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumPixels);
        if (!HasEncodedImageSignature(data))
        {
            throw new ExecutableUnsupportedImageEncodingException();
        }

        return DecodeSkiaImage(data, maximumPixels);
    }

    private static bool HasPngSignature(ReadOnlySpan<byte> data) =>
        data.Length >= 8 && data[..8].SequenceEqual(PngSignature);

    /// <summary>
    /// Decodes an encoded PNG or JPEG image through Skia. The pixel bound is checked against the header
    /// dimensions, so a decompression bomb that merely declares a huge image is refused before any raster
    /// exists.
    /// </summary>
    private static ExecutableIconImage DecodeSkiaImage(ReadOnlySpan<byte> data, int maximumPixels)
    {
        using var buffer = SKData.CreateCopy(data.ToArray());
        using var codec = SKCodec.Create(buffer) ??
                          throw new ExecutableUnrecognizedIconImageException();

        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0)
        {
            throw new ExecutableEmptyIconDimensionsException();
        }

        if ((long)info.Width * info.Height > maximumPixels)
        {
            throw new ExecutableIconPixelLimitException();
        }

        var decodeInfo = new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(decodeInfo);
        if (codec.GetPixels(decodeInfo, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            throw new ExecutableIconPixelDecodeException();
        }

        return new ExecutableIconImage(info.Width, info.Height, ToStraightRgba(bitmap));
    }

    /// <summary>
    /// Converts Skia's premultiplied rows into the straight RGBA the icon pipeline and PNG encoding use.
    /// Opaque and fully transparent pixels are copied unchanged, so fully opaque icons round-trip exactly.
    /// </summary>
    private static byte[] ToStraightRgba(SKBitmap bitmap)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;
        var rgba = new byte[width * height * 4];
        var pixels = bitmap.GetPixelSpan();
        for (var row = 0; row < height; row++)
        {
            var source = pixels.Slice(row * bitmap.RowBytes, width * 4);
            var target = rgba.AsSpan(row * width * 4, width * 4);
            for (var column = 0; column < width * 4; column += 4)
            {
                var alpha = source[column + 3];
                if (alpha is 0 or 255)
                {
                    target[column] = alpha == 0 ? (byte)0 : source[column];
                    target[column + 1] = alpha == 0 ? (byte)0 : source[column + 1];
                    target[column + 2] = alpha == 0 ? (byte)0 : source[column + 2];
                }
                else
                {
                    target[column] = Unpremultiply(source[column], alpha);
                    target[column + 1] = Unpremultiply(source[column + 1], alpha);
                    target[column + 2] = Unpremultiply(source[column + 2], alpha);
                }

                target[column + 3] = alpha;
            }
        }

        return rgba;
    }

    private static byte Unpremultiply(byte value, byte alpha) =>
        (byte)Math.Min(255, ((value * 255) + (alpha / 2)) / alpha);
}
