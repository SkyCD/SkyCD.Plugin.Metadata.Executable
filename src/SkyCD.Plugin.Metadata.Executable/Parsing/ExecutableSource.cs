using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.Plugin.Metadata.Executable.Exceptions;

namespace SkyCD.Plugin.Metadata.Executable.Parsing;

/// <summary>
/// Random access to a bounded executable source. Every read is range-checked against the source length and the
/// size the plugin is willing to inspect, so a malformed header cannot make a caller fetch bytes it should not
/// see, and every fetched byte is charged to the host's budget exactly once.
/// </summary>
internal sealed class ExecutableSource
{
    private readonly MetadataGatheringInput source;
    private readonly long limit;

    public ExecutableSource(MetadataGatheringInput source, long limit)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.limit = Math.Min(limit, int.MaxValue);
    }

    /// <summary>The number of bytes this reader may address.</summary>
    public long Length => limit;

    public Stream OpenRange(long offset, int length) => source.OpenFileStream(offset, length);

    /// <summary>Reads exactly <paramref name="length"/> bytes at <paramref name="offset"/>.</summary>
    public async Task<byte[]> ReadAsync(long offset, int length, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);

        if (offset < 0 || offset > limit || length > limit - offset)
        {
            throw new ExecutableInvalidReadRangeException();
        }

        var buffer = new byte[length];
        cancellationToken.ThrowIfCancellationRequested();
        using var range = OpenRange(offset, length);
        try
        {
            await range.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (EndOfStreamException)
        {
            throw new ExecutableTruncatedReadRangeException();
        }

        return buffer;
    }
}
