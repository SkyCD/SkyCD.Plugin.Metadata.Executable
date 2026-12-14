using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MetadataExtractor;
using MetadataExtractor.Formats.Ico;
using SkyCD.Plugin.Metadata.Executable.Exceptions;
using SkyCD.Plugin.Metadata.Executable.Models;

namespace SkyCD.Plugin.Metadata.Executable.Parsing;

/// <summary>Reads declared icon dimensions for executable metadata without decoding image payloads.</summary>
internal static class ExecutableIconFacts
{
    /// <summary>An icon directory caps its declared size at 256 pixels, which is what a zero field means.</summary>
    public const int LargestDeclaredSize = 256;

    /// <summary>One icon candidate as the group describes it.</summary>
    public readonly record struct IconCandidate(int ImageIndex, int Width, int Height, int BitCount);

    public static async Task<(int ImageCount, int LargestWidth, int LargestHeight)> ReadAsync(
        ExecutableSource source, ExecutableResources resources, ExecutablePluginOptions options,
        CancellationToken cancellationToken)
    {
        var largestWidth = 0;
        var largestHeight = 0;
        var imageCount = 0;

        foreach (var group in resources.IconGroups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (group.Length > options.MaxIconBytes)
            {
                continue;
            }

            byte[] directory;
            try
            {
                directory = await source.ReadAsync(group.DataOffset, group.Length, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (ExecutableReadException)
            {
                continue;
            }

            var candidates = ParseGroup(directory);
            if (candidates is null || candidates.Count == 0)
            {
                continue;
            }

            imageCount = Math.Max(imageCount, candidates.Count);
            foreach (var candidate in candidates)
            {
                largestWidth = Math.Max(largestWidth, candidate.Width);
                largestHeight = Math.Max(largestHeight, candidate.Height);
            }
        }

        return (imageCount, largestWidth, largestHeight);
    }

    /// <summary>
    /// Reads an icon group through MetadataExtractor: the 14-byte group records are reassembled
    /// into a payload-free ICO directory (declared sizes move over verbatim), so candidate
    /// selection costs no pixel reads. An entry the reader reports with no bytes is skipped the
    /// same way a zero-length group entry used to be; pixel decoding itself stays in SkiaSharp.
    /// </summary>
    internal static List<IconCandidate>? ParseGroup(ReadOnlySpan<byte> directory)
    {
        if (directory.Length < 6)
        {
            return null;
        }

        var count = BitConverter.ToUInt16(directory.Slice(4, 2));
        if (count is 0 or > 256 || directory.Length < 6 + (count * 14))
        {
            return null;
        }

        var ico = new byte[6 + (count * 16)];
        directory[..6].CopyTo(ico);
        for (var index = 0; index < count; index++)
        {
            var entry = directory.Slice(6 + (index * 14), 14);
            var target = ico.AsSpan(6 + (index * 16), 16);
            entry[..8].CopyTo(target);
            entry.Slice(8, 4).CopyTo(target[8..]);
        }

        IReadOnlyList<MetadataExtractor.Directory> directories;
        try
        {
            directories = IcoMetadataReader.ReadMetadata(new MemoryStream(ico));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }

        var candidates = new List<IconCandidate>(directories.Count);
        var imageIndex = 0;
        foreach (var image in directories.OfType<IcoDirectory>())
        {
            imageIndex++;
            if (!TryToInt(image.GetObject(IcoDirectory.TagImageSizeBytes), out var size) || size == 0)
            {
                continue;
            }

            candidates.Add(new IconCandidate(
                imageIndex,
                TryToInt(image.GetObject(IcoDirectory.TagImageWidth), out var width) && width > 0 ? width : LargestDeclaredSize,
                TryToInt(image.GetObject(IcoDirectory.TagImageHeight), out var height) && height > 0 ? height : LargestDeclaredSize,
                TryToInt(image.GetObject(IcoDirectory.TagBitsPerPixel), out var bits) ? bits : 0));
        }

        return candidates;
    }

    private static bool TryToInt(object? value, out int result)
    {
        result = value switch
        {
            int i => i,
            uint u when u <= int.MaxValue => (int)u,
            long l when l is >= int.MinValue and <= int.MaxValue => (int)l,
            ulong ul when ul <= int.MaxValue => (int)ul,
            short s => s,
            ushort us => us,
            byte b => b,
            sbyte sb => sb,
            _ => 0,
        };

        return value is int or uint or long or ulong or short or ushort or byte or sbyte;
    }
}
