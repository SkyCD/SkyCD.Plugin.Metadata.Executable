using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Metadata.Executable.Tests;

public sealed class ElfMetadataReaderTests
{
    [Theory]
    [InlineData(false, false, 2, "executable")]
    [InlineData(false, true, 3, "shared-object")]
    [InlineData(true, false, 3, "shared-object")]
    [InlineData(true, true, 2, "executable")]
    public async Task Gather_AllClassesAndByteOrders_PublishesHeaderAndProgramFacts(bool wide, bool little,
        int type, string expectedType)
    {
        var fixture = new ElfFixture(wide, little, type);
        fixture.Interpreter();
        fixture.ProgramNote(BuildNote(little));
        var values = await Gather(fixture.Data);

        Assert.Equal("elf", values["Container"]);
        Assert.Equal(wide ? "x64" : "x86", values["Architecture"]);
        Assert.Equal(wide ? 64 : 32, Assert.IsType<int>(values["Bitness"]));
        Assert.Equal(little ? "little" : "big", values["Endianness"]);
        Assert.Equal(expectedType, values["FileType"]);
        Assert.Equal("linux", values["ElfAbi"]);
        Assert.Equal(2, Assert.IsType<int>(values["ElfAbiVersion"]));
        Assert.Equal("/lib/ld.so", values["ElfInterpreter"]);
        Assert.Equal("01abff", values["ElfBuildId"]);
        Assert.DoesNotContain("IsExecutableImage", values.Keys);
    }

    [Theory]
    [InlineData(3, "x86")]
    [InlineData(62, "x64")]
    [InlineData(40, "arm")]
    [InlineData(183, "arm64")]
    [InlineData(20, "ppc")]
    [InlineData(21, "ppc64")]
    [InlineData(243, "riscv")]
    [InlineData(22, "s390")]
    [InlineData(50, "ia64")]
    [InlineData(4660, "0x1234")]
    public async Task Gather_ArchitectureMapping(int machine, string expected)
    {
        var fixture = new ElfFixture();
        fixture.Put(18, (ulong)machine, 2);
        Assert.Equal(expected, (await Gather(fixture.Data))["Architecture"]);
    }

