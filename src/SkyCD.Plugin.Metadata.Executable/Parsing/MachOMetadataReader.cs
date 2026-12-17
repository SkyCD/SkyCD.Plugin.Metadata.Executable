using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.Executable.Exceptions;

namespace SkyCD.Plugin.Metadata.Executable.Parsing;

/// <summary>Bounded Mach-O header facts. UUIDs use 32 lowercase hexadecimal digits in file byte order.</summary>
internal static class MachOMetadataReader
{
    internal static async Task<Dictionary<string, object>?> ReadAsync(ExecutableSource source, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (source.Length < 4)
            return null;

        try
        {
            var magic = await source.ReadAsync(0, 4, token).ConfigureAwait(false);
            var kind = Identify(magic);
            if (kind is null)
                return null;
            return kind.Value.Fat
                ? await ReadFatAsync(source, kind.Value, token).ConfigureAwait(false)
                : await ReadThinAsync(source, 0, (ulong)source.Length, null, token).ConfigureAwait(false);
        }
        catch (ExecutableReadException)
        {
            return null;
        }
    }

    private static async Task<Dictionary<string, object>?> ReadThinAsync(ExecutableSource source,
        ulong start, ulong length, uint? expectedCpu, CancellationToken token)
    {
        if (!Contains(0, 4, length))
            return null;
        var magic = await source.ReadAsync((long)start, 4, token).ConfigureAwait(false);
        var kind = Identify(magic);
        if (kind is null || kind.Value.Fat)
            return null;
        var format = kind.Value;
        var headerSize = format.Wide ? 32 : 28;
        if (!Contains(0, (ulong)headerSize, length))
            return null;
        var header = await source.ReadAsync((long)start, headerSize, token).ConfigureAwait(false);
        var cpu = U32(header, 4, format.Little);
        if (expectedCpu.HasValue && cpu != expectedCpu.Value)
            return null;
        var count = U32(header, 16, format.Little);
        var commandBytes = U32(header, 20, format.Little);
        if (count > 512 || commandBytes > 1024 * 1024 || count * 8 > commandBytes ||
            !Contains((ulong)headerSize, commandBytes, length))
            return null;

        var values = new Dictionary<string, object>
        {
            ["Container"] = "mach-o",
            ["Architecture"] = Architecture(cpu),
            ["Bitness"] = format.Wide ? 64 : 32,
            ["Endianness"] = format.Little ? "little" : "big",
            ["FileType"] = FileType(U32(header, 12, format.Little)),
            ["MachOHasCodeSignature"] = false
        };
        ulong cursor = (ulong)headerSize;
        var end = cursor + commandBytes;
        for (uint index = 0; index < count; index++)
        {
            token.ThrowIfCancellationRequested();
            if (!Contains(cursor, 8, end))
                return null;
            var prefix = await source.ReadAsync((long)(start + cursor), 8, token).ConfigureAwait(false);
            var command = U32(prefix, 0, format.Little);
            var size = U32(prefix, 4, format.Little);
            if (size < 8 || size % (format.Wide ? 8 : 4) != 0 || !Contains(cursor, size, end))
                return null;
            var needed = command switch
            {
                0x1b or 0x32 => 24,
                0x1d or 0x24 or 0x25 or 0x2f or 0x30 => 16,
                _ => 8
            };
            if (size < needed)
                return null;
            // Only the fixed header is fetched, even when a command declares a very large body.
            if (needed > 8)
            {
                var tail = await source.ReadAsync((long)(start + cursor + 8), needed - 8, token).ConfigureAwait(false);
                var full = new byte[needed];
                prefix.CopyTo(full, 0);
                tail.CopyTo(full, 8);
                prefix = full;
            }
            switch (command)
            {
                case 0x32: // LC_BUILD_VERSION; tool entries are range-validated, not read.
                    var tools = U32(prefix, 20, format.Little);
                    if (24UL + 8UL * tools != size)
                        return null;
                    if (!AddVersion(values, Platform(U32(prefix, 8, format.Little)),
                        U32(prefix, 12, format.Little), U32(prefix, 16, format.Little)))
                        return null;
                    break;
                case 0x24: // LC_VERSION_MIN_MACOSX
                case 0x25: // LC_VERSION_MIN_IPHONEOS
                case 0x2f: // LC_VERSION_MIN_TVOS
                case 0x30: // LC_VERSION_MIN_WATCHOS
                    if (size != 16 || !AddVersion(values, command switch
                    {
                        0x24 => "macos",
                        0x25 => "ios",
                        0x2f => "tvos",
                        _ => "watchos"
                    }, U32(prefix, 8, format.Little), U32(prefix, 12, format.Little)))
                        return null;
                    break;
                case 0x1b: // LC_UUID
                    if (size != 24 || !AddShared(values, "MachOUuid",
                        Convert.ToHexString(prefix.AsSpan(8, 16)).ToLowerInvariant()))
                        return null;
                    break;
                case 0x1d: // LC_CODE_SIGNATURE: validate payload range without reading signature content.
                    var offset = U32(prefix, 8, format.Little);
                    var bytes = U32(prefix, 12, format.Little);
                    if (size != 16 || bytes == 0 || offset < end || !Contains(offset, bytes, length))
                        return null;
                    values["MachOHasCodeSignature"] = true;
                    break;
            }
            cursor += size;
        }
        return cursor == end ? values : null;
    }

