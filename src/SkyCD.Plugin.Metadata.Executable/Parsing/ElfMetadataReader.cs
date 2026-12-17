using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.Executable.Exceptions;

namespace SkyCD.Plugin.Metadata.Executable.Parsing;

/// <summary>Reads bounded ELF headers and optional interpreter and GNU build-id records without loading an image.</summary>
internal static class ElfMetadataReader
{
    internal static async Task<Dictionary<string, object>?> ReadAsync(ExecutableSource source, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        byte[] header;
        bool wide;
        bool little;
        try
        {
            var ident = await source.ReadAsync(0, 16, token).ConfigureAwait(false);
            if (ident[0] != 0x7f || ident[1] != 'E' || ident[2] != 'L' || ident[3] != 'F' ||
                ident[4] is not (1 or 2) || ident[5] is not (1 or 2) || ident[6] != 1)
                return null;

            wide = ident[4] == 2;
            little = ident[5] == 1;
            var size = wide ? 64 : 52;
            header = new byte[size];
            ident.CopyTo(header, 0);
            var remainder = await source.ReadAsync(16, size - 16, token).ConfigureAwait(false);
            remainder.CopyTo(header, 16);
            if (Number(header, 20, 4, little) != 1 || Number(header, wide ? 52 : 40, 2, little) != (ulong)size)
                return null;
        }
        catch (ExecutableReadException)
        {
            return null;
        }

        var values = new Dictionary<string, object>
        {
            ["Container"] = "elf",
            ["Architecture"] = Architecture((ushort)Number(header, 18, 2, little)),
            ["Bitness"] = wide ? 64 : 32,
            ["Endianness"] = little ? "little" : "big",
            ["FileType"] = FileType((ushort)Number(header, 16, 2, little)),
            ["ElfAbi"] = Abi(header[7]),
            ["ElfAbiVersion"] = (int)header[8]
        };
        var notes = new NoteBudget();
        var programOffset = Number(header, wide ? 32 : 28, wide ? 8 : 4, little);
        var programSize = Number(header, wide ? 54 : 42, 2, little);
        var programCount = Number(header, wide ? 56 : 44, 2, little);
        var programBase = wide ? 56 : 32;
        // PN_XNUM and extended section counts are deliberately unsupported: header facts still survive.
        if (TableFits(source, programOffset, programSize, programCount, programBase, 256))
        {
            for (ulong i = 0; i < programCount; i++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var entry = await source.ReadAsync((long)(programOffset + i * programSize), programBase, token)
                        .ConfigureAwait(false);
                    var type = Number(entry, 0, 4, little);
                    var offset = Number(entry, wide ? 8 : 4, wide ? 8 : 4, little);
                    var length = Number(entry, wide ? 32 : 16, wide ? 8 : 4, little);
                    if (type == 3 && length is > 0 and <= 4096 && RangeFits(source, offset, length) &&
                        !values.ContainsKey("ElfInterpreter"))
                    {
                        var data = await source.ReadAsync((long)offset, (int)length, token).ConfigureAwait(false);
                        var end = Array.IndexOf(data, (byte)0);
                        if (end > 0)
                            values["ElfInterpreter"] = Encoding.UTF8.GetString(data, 0, end);
                    }
                    else if (type == 4)
                    {
                        await ReadNotesAsync(source, offset, length, little, notes, values, token).ConfigureAwait(false);
                    }
                }
                catch (ExecutableReadException)
                {
                    // An unreadable optional entry must not discard the validated header.
                }
            }
        }

