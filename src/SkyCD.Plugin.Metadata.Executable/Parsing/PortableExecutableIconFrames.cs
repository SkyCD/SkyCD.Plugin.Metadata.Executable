using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Files.IconResolver;
using SkyCD.Media.Imaging.Conversion;
using SkyCD.Plugin.Metadata.Executable.Models;
using ImageConverter = SkyCD.Media.Imaging.Conversion.Convert;

namespace SkyCD.Plugin.Metadata.Executable.Parsing;

/// <summary>Selects individual frames from the ICO container produced by the resolver.</summary>
internal static class PortableExecutableIconFrames
{
    private const int HeaderSize = 6;
    private const int EntrySize = 16;

    internal readonly record struct Frame(int EntryOffset, int Offset, int Length, int Area, int BitDepth);

    public static IEnumerable<Frame> OrderByPreference(ResolvedIcon icon)
    {
        if (icon.Format != IconFileFormat.Ico)
        {
            return [];
        }

        var data = icon.Data.Span;
        var count = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        var frames = new List<Frame>(count);
        for (var index = 0; index < count; index++)
        {
            var entryOffset = HeaderSize + index * EntrySize;
            var entry = data.Slice(entryOffset, EntrySize);
            var width = entry[0] == 0 ? 256 : entry[0];
            var height = entry[1] == 0 ? 256 : entry[1];
            frames.Add(new Frame(entryOffset,
                (int)BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]),
                (int)BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]),
                width * height, BinaryPrimitives.ReadUInt16LittleEndian(entry[6..])));
        }

        return frames.OrderByDescending(frame => frame.Area).ThenByDescending(frame => frame.BitDepth);
    }

    public static byte[]? TryConvertToPng(ReadOnlyMemory<byte> group, Frame frame)
    {
        // The converter reads the first frame, so give it a single-entry ICO and keep fallback under our control.
        const int payloadOffset = HeaderSize + EntrySize;
        var single = new byte[payloadOffset + frame.Length];
        group.Span[..HeaderSize].CopyTo(single);
        BinaryPrimitives.WriteUInt16LittleEndian(single.AsSpan(4), 1);
        group.Span.Slice(frame.EntryOffset, EntrySize).CopyTo(single.AsSpan(HeaderSize));
        BinaryPrimitives.WriteUInt32LittleEndian(single.AsSpan(HeaderSize + 12), payloadOffset);
        group.Span.Slice(frame.Offset, frame.Length).CopyTo(single.AsSpan(payloadOffset));
        return ImageConverter.TryConvert(single, ImageFormat.Ico, ImageFormat.Png,
            ExecutablePluginOptions.MaximumIconPixels);
    }
}
