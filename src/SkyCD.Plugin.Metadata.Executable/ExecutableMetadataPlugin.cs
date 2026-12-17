using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Metadata.Executable.Exceptions;
using SkyCD.Plugin.Metadata.Executable.Models;
using SkyCD.Plugin.Metadata.Executable.Parsing;

namespace SkyCD.Plugin.Metadata.Executable;

public sealed class ExecutableMetadataPlugin : IMetadataGatherer
{
    public string SourceId => ExecutableSchema.MetadataSchemaId;
    public string DisplayName => "Executable Metadata";
    public bool IsSupported(MetadataGatheringInput input)
    {
        if (input.MatchesFile(SupportedExtensions, ContentTypes))
            return true;
        try
        {
            var stream = input.Stream;
            if (!stream.CanSeek || stream.Length < 4 || stream.Length > options.MaxSourceBytes)
                return false;

            using var range = input.OpenFileStream(0, 4);
            Span<byte> header = stackalloc byte[4];
            range.ReadExactly(header);
            return ExecutableContainerProbe.IsElf(header) || ExecutableContainerProbe.IsMachO(header);
        }
        catch (IOException)
        {
            return false;
        }
        catch (MetadataInputStreamUnavailableException)
        {
            return false;
        }
    }

    Task<MetadataGatheringResult> IMetadataGatherer.GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, CancellationToken cancellationToken) =>
        Task.FromResult(MetadataGatheringResult.Skip(SourceId));

    private const int ProviderPriority = 20;

    private readonly ExecutablePluginOptions options;

    public ExecutableMetadataPlugin()
        : this(ExecutablePluginOptions.Default)
    {
    }

    public ExecutableMetadataPlugin(ExecutablePluginOptions options)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public IReadOnlyList<string> SupportedExtensions => ExecutableSchema.Extensions;
    private static IReadOnlyList<string> ContentTypes => ExecutableSchema.ContentTypes;
    public int GatheringPriority => ProviderPriority;
    public bool IsOptIn => false;

    public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsSupported(input))
            return MetadataGatheringResult.Skip(SourceId);
        var source = input.Stream;
        var length = source.CanSeek ? source.Length : 0;
        if (length <= 0 || length > options.MaxSourceBytes)
        {
            // Empty or unreadable content is not an executable at all; report no values rather than a failure.
            input.Progress?.Report(new MediaProgress(1));
            return MetadataGatheringResult.Skip(SourceId);
        }

        var imageSource = new ExecutableSource(input, length);
        ExecutableImage image;
        try
        {
            var header = await imageSource.ReadAsync(0, (int)Math.Min(4, length), cancellationToken)
                .ConfigureAwait(false);
            if (ExecutableContainerProbe.IsElf(header) || ExecutableContainerProbe.IsMachO(header))
            {
                var values = ExecutableContainerProbe.IsElf(header)
                    ? await ElfMetadataReader.ReadAsync(imageSource, cancellationToken).ConfigureAwait(false)
                    : await MachOMetadataReader.ReadAsync(imageSource, cancellationToken).ConfigureAwait(false);
                input.Progress?.Report(new MediaProgress(1));
                if (values is null)
                    return MetadataGatheringResult.Skip(SourceId);

                foreach (var (key, value) in values)
                {
                    if (value is string text)
                        AddText(properties, key, text);
                    else
                        properties[key] = value;
                }
                properties[ExecutableSchema.SchemaVersion] = ExecutableSchema.MetadataSchemaVersion;
                return MetadataGatheringResult.Success(SourceId);
            }

            image = await ExecutableImage.ReadAsync(imageSource, cancellationToken).ConfigureAwait(false);
        }
        catch (ExecutableReadException)
        {
            input.Progress?.Report(new MediaProgress(1));
            return MetadataGatheringResult.Skip(SourceId);
        }

        input.Progress?.Report(new MediaProgress(0.4));

        properties[ExecutableSchema.SchemaVersion] = ExecutableSchema.MetadataSchemaVersion;
        properties[ExecutableSchema.Container] = image.Container;

        AddText(properties, ExecutableSchema.Architecture, image.MachineName);
        if (image.IsPortableExecutable)
        {
            properties[ExecutableSchema.IsExecutableImage] = image.IsExecutableImage;
            properties[ExecutableSchema.IsDotNet] = image.IsDotNet;
            properties[ExecutableSchema.Bitness] = image.PeFormat == "PE32+" ? 64 : 32;
            properties[ExecutableSchema.Endianness] = "little";
            AddText(properties, ExecutableSchema.PeFormat, image.PeFormat);
        }

        if (image.IsPortableExecutable && image.HasResources)
        {
            ExecutableResources resources;
            try
            {
                resources = await ExecutableResources.ReadAsync(image, imageSource, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (ExecutableReadException)
            {
                // A damaged resource directory costs the resource values, never the header facts.
                resources = ExecutableResources.Empty;
            }

            input.Progress?.Report(new MediaProgress(0.7));
            await AddVersionValuesAsync(properties, imageSource, resources, cancellationToken).ConfigureAwait(false);
            await AddIconFactsAsync(properties, imageSource, resources, cancellationToken).ConfigureAwait(false);
        }

        input.Progress?.Report(new MediaProgress(1));
        return MetadataGatheringResult.Success(SourceId);
    }

    private async Task AddVersionValuesAsync(IDictionary<string, object> properties, ExecutableSource source,
        ExecutableResources resources, CancellationToken cancellationToken)
    {
        if (resources.VersionInfo is not { } version || version.Length > ExecutableResources.MaximumResourceBytes)
        {
            return;
        }

        byte[] data;
        try
        {
            data = await source.ReadAsync(version.DataOffset, version.Length, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ExecutableReadException)
        {
            return;
        }

        var strings = VersionInfoReader.Read(data);
        foreach (var (key, value) in strings)
        {
            var field = key switch
            {
                "FileVersion" => ExecutableSchema.FileVersion,
                "ProductVersion" => ExecutableSchema.ProductVersion,
                "CompanyName" => ExecutableSchema.CompanyName,
                "ProductName" => ExecutableSchema.ProductName,
                "FileDescription" => ExecutableSchema.FileDescription,
                "OriginalFilename" => ExecutableSchema.OriginalFilename,
                "InternalName" => ExecutableSchema.InternalName,
                "LegalCopyright" => ExecutableSchema.LegalCopyright,
                _ => null
            };

            if (field is not null)
            {
                AddText(properties, field, value);
            }
        }
    }

    private async Task AddIconFactsAsync(IDictionary<string, object> properties, ExecutableSource source,
        ExecutableResources resources, CancellationToken cancellationToken)
    {
        if (resources.IconGroups.Count == 0)
        {
            return;
        }

        var facts = await ExecutableIconFacts
            .ReadAsync(source, resources, options, cancellationToken)
            .ConfigureAwait(false);
        if (facts.ImageCount == 0)
        {
            return;
        }

        properties[ExecutableSchema.IconImageCount] = facts.ImageCount;
        properties[ExecutableSchema.LargestIconWidth] = facts.LargestWidth;
        properties[ExecutableSchema.LargestIconHeight] = facts.LargestHeight;
    }

    private void AddText(IDictionary<string, object> properties, string key, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var value = text.Trim();
        if (value.Length > options.MaxMetadataValueCharacters)
        {
            value = value[..options.MaxMetadataValueCharacters];
        }

        properties[key] = value;
    }
}
