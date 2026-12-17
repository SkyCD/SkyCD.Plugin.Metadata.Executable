using System;
using System.Buffers.Binary;

namespace SkyCD.Plugin.Metadata.Executable.Parsing;

internal static class ExecutableContainerProbe
{
    public static bool IsElf(ReadOnlySpan<byte> header) =>
        header.Length >= 4 && header[..4].SequenceEqual("\u007fELF"u8);

    public static bool IsMachO(ReadOnlySpan<byte> header) =>
        header.Length >= 4 && BinaryPrimitives.ReadUInt32BigEndian(header) is
            0xFEEDFACE or 0xCEFAEDFE or 0xFEEDFACF or 0xCFFAEDFE or
            0xCAFEBABE or 0xBEBAFECA or 0xCAFEBABF or 0xBFBAFECA;
}
