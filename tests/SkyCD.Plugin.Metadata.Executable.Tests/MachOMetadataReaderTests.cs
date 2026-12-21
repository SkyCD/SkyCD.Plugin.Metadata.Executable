using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.Executable.Parsing;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Metadata.Executable.Tests;

public sealed class MachOMetadataReaderTests
{
    [Theory]
    [InlineData(false, false, 7u, "x86")]
    [InlineData(false, true, 12u, "arm")]
    [InlineData(true, false, 0x01000007u, "x64")]
    [InlineData(true, true, 0x0100000cu, "arm64")]
    [InlineData(false, false, 18u, "ppc")]
    [InlineData(true, false, 0x01000012u, "ppc64")]
    [InlineData(false, true, 0x1234u, "0x00001234")]
    public async Task Thin_RecognizesClassesEndiansAndArchitectures(bool wide, bool little, uint cpu, string name)
    {
        var values = await Gather(Thin(wide, little, cpu));
        Assert.Equal("mach-o", values["Container"]);
        Assert.Equal(name, values["Architecture"]);
        Assert.Equal(wide ? 64 : 32, values["Bitness"]);
        Assert.Equal(little ? "little" : "big", values["Endianness"]);
        Assert.Equal("executable", values["FileType"]);
        Assert.Equal(false, values["MachOHasCodeSignature"]);
        Assert.DoesNotContain("MachOMinimumOs", values.Keys);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Thin_ReadsBuildVersionUuidAndValidatedSignature(bool wide, bool little)
    {
        var uuid = Command(0x1b, little, 0x03020100, 0x07060504, 0x0b0a0908, 0x0f0e0d0c);
        // UUID bytes do not depend on header endianness.
        for (var index = 0; index < 16; index++)
            uuid[8 + index] = (byte)index;
        var values = await Gather(Thin(wide, little, 7, commands:
        [BuildVersion(little), uuid, Command(0x1d, little, 120, 8)], payloadLength: 128));
        Assert.Equal("macos", values["MachOPlatform"]);
        Assert.Equal("13.2.0", values["MachOMinimumOs"]);
        Assert.Equal("14.1.3", values["MachOSdkVersion"]);
        Assert.Equal("000102030405060708090a0b0c0d0e0f", values["MachOUuid"]);
        Assert.Equal(true, values["MachOHasCodeSignature"]);
    }

    [Theory]
    [InlineData(0x24u, "macos")]
    [InlineData(0x25u, "ios")]
    [InlineData(0x2fu, "tvos")]
    [InlineData(0x30u, "watchos")]
    public async Task Thin_ReadsLegacyMinimumVersions(uint command, string platform)
    {
        var values = await Gather(Thin(commands: [Command(command, true, 0x0d0200, 0x0e0103)]));
        Assert.Equal(platform, values["MachOPlatform"]);
        Assert.Equal("13.2.0", values["MachOMinimumOs"]);
        Assert.Equal("14.1.3", values["MachOSdkVersion"]);
    }

    [Theory]
    [InlineData(2u, "ios")]
    [InlineData(6u, "maccatalyst")]
    [InlineData(7u, "ios-simulator")]
    [InlineData(11u, "visionos")]
    [InlineData(0xffu, "0x000000ff")]
    public async Task Thin_MapsBuildPlatforms(uint platform, string expected)
    {
        var values = await Gather(Thin(commands: [BuildVersion(true, platform)]));
        Assert.Equal(expected, values["MachOPlatform"]);
    }

    [Theory]
    [InlineData(1u, "object")]
    [InlineData(4u, "core")]
    [InlineData(6u, "dylib")]
    [InlineData(8u, "bundle")]
    [InlineData(99u, "0x00000063")]
    public async Task Thin_MapsFileTypes(uint type, string expected)
    {
        var image = Thin();
        Put32(image, 12, type, true);
        Assert.Equal(expected, (await Gather(image))["FileType"]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Fat_RecognizesBothTableClassesAndEndians(bool wide, bool little)
    {
        var image = Fat(wide, little, (7, Thin(false, true, 7)), (0x0100000c, Thin(true, false, 0x0100000c)));
        var values = await Gather(image);
        Assert.Equal("mach-o-universal", values["Container"]);
        Assert.Equal("x86,arm64", values["Architecture"]);
        Assert.Equal(2, values["MachOSliceCount"]);
        Assert.Equal("executable", values["FileType"]);
        Assert.Equal(false, values["MachOHasCodeSignature"]);
        Assert.DoesNotContain("Bitness", values.Keys);
        Assert.DoesNotContain("Endianness", values.Keys);
    }

    [Fact]
    public async Task Fat_PublishesOnlyFieldsSharedByEverySlice()
    {
        var first = Thin(cpu: 7, commands: [BuildVersion(true), Command(0x1d, true, 128, 8)], payloadLength: 136);
        var second = Thin(cpu: 12, commands: [BuildVersion(true)]);
        var values = await Gather(Fat(false, false, (7, first), (12, second)));
        Assert.Equal("13.2.0", values["MachOMinimumOs"]);
        Assert.Equal("macos", values["MachOPlatform"]);
        Assert.Equal(32, values["Bitness"]);
        Assert.DoesNotContain("MachOHasCodeSignature", values.Keys);

        values = await Gather(Fat(false, false, (7, first), (12, Thin(cpu: 12))));
        Assert.DoesNotContain("MachOMinimumOs", values.Keys);
        Assert.DoesNotContain("MachOPlatform", values.Keys);
        Assert.DoesNotContain("MachOSdkVersion", values.Keys);

        values = await Gather(Fat(false, false, (7, first), (12, Thin(cpu: 12,
            commands: [BuildVersion(true, minimum: 0x0c0000)]))));
        Assert.DoesNotContain("MachOMinimumOs", values.Keys);
        Assert.Equal("14.1.3", values["MachOSdkVersion"]);
    }

    [Fact]
    public async Task Fat_DeduplicatesArchitectureAndOmitsMissingUuid()
    {
        var uuid = Command(0x1b, true, 1, 2, 3, 4);
        var values = await Gather(Fat(true, true,
            (7, Thin(commands: [uuid])), (7, Thin()), (7, Thin(commands: [uuid]))));
        Assert.Equal("x86", values["Architecture"]);
        Assert.Equal(3, values["MachOSliceCount"]);
        Assert.DoesNotContain("MachOUuid", values.Keys);
    }

    [Fact]
    public async Task Reader_NonformatAndEveryTruncatedHeaderReturnNull()
    {
        Assert.Null(await Read("not mach-o"u8.ToArray()));
        foreach (var wide in new[] { false, true })
            foreach (var little in new[] { false, true })
            {
                var image = Thin(wide, little);
                for (var length = 0; length < image.Length; length++)
                    Assert.Null(await Read(image[..length]));
            }
        var commands = Thin(commands: [BuildVersion(true)]);
        Assert.Null(await Read(commands[..^1]));
    }

    [Fact]
    public async Task Thin_RejectsInvalidCommandSizesCountsAndDeclaredBytes()
    {
        foreach (var size in new uint[] { 0, 4, 9, 12, 32, uint.MaxValue })
        {
            var image = Thin(commands: [BuildVersion(true)]);
            Put32(image, 32, size, true);
            Assert.Null(await Read(image));
        }
        foreach (var count in new uint[] { 0, 2, 513, uint.MaxValue })
        {
            var image = Thin(commands: [BuildVersion(true)]);
            Put32(image, 16, count, true);
            Assert.Null(await Read(image));
        }
        foreach (var size in new uint[] { 0, 8, 25, 1024 * 1024 + 1, uint.MaxValue })
        {
            var image = Thin(commands: [BuildVersion(true)]);
            Put32(image, 20, size, true);
            Assert.Null(await Read(image));
        }
        // An unknown command still has to obey the class-specific alignment.
        Assert.Null(await Read(Thin(true, commands: [Command(0x777, true, 1)])));
        var tools = Thin(commands: [BuildVersion(true)]);
        Put32(tools, 48, uint.MaxValue, true);
        Assert.Null(await Read(tools));
    }

    [Fact]
    public async Task Thin_AcceptsBoundedUnknownCommandsAndBuildToolsWithoutParsingBodies()
    {
        var unknown = new byte[1024 * 1024];
        Put32(unknown, 0, 0x777, true);
        Put32(unknown, 4, (uint)unknown.Length, true);
        Assert.NotNull(await Read(Thin(commands: [unknown])));
        var commands = Enumerable.Range(0, 512).Select(_ => Command(0x777, true)).ToArray();
        Assert.NotNull(await Read(Thin(commands: commands)));
        Assert.NotNull(await Read(Thin(commands: [Command(0x32, true, 1, 0x0d0200, 0x0e0103, 1, 3, 1)])));
    }

    [Fact]
    public async Task Thin_RejectsInvalidSignatureRangesAndConflictingVersions()
    {
        foreach (var range in new[] { (0u, 8u), (128u, 0u), (128u, 9u), (uint.MaxValue, 8u) })
            Assert.Null(await Read(Thin(commands: [Command(0x1d, true, range.Item1, range.Item2)], payloadLength: 136)));
        Assert.Null(await Read(Thin(commands: [BuildVersion(true), BuildVersion(true, minimum: 0x0c0000)])));
        Assert.Null(await Read(Thin(commands: [Command(0x1b, true, 1, 2)])));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Fat_RejectsTruncationBadTablesBoundsOverlapAndCpuMismatch(bool wide, bool little)
    {
        byte[] Valid() => Fat(wide, little, (7, Thin()), (12, Thin(cpu: 12)));
        var entrySize = wide ? 32 : 20;
        var valid = Valid();
        Assert.Null(await Read(valid[..(8 + 2 * entrySize - 1)]));
        Assert.Null(await Read(valid[..^1]));
        foreach (var count in new uint[] { 0, 33, uint.MaxValue })
        {
            var image = Valid();
            Put32(image, 4, count, little);
            Assert.Null(await Read(image));
        }
        foreach (var offset in new ulong[] { 0, 8, 16, (ulong)valid.Length, ulong.MaxValue })
        {
            var image = Valid();
            PutFatNumber(image, 16, offset, wide, little);
            Assert.Null(await Read(image));
        }
        foreach (var size in new ulong[] { 0, 27, (ulong)valid.Length, ulong.MaxValue })
        {
            var image = Valid();
            PutFatNumber(image, wide ? 24 : 20, size, wide, little);
            Assert.Null(await Read(image));
        }
        var overlap = Valid();
        PutFatNumber(overlap, 8 + entrySize + 8, 128, wide, little);
        Assert.Null(await Read(overlap));
        var mismatch = Valid();
        Put32(mismatch, 8, 18, little);
        Assert.Null(await Read(mismatch));
        var alignment = Valid();
        Put32(alignment, wide ? 32 : 24, 64, little);
        Assert.Null(await Read(alignment));
        var damaged = Valid();
        Put32(damaged, 256 + 16, 513, true);
        Assert.Null(await Read(damaged));
        var nested = Fat(wide, little, (7, Fat(false, false, (7, Thin()))));
        Assert.Null(await Read(nested));
    }

    [Fact]
    public async Task Fat_AcceptsMaximumSliceCountAndSharedOptionalFacts()
    {
        var uuid = Command(0x1b, true, 1, 2, 3, 4);
        var slice = Thin(commands: [BuildVersion(true), uuid, Command(0x1d, true, 128, 8)], payloadLength: 136);
        var slices = Enumerable.Range(0, 32).Select(_ => (7u, slice)).ToArray();
        var values = await Gather(Fat(true, false, slices));
        Assert.Equal(32, values["MachOSliceCount"]);
        Assert.Equal("x86", values["Architecture"]);
        Assert.Equal(true, values["MachOHasCodeSignature"]);
        Assert.Equal("13.2.0", values["MachOMinimumOs"]);
        Assert.Equal("01000000020000000300000004000000", values["MachOUuid"]);
    }

    [Fact]
    public async Task Fat_SignatureOffsetCannotEscapeSelectedSlice()
    {
        var first = Thin(commands: [Command(0x1d, true, 128, 8)]);
        Assert.Null(await Read(Fat(false, false, (7, first), (12, Thin(cpu: 12)))));
    }

    [Fact]
    public async Task Reader_TruncatedBackingStreamReturnsNull()
    {
        var bytes = Thin()[..^1];
        using var stream = new ByteArrayMetadataStream(bytes);
        using var input = new MetadataGatheringInput("fixture.exe", stream);
        Assert.Null(await MachOMetadataReader.ReadAsync(new ExecutableSource(input, 128), CancellationToken.None));
    }

    [Fact]
    public async Task Reader_AndPublicGatherObserveCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Read([], cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Gather(Thin(), cancellation.Token));
    }

    private static Task<Dictionary<string, object>> Gather(byte[] bytes, CancellationToken token = default) =>
        ExecutableGatheringTestInput.GatherAsync(new ExecutableMetadataPlugin(), "fixture.exe",
            new ByteArrayMetadataStream(bytes), token);

    private static async Task<Dictionary<string, object>?> Read(byte[] bytes, CancellationToken token = default)
    {
        using var stream = new ByteArrayMetadataStream(bytes);
        using var input = new MetadataGatheringInput("fixture.exe", stream);
        return await MachOMetadataReader.ReadAsync(new ExecutableSource(input, bytes.Length), token);
    }

    private static byte[] Thin(bool wide = false, bool little = true, uint cpu = 7,
        byte[][]? commands = null, int payloadLength = 0)
    {
        commands ??= [];
        var headerSize = wide ? 32 : 28;
        var commandSize = commands.Sum(command => command.Length);
        var image = new byte[Math.Max(headerSize + commandSize, payloadLength)];
        Put32(image, 0, wide ? 0xfeedfacf : 0xfeedface, little);
        Put32(image, 4, cpu, little);
        Put32(image, 8, 3, little);
        Put32(image, 12, 2, little);
        Put32(image, 16, (uint)commands.Length, little);
        Put32(image, 20, (uint)commandSize, little);
        var offset = headerSize;
        foreach (var command in commands)
        {
            command.CopyTo(image, offset);
            offset += command.Length;
        }
        return image;
    }

    private static byte[] Command(uint command, bool little, params uint[] fields)
    {
        var bytes = new byte[8 + 4 * fields.Length];
        Put32(bytes, 0, command, little);
        Put32(bytes, 4, (uint)bytes.Length, little);
        for (var index = 0; index < fields.Length; index++)
            Put32(bytes, 8 + 4 * index, fields[index], little);
        return bytes;
    }

    private static byte[] BuildVersion(bool little, uint platform = 1, uint minimum = 0x0d0200) =>
        Command(0x32, little, platform, minimum, 0x0e0103, 0);

    private static byte[] Fat(bool wide, bool little, params (uint Cpu, byte[] Bytes)[] slices)
    {
        var offsets = new int[slices.Length];
        var end = ((8 + slices.Length * (wide ? 32 : 20) + 127) / 128) * 128;
        for (var index = 0; index < slices.Length; index++)
        {
            offsets[index] = end;
            end += ((slices[index].Bytes.Length + 127) / 128) * 128;
        }
        var image = new byte[offsets[^1] + slices[^1].Bytes.Length];
        Put32(image, 0, wide ? 0xcafebabf : 0xcafebabe, little);
        Put32(image, 4, (uint)slices.Length, little);
        for (var index = 0; index < slices.Length; index++)
        {
            var entry = 8 + index * (wide ? 32 : 20);
            Put32(image, entry, slices[index].Cpu, little);
            Put32(image, entry + 4, 3, little);
            PutFatNumber(image, entry + 8, (ulong)offsets[index], wide, little);
            PutFatNumber(image, entry + (wide ? 16 : 12), (ulong)slices[index].Bytes.Length, wide, little);
            Put32(image, entry + (wide ? 24 : 16), 7, little);
            slices[index].Bytes.CopyTo(image, offsets[index]);
        }
        return image;
    }

    private static void PutFatNumber(byte[] bytes, int offset, ulong value, bool wide, bool little)
    {
        if (!wide)
            Put32(bytes, offset, unchecked((uint)value), little);
        else if (little)
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(offset, 8), value);
        else
            BinaryPrimitives.WriteUInt64BigEndian(bytes.AsSpan(offset, 8), value);
    }

    private static void Put32(byte[] bytes, int offset, uint value, bool little)
    {
        if (little)
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), value);
        else
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(offset, 4), value);
    }
}