    [Theory]
    [InlineData(1, "relocatable")]
    [InlineData(4, "core")]
    [InlineData(4660, "0x1234")]
    public async Task Gather_OtherFileTypes(int type, string expected)
    {
        var fixture = new ElfFixture(type: type);
        Assert.Equal(expected, (await Gather(fixture.Data))["FileType"]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Gather_SectionOnlyBuildId(bool wide, bool little)
    {
        var fixture = new ElfFixture(wide, little);
        fixture.SectionNote(BuildNote(little));
        Assert.Equal("01abff", (await Gather(fixture.Data))["ElfBuildId"]);
    }

    [Fact]
    public async Task Gather_UnknownAbiIsHex()
    {
        var fixture = new ElfFixture();
        fixture.Data[7] = 0xab;
        Assert.Equal("0xab", (await Gather(fixture.Data))["ElfAbi"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Gather_EveryTruncatedHeaderProducesNoValues(bool wide)
    {
        var fixture = new ElfFixture(wide);
        for (var length = 0; length < (wide ? 64 : 52); length++)
            Assert.Empty(await Gather(fixture.Data[..length]));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, 0)]
    [InlineData(4, 3)]
    [InlineData(5, 0)]
    [InlineData(5, 3)]
    [InlineData(6, 0)]
    [InlineData(20, 0)]
    [InlineData(52, 0)]
    [InlineData(52, 65)]
    public async Task Gather_InvalidHeaderProducesNoValues(int offset, int value)
    {
        var fixture = new ElfFixture();
        fixture.Data[offset] = (byte)value;
        Assert.Empty(await Gather(fixture.Data));
    }

    [Theory]
    [InlineData(false, 257, 56, 128)]
    [InlineData(false, 65535, 56, 128)]
    [InlineData(false, 1, 55, 128)]
    [InlineData(false, 1, 257, 128)]
    [InlineData(false, 1, 56, 1000)]
    [InlineData(true, 4097, 64, 256)]
    [InlineData(true, 1, 63, 256)]
    [InlineData(true, 1, 257, 256)]
    [InlineData(true, 1, 64, 1000)]
    [InlineData(true, 0, 64, 256)]
    public async Task Gather_InvalidOptionalTableKeepsHeader(bool section, int count, int size, int offset)
    {
        var fixture = new ElfFixture();
        if (section)
            fixture.SectionNote(BuildNote(true));
        else
            fixture.ProgramNote(BuildNote(true));
        fixture.Put(section ? 40 : 32, (ulong)offset, 8);
        fixture.Put(section ? 58 : 54, (ulong)size, 2);
        fixture.Put(section ? 60 : 56, (ulong)count, 2);
        var values = await Gather(fixture.Data);
        Assert.Equal("elf", values["Container"]);
        Assert.DoesNotContain("ElfBuildId", values.Keys);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Gather_WrappingOptionalTableOffsetKeepsHeader(bool section)
    {
        var fixture = new ElfFixture();
        if (section)
            fixture.SectionNote(BuildNote(true));
        else
            fixture.ProgramNote(BuildNote(true));
        fixture.Put(section ? 40 : 32, ulong.MaxValue - 8, 8);
        var values = await Gather(fixture.Data);
        Assert.Equal("elf", values["Container"]);
        Assert.DoesNotContain("ElfBuildId", values.Keys);
    }

    [Fact]
    public async Task Gather_InvalidProgramTableStillAllowsSectionNotes()
    {
        var fixture = new ElfFixture();
        fixture.ProgramNote(BuildNote(true));
        fixture.SectionNote(BuildNote(true));
        fixture.Put(56, 257, 2);
        Assert.Equal("01abff", (await Gather(fixture.Data))["ElfBuildId"]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4097)]
    [InlineData(100000)]
    public async Task Gather_OversizedOrEmptyInterpreterIsOmitted(int length)
    {
        var fixture = new ElfFixture();
        fixture.Interpreter();
        fixture.Put(128 + 32, (ulong)length, 8);
        var values = await Gather(fixture.Data);
        Assert.Equal("elf", values["Container"]);
        Assert.DoesNotContain("ElfInterpreter", values.Keys);
    }

    [Fact]
    public async Task Gather_UnterminatedInterpreterIsOmitted()
    {
        var fixture = new ElfFixture();
        fixture.Interpreter();
        fixture.Data[778] = (byte)'x';
        Assert.DoesNotContain("ElfInterpreter", (await Gather(fixture.Data)).Keys);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task Gather_MalformedNotesKeepHeader(int damage)
    {
        var note = BuildNote(true);
        switch (damage)
        {
            case 0: Put(note, 0, uint.MaxValue, 4, true); break;
            case 1: Put(note, 4, uint.MaxValue, 4, true); break;
            case 2: note = note[..^1]; break; // Missing required descriptor alignment byte.
            case 3: note[15] = 1; break; // GNU owner must terminate.
            case 4: Put(note, 4, 0, 4, true); break;
            case 5: note = note[..8]; break;
        }
        var fixture = new ElfFixture();
        fixture.ProgramNote(note);
        var values = await Gather(fixture.Data);
        Assert.Equal("elf", values["Container"]);
        Assert.DoesNotContain("ElfBuildId", values.Keys);
    }

    [Fact]
    public async Task Gather_NoteAlignmentFindsLaterBuildId()
    {
        var prefix = new byte[20];
        Put(prefix, 0, 1, 4, true);
        Put(prefix, 4, 1, 4, true);
        Put(prefix, 8, 1, 4, true);
        var note = new byte[40];
        prefix.CopyTo(note, 0);
        BuildNote(true).CopyTo(note, 20);
        var fixture = new ElfFixture();
        fixture.ProgramNote(note);
        Assert.Equal("01abff", (await Gather(fixture.Data))["ElfBuildId"]);
    }

    [Fact]
    public async Task Gather_NoteRecordLimitIsSharedAcrossTables()
    {
        var fixture = new ElfFixture();
        fixture.Data = new byte[8192];
        new ElfFixture().Data.CopyTo(fixture.Data, 0);
        fixture.ProgramNote(new byte[256 * 12]);
        fixture.SectionNote(BuildNote(true), 4096);
        Assert.DoesNotContain("ElfBuildId", (await Gather(fixture.Data)).Keys);
    }

    [Fact]
    public async Task Gather_NoteByteBudgetIsSharedAcrossTables()
    {
        var fixture = new ElfFixture();
        fixture.Data = new byte[131072];
        new ElfFixture().Data.CopyTo(fixture.Data, 0);
        // One valid non-GNU note consumes exactly 64KiB; the section note may not be read afterwards.
        var large = new byte[65536];
        Put(large, 4, 65524, 4, true);
        fixture.ProgramNote(large);
        fixture.SectionNote(BuildNote(true), 70000);
        Assert.DoesNotContain("ElfBuildId", (await Gather(fixture.Data)).Keys);
    }

    [Theory]
    [InlineData(257)]
    [InlineData(65537)]
    public async Task Gather_OversizedBuildIdOrNoteIsOmitted(int size)
    {
        var fixture = new ElfFixture();
        fixture.ProgramNote(BuildNote(true));
        if (size == 257)
        {
            fixture.ProgramNote(new byte[276]);
            Put(fixture.Data, 512, 4, 4, true);
            Put(fixture.Data, 516, 257, 4, true);
            Put(fixture.Data, 520, 3, 4, true);
            "GNU\0"u8.CopyTo(fixture.Data.AsSpan(524));
        }
        else
        {
            var larger = new byte[70000];
            fixture.Data.CopyTo(larger, 0);
            fixture.Data = larger;
            fixture.Put(128 + 32, (ulong)size, 8);
        }
        Assert.DoesNotContain("ElfBuildId", (await Gather(fixture.Data)).Keys);
    }

    [Fact]
    public async Task Gather_MaximumBuildIdAndNoteRecordAreAccepted()
    {
        var fixture = new ElfFixture();
        var data = new byte[8192];
        fixture.Data.CopyTo(data, 0);
        fixture.Data = data;
        // The GNU note is record 256 and contains the maximum permitted descriptor.
        var note = new byte[255 * 12 + 272];
        var start = 255 * 12;
        Put(note, start, 4, 4, true);
        Put(note, start + 4, 256, 4, true);
        Put(note, start + 8, 3, 4, true);
        "GNU\0"u8.CopyTo(note.AsSpan(start + 12));
        Array.Fill(note, (byte)0xab, start + 16, 256);
        fixture.ProgramNote(note);
        var expected = string.Empty;
        for (var i = 0; i < 256; i++)
            expected += "ab";
        Assert.Equal(expected, (await Gather(fixture.Data))["ElfBuildId"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Gather_WrappingNoteOffsetKeepsHeader(bool section)
    {
        var fixture = new ElfFixture();
        if (section)
            fixture.SectionNote(BuildNote(true));
        else
            fixture.ProgramNote(BuildNote(true));
        fixture.Put(section ? 280 : 136, ulong.MaxValue, 8);
        var values = await Gather(fixture.Data);
        Assert.Equal("elf", values["Container"]);
        Assert.DoesNotContain("ElfBuildId", values.Keys);
    }

    [Fact]
    public async Task Gather_CancellationPropagates()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Gather(new ElfFixture().Data, cancellation.Token));
    }

    private static Task<Dictionary<string, object>> Gather(byte[] data, CancellationToken token = default) =>
        ExecutableGatheringTestInput.GatherAsync(new ExecutableMetadataPlugin(), "fixture.elf",
            new ByteArrayMetadataStream(data), token);

    private static byte[] BuildNote(bool little)
    {
        var data = new byte[20];
        Put(data, 0, 4, 4, little);
        Put(data, 4, 3, 4, little);
        Put(data, 8, 3, 4, little);
        "GNU\0"u8.CopyTo(data.AsSpan(12));
        data[16] = 1;
        data[17] = 0xab;
        data[18] = 0xff;
        return data;
    }

    private static void Put(byte[] data, int offset, ulong value, int size, bool little)
    {
        for (var i = 0; i < size; i++)
            data[offset + (little ? i : size - 1 - i)] = (byte)(value >> (i * 8));
    }

    private sealed class ElfFixture
    {
        private readonly bool wide;
        private readonly bool little;
        private int programs;
        internal byte[] Data = new byte[1024];

        internal ElfFixture(bool wide = true, bool little = true, int type = 2)
        {
            this.wide = wide;
            this.little = little;
            "\u007fELF"u8.CopyTo(Data);
            Data[4] = (byte)(wide ? 2 : 1);
            Data[5] = (byte)(little ? 1 : 2);
            Data[6] = 1;
            Data[7] = 3;
            Data[8] = 2;
            Put(16, (ulong)type, 2);
            Put(18, wide ? 62UL : 3UL, 2);
            Put(20, 1, 4);
            Put(wide ? 52 : 40, wide ? 64UL : 52UL, 2);
        }

        internal void Put(int offset, ulong value, int size) => ElfMetadataReaderTests.Put(Data, offset, value, size, little);

        internal void Interpreter()
        {
            "/lib/ld.so\0"u8.CopyTo(Data.AsSpan(768));
            Program(3, 768, 11);
        }

        internal void ProgramNote(byte[] note)
        {
            note.CopyTo(Data, 512);
            Program(4, 512, note.Length);
        }

        private void Program(int type, int offset, int length)
        {
            var size = wide ? 56 : 32;
            var entry = 128 + programs++ * size;
            Put(wide ? 32 : 28, 128, wide ? 8 : 4);
            Put(wide ? 54 : 42, (ulong)size, 2);
            Put(wide ? 56 : 44, (ulong)programs, 2);
            Put(entry, (ulong)type, 4);
            Put(entry + (wide ? 8 : 4), (ulong)offset, wide ? 8 : 4);
            Put(entry + (wide ? 32 : 16), (ulong)length, wide ? 8 : 4);
        }

        internal void SectionNote(byte[] note, int offset = 512)
        {
            note.CopyTo(Data, offset);
            Put(wide ? 40 : 32, 256, wide ? 8 : 4);
            Put(wide ? 58 : 46, wide ? 64UL : 40UL, 2);
            Put(wide ? 60 : 48, 1, 2);
            Put(260, 7, 4);
            Put(256 + (wide ? 24 : 16), (ulong)offset, wide ? 8 : 4);
            Put(256 + (wide ? 32 : 20), (ulong)note.Length, wide ? 8 : 4);
        }
    }
}
