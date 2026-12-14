using SkyCD.SDK.Properties;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Files.IconResolver;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Metadata.Executable.Exceptions;
using SkyCD.Plugin.Metadata.Executable.Export;
using SkyCD.Plugin.Metadata.Executable.Models;
using SkyCD.Plugin.Metadata.Executable.Parsing;

namespace SkyCD.Plugin.Metadata.Executable;

/// <summary>
/// Publishes the program's own icon as a bounded PNG preview during indexing.
/// </summary>
/// <remarks>
/// Windows images carry their icon in PE resources, macOS <c>.icns</c> containers store standalone PNG or JPEG
/// chunks, and a type 1 AppImage keeps its <c>.DirIcon</c> in the appended ISO 9660 volume; each source is read
/// from the bytes the host exposes, so no path is needed. A plain ELF or Mach-O file has no icon resource at
/// all and therefore yields the explicit "no icon" state, as do a source above
/// <see cref="ExecutablePluginOptions.MaxIconSourceBytes"/>, a damaged container and an icon above the byte or
/// pixel bound. The descriptor is marked as an index-time preview, which is what makes the indexing pass store
/// the icon in the catalog together with the extracted metadata.
/// </remarks>
public sealed class ExecutableIconPlugin : IMetadataGatherer
{
    public string SourceId => ExecutableSchema.PreviewSchemaId;
    public string DisplayName => "Executable Icon";
    public bool IsSupported(MetadataGatheringInput input) =>
        input.MatchesFile(SupportedExtensions, ContentTypes);

    Task<MetadataGatheringResult> IMetadataGatherer.GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, CancellationToken cancellationToken) =>
        Task.FromResult(MetadataGatheringResult.Skip(SourceId));

    /// <summary>The MIME type of the stored icon; the browser decodes PNG through the device decoder.</summary>
    public const string PngContentType = "image/png";

    private const int ProviderPriority = 20;

    /// <summary>Enough bytes to classify every source: an AppImage signature ends at offset eleven.</summary>
    private const int HeaderBytes = 16;

    private readonly ExecutablePluginOptions options;

    public ExecutableIconPlugin()
        : this(ExecutablePluginOptions.Default)
    {
    }

    public ExecutableIconPlugin(ExecutablePluginOptions options)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public IReadOnlyList<string> SupportedExtensions => ExecutableSchema.IconExtensions;
    private static IReadOnlyList<string> ContentTypes => ExecutableSchema.IconContentTypes;
    public int GatheringPriority => ProviderPriority;
    public bool IsOptIn => false;

    public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
    {
        if (!IsSupported(input))
            return MetadataGatheringResult.Skip(SourceId);

        cancellationToken.ThrowIfCancellationRequested();
        var source = input.Stream;
        var length = source.CanSeek ? source.Length : 0;
        if (length <= 0 || length > options.MaxIconSourceBytes)
        {
            input.Progress?.Report(new MediaProgress(1));
            return MetadataGatheringResult.Skip(SourceId);
        }

        var imageSource = new ExecutableSource(input, length);
        try
        {
            var header = await imageSource
                .ReadAsync(0, (int)Math.Min(imageSource.Length, HeaderBytes), cancellationToken)
                .ConfigureAwait(false);

            if (IcnsReader.HasSignature(header))
            {
                var icon = await IcnsReader.TryReadAsync(imageSource, options, cancellationToken)
                    .ConfigureAwait(false);
                input.Progress?.Report(new MediaProgress(1));
                return Publish(properties, ExecutableIconPublisher.Encode(icon, options));
            }

            if (AppImageReader.HasSignature(header))
            {
                var icon = await AppImageReader.TryReadAsync(imageSource, options, cancellationToken)
                    .ConfigureAwait(false);
                input.Progress?.Report(new MediaProgress(1));
                return Publish(properties, ExecutableIconPublisher.Encode(icon, options));
            }

            // A plain ELF or Mach-O image has no icon resource; only a DOS signature can start a PE image.
            if (!PeContainerProbe.HasDosSignature(header))
            {
                input.Progress?.Report(new MediaProgress(1));
                return MetadataGatheringResult.Skip(SourceId);
            }

            var png = await ReadPortableExecutableIconAsync(imageSource, input.Progress, cancellationToken)
                .ConfigureAwait(false);
            input.Progress?.Report(new MediaProgress(1));
            return Publish(properties, png);
        }
        catch (ExecutableReadException)
        {
            input.Progress?.Report(new MediaProgress(1));
            return MetadataGatheringResult.Skip(SourceId);
        }
        catch (ExecutableIconException)
        {
            input.Progress?.Report(new MediaProgress(1));
            return MetadataGatheringResult.Skip(SourceId);
        }
    }

    private async Task<byte[]?> ReadPortableExecutableIconAsync(ExecutableSource imageSource,
        IProgress<MediaProgress>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(new MediaProgress(0.4));
        var examined = 0;
        var reportedGroups = false;
        await foreach (var group in FileIconResolver.ExtractExecutableIconsAsync(
            imageSource.Length, imageSource.OpenRange, cancellationToken).ConfigureAwait(false))
        {
            if (!reportedGroups)
            {
                progress?.Report(new MediaProgress(0.6));
                reportedGroups = true;
            }

            foreach (var frame in PortableExecutableIconFrames.OrderByPreference(group))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (frame.Length > options.MaxIconBytes)
                {
                    continue;
                }

                examined++;
                var png = PortableExecutableIconFrames.TryConvertToPng(group.Data, frame);
                var preview = EncodePortableExecutableFrame(png);
                if (preview is not null)
                {
                    return preview;
                }

                if (examined == options.MaxIndexedIconImages)
                {
                    return null;
                }
            }
        }

        return null;
    }

    private byte[]? EncodePortableExecutableFrame(byte[]? png)
    {
        if (png is null)
        {
            return null;
        }

        try
        {
            var image = ExecutableIconDecoder.DecodeEncodedImage(png, ExecutablePluginOptions.MaximumIconPixels);
            return ExecutableIconPublisher.Encode(image, options);
        }
        catch (ExecutableIconException)
        {
            return null;
        }
    }

    private MetadataGatheringResult Publish(IDictionary<string, object> properties, byte[]? png)
    {
        if (png is not { Length: > 0 })
            return MetadataGatheringResult.Skip(SourceId);

        properties[KnownPropertyKeys.Thumbnail] = png;
        return MetadataGatheringResult.Success(SourceId);
    }
}
