using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.Executable.Models;
using SkyCD.SDK.Capabilities.Media;
using Xunit;

namespace SkyCD.Plugin.Metadata.Executable.Tests;

public sealed class ExecutableContentProbeTests
{
    [Theory]
    [InlineData("7F454C46")]
    [InlineData("FEEDFACE")]
    [InlineData("CEFAEDFE")]
    [InlineData("FEEDFACF")]
    [InlineData("CFFAEDFE")]
    [InlineData("CAFEBABE")]
    [InlineData("BEBAFECA")]
    [InlineData("CAFEBABF")]
    [InlineData("BFBAFECA")]
    public void Probe_RecognizesContentAndPreservesPosition(string magic)
    {
        using var stream = new MemoryStream(Convert.FromHexString(magic));
        stream.Position = 2;
        using var input = new MetadataGatheringInput("program", stream);

        Assert.True(new ExecutableMetadataPlugin().IsSupported(input));
        Assert.Equal(2, stream.Position);
    }

    [Theory]
    [InlineData("")]
    [InlineData("7F454C")]
    [InlineData("12345678")]
    public void Probe_RejectsUnrecognizedOrShortContent(string magic)
    {
        using var stream = new MemoryStream(Convert.FromHexString(magic));
        using var input = new MetadataGatheringInput("program.bin", stream);

        Assert.False(new ExecutableMetadataPlugin().IsSupported(input));
    }

    [Theory]
    [InlineData("application/x-executable")]
    [InlineData("application/x-sharedlib")]
    [InlineData("application/x-elf")]
    [InlineData("application/x-mach-binary")]
    public void Probe_RecognizesExecutableMimeTypes(string mimeType)
    {
        using var input = new MetadataGatheringInput { FileName = "program", MimeType = mimeType };
        Assert.True(new ExecutableMetadataPlugin().IsSupported(input));
        Assert.False(new ExecutableIconPlugin().IsSupported(input));
    }

    [Fact]
    public void Probe_RecognizesUnnamedStreamAndSkipsUnavailableStream()
    {
        using var stream = new MemoryStream("\u007fELF"u8.ToArray());
        using var input = new MetadataGatheringInput(stream);
        using var unavailable = new MetadataGatheringInput();
        var plugin = new ExecutableMetadataPlugin();

        Assert.True(plugin.IsSupported(input));
        Assert.False(plugin.IsSupported(unavailable));
    }

    [Fact]
    public async Task Gather_EnforcesSourceLimitBeforeParsing()
    {
        using var stream = new MemoryStream("\u007fELF"u8.ToArray());
        using var input = new MetadataGatheringInput("program.elf", stream);
        var plugin = new ExecutableMetadataPlugin(new ExecutablePluginOptions(maxSourceBytes: 3));
        var values = new System.Collections.Generic.Dictionary<string, object>();

        await plugin.GatherAsync(MetadataTarget.FilePath("program.elf"), values, input, CancellationToken.None);

        Assert.Empty(values);
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public async Task Gather_DoesNotReadLargeMachOCommandBodies()
    {
        var image = new byte[28 + 1024 * 1024];
        BinaryPrimitives.WriteUInt32LittleEndian(image, 0xfeedface);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(4), 7);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(12), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(16), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(20), 1024 * 1024);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(28), 0x777);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(32), 1024 * 1024);
        using var stream = new CountingStream(image);
        var values = await ExecutableGatheringTestInput.GatherAsync(new ExecutableMetadataPlugin(),
            "program", stream, CancellationToken.None);

        Assert.Equal("mach-o", values[ExecutableSchema.Container]);
        Assert.InRange(stream.BytesRead, 1, 1024);
    }

    [Fact]
    public async Task Gather_PreservesPeContractAndPublishesSchemaVersion()
    {
        var values = await ExecutableGatheringTestInput.GatherAsync(new ExecutableMetadataPlugin(),
            "program.exe", new MemoryStream(ExecutableFixtures.Build()), CancellationToken.None);

        Assert.Equal("pe", values[ExecutableSchema.Container]);
        Assert.Equal(2, values[ExecutableSchema.SchemaVersion]);
        Assert.Equal(64, values[ExecutableSchema.Bitness]);
        Assert.Equal("little", values[ExecutableSchema.Endianness]);
        Assert.Equal("skycd.executable.metadata", new ExecutableMetadataPlugin().SourceId);
    }

    private sealed class CountingStream(byte[] image) : MemoryStream(image)
    {
        public int BytesRead { get; private set; }

        public override int Read(Span<byte> buffer)
        {
            var read = base.Read(buffer);
            BytesRead += read;
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = base.Read(buffer, offset, count);
            BytesRead += read;
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await base.ReadAsync(buffer, cancellationToken);
            BytesRead += read;
            return read;
        }
    }
}