    private static async Task<Dictionary<string, object>?> ReadFatAsync(ExecutableSource source,
        Format format, CancellationToken token)
    {
        var header = await source.ReadAsync(0, 8, token).ConfigureAwait(false);
        var count = U32(header, 4, format.Little);
        if (count == 0 || count > 32)
            return null;
        var entrySize = format.Wide ? 32 : 20;
        var tableEnd = 8UL + count * (ulong)entrySize;
        var length = (ulong)source.Length;
        if (tableEnd > length)
            return null;
        var slices = new List<(uint Cpu, ulong Offset, ulong Size)>();
        for (uint index = 0; index < count; index++)
        {
            var entry = await source.ReadAsync(8 + (long)index * entrySize, entrySize, token).ConfigureAwait(false);
            var offset = format.Wide ? U64(entry, 8, format.Little) : U32(entry, 8, format.Little);
            var size = format.Wide ? U64(entry, 16, format.Little) : U32(entry, 12, format.Little);
            var alignment = U32(entry, format.Wide ? 24 : 16, format.Little);
            if (size < 28 || offset < tableEnd || !Contains(offset, size, length) || alignment >= 64 ||
                offset % (1UL << (int)alignment) != 0 || (format.Wide && U32(entry, 28, format.Little) != 0))
                return null;
            foreach (var previous in slices)
            {
                if (offset < previous.Offset + previous.Size && previous.Offset < offset + size)
                    return null;
            }
            slices.Add((U32(entry, 0, format.Little), offset, size));
        }

        Dictionary<string, object>? shared = null;
        var architectures = new List<string>();
        foreach (var slice in slices)
        {
            token.ThrowIfCancellationRequested();
            var values = await ReadThinAsync(source, slice.Offset, slice.Size, slice.Cpu, token).ConfigureAwait(false);
            if (values is null)
                return null; // One damaged slice invalidates the entire universal container.
            var architecture = (string)values["Architecture"];
            if (!architectures.Contains(architecture))
                architectures.Add(architecture);
            if (shared is null)
                shared = new Dictionary<string, object>(values);
            else
            {
                foreach (var key in new List<string>(shared.Keys))
                {
                    if (!values.TryGetValue(key, out var value) || !Equals(shared[key], value))
                        shared.Remove(key);
                }
            }
        }
        shared!["Container"] = "mach-o-universal";
        shared["Architecture"] = string.Join(",", architectures);
        shared["MachOSliceCount"] = (int)count;
        return shared;
    }

    private static bool Contains(ulong offset, ulong size, ulong length) =>
        offset <= length && size <= length - offset;

    private static bool AddShared(Dictionary<string, object> values, string key, object value)
    {
        if (values.TryGetValue(key, out var existing))
            return Equals(existing, value);
        values[key] = value;
        return true;
    }

    private static bool AddVersion(Dictionary<string, object> values, string platform, uint minimum, uint sdk) =>
        AddShared(values, "MachOPlatform", platform) &&
        AddShared(values, "MachOMinimumOs", Version(minimum)) &&
        AddShared(values, "MachOSdkVersion", Version(sdk));

    private static string Version(uint value) =>
        string.Create(CultureInfo.InvariantCulture, $"{value >> 16}.{(value >> 8) & 255}.{value & 255}");

    private static string Architecture(uint cpu) => cpu switch
    {
        7 => "x86",
        0x01000007 => "x64",
        12 => "arm",
        0x0100000c => "arm64",
        18 => "ppc",
        0x01000012 => "ppc64",
        _ => Hex(cpu)
    };

    private static string FileType(uint type) => type switch
    {
        1 => "object",
        2 => "executable",
        3 => "fvmlib",
        4 => "core",
        5 => "preload",
        6 => "dylib",
        7 => "dylinker",
        8 => "bundle",
        9 => "dylib-stub",
        10 => "dsym",
        11 => "kext-bundle",
        12 => "fileset",
        _ => Hex(type)
    };

    private static string Platform(uint platform) => platform switch
    {
        1 => "macos",
        2 => "ios",
        3 => "tvos",
        4 => "watchos",
        5 => "bridgeos",
        6 => "maccatalyst",
        7 => "ios-simulator",
        8 => "tvos-simulator",
        9 => "watchos-simulator",
        10 => "driverkit",
        11 => "visionos",
        12 => "visionos-simulator",
        _ => Hex(platform)
    };

    private static string Hex(uint value) => "0x" + value.ToString("x8", CultureInfo.InvariantCulture);
    private static uint U32(byte[] data, int offset, bool little) => little
        ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4))
        : BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
    private static ulong U64(byte[] data, int offset, bool little) => little
        ? BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(offset, 8))
        : BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(offset, 8));

    private readonly record struct Format(bool Fat, bool Wide, bool Little);
    private static Format? Identify(byte[] magic) => BinaryPrimitives.ReadUInt32BigEndian(magic) switch
    {
        0xfeedface => new(false, false, false),
        0xcefaedfe => new(false, false, true),
        0xfeedfacf => new(false, true, false),
        0xcffaedfe => new(false, true, true),
        0xcafebabe => new(true, false, false),
        0xbebafeca => new(true, false, true),
        0xcafebabf => new(true, true, false),
        0xbfbafeca => new(true, true, true),
        _ => null
    };
}