        var sectionOffset = Number(header, wide ? 40 : 32, wide ? 8 : 4, little);
        var sectionSize = Number(header, wide ? 58 : 46, 2, little);
        var sectionCount = Number(header, wide ? 60 : 48, 2, little);
        var sectionBase = wide ? 64 : 40;
        if (!values.ContainsKey("ElfBuildId") && TableFits(source, sectionOffset, sectionSize, sectionCount, sectionBase, 4096))
        {
            for (ulong i = 0; i < sectionCount && !values.ContainsKey("ElfBuildId"); i++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var entry = await source.ReadAsync((long)(sectionOffset + i * sectionSize), sectionBase, token)
                        .ConfigureAwait(false);
                    if (Number(entry, 4, 4, little) == 7)
                    {
                        await ReadNotesAsync(source, Number(entry, wide ? 24 : 16, wide ? 8 : 4, little),
                            Number(entry, wide ? 32 : 20, wide ? 8 : 4, little), little, notes, values, token)
                            .ConfigureAwait(false);
                    }
                }
                catch (ExecutableReadException)
                {
                    // Section notes are optional too, including when the underlying stream is truncated.
                }
            }
        }
        return values;
    }

    private static bool RangeFits(ExecutableSource source, ulong offset, ulong length) =>
        source.Length >= 0 && offset <= (ulong)source.Length && length <= (ulong)source.Length - offset;

    private static bool TableFits(ExecutableSource source, ulong offset, ulong size, ulong count, int minimum, int maximumCount) =>
        offset != 0 && count > 0 && count <= (ulong)maximumCount && size >= (ulong)minimum && size <= 256 &&
        RangeFits(source, offset, size * count);

    private static async Task ReadNotesAsync(ExecutableSource source, ulong offset, ulong length, bool little,
        NoteBudget budget, Dictionary<string, object> values, CancellationToken token)
    {
        if (values.ContainsKey("ElfBuildId") || length == 0 || length > (ulong)(65536 - budget.Bytes) ||
            budget.Records >= 256 || !RangeFits(source, offset, length))
            return;

        // Charge before reading, so even failed reads cannot exceed the combined PT_NOTE/SHT_NOTE budget.
        budget.Bytes += (int)length;
        var data = await source.ReadAsync((long)offset, (int)length, token).ConfigureAwait(false);
        ulong position = 0;
        while (position < length && budget.Records < 256)
        {
            token.ThrowIfCancellationRequested();
            if (length - position < 12)
                return;
            budget.Records++;
            var nameSize = Number(data, (int)position, 4, little);
            var descriptionSize = Number(data, (int)position + 4, 4, little);
            var type = Number(data, (int)position + 8, 4, little);
            var nameStart = position + 12;
            var nameAligned = Align(nameSize);
            var descriptionAligned = Align(descriptionSize);
            if (nameAligned > length - nameStart)
                return;
            var descriptionStart = nameStart + nameAligned;
            if (descriptionAligned > length - descriptionStart)
                return;
            if (type == 3 && nameSize == 4 && descriptionSize is > 0 and <= 256 &&
                data[(int)nameStart] == 'G' && data[(int)nameStart + 1] == 'N' &&
                data[(int)nameStart + 2] == 'U' && data[(int)nameStart + 3] == 0)
            {
                values["ElfBuildId"] = Convert.ToHexString(data.AsSpan((int)descriptionStart, (int)descriptionSize)).ToLowerInvariant();
                return;
            }
            position = descriptionStart + descriptionAligned;
        }
    }

    private static ulong Align(ulong size) => (size + 3) & ~3UL;

    private static ulong Number(byte[] data, int offset, int size, bool little)
    {
        ulong value = 0;
        for (var i = 0; i < size; i++)
            value = (value << 8) | data[offset + (little ? size - 1 - i : i)];
        return value;
    }

    private static string Architecture(ushort machine) => machine switch
    {
        3 => "x86",
        62 => "x64",
        40 => "arm",
        183 => "arm64",
        20 => "ppc",
        21 => "ppc64",
        243 => "riscv",
        22 => "s390",
        50 => "ia64",
        _ => $"0x{machine:x4}"
    };

    private static string FileType(ushort type) => type switch
    {
        1 => "relocatable",
        2 => "executable",
        3 => "shared-object",
        4 => "core",
        _ => $"0x{type:x4}"
    };

    private static string Abi(byte abi) => abi switch
    {
        0 => "sysv",
        1 => "hpux",
        2 => "netbsd",
        3 => "linux",
        6 => "solaris",
        7 => "aix",
        8 => "irix",
        9 => "freebsd",
        10 => "tru64",
        11 => "modesto",
        12 => "openbsd",
        13 => "openvms",
        14 => "nsk",
        15 => "aros",
        16 => "fenixos",
        17 => "cloudabi",
        18 => "openvos",
        64 => "arm-eabi",
        97 => "arm",
        255 => "standalone",
        _ => $"0x{abi:x2}"
    };

    private sealed class NoteBudget
    {
        internal int Bytes;
        internal int Records;
    }
}
