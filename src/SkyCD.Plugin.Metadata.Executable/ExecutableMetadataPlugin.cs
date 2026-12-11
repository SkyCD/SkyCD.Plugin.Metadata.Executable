using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Metadata.Executable.Exceptions;
using SkyCD.Plugin.Metadata.Executable.Models;
using SkyCD.Plugin.Metadata.Executable.Parsing;

namespace SkyCD.Plugin.Metadata.Executable;

/// <summary>
/// Publishes the version information and technical facts of a Windows executable.
/// </summary>
/// <remarks>
/// The plugin holds bytes, never a path, and reads only the header, the section table, the resource directory
/// nodes and the version resource, so a scan never loads a whole program. A source that is not an executable,
/// is damaged, or carries no version information still produces values — the container and architecture are
/// facts of the file itself. Values the image does not carry are omitted, so "unknown" stays distinguishable
/// from "none"; the shared schema with the icon capability is what lets <c>Container</c> be published once.
/// </remarks>
public sealed class ExecutableMetadataPlugin : IMetadataGatherer
{
    public string SourceId => OutputSchemaId;
    public string DisplayName => "Executable Metadata";
    public MetadataGatheringScope Scopes => MetadataGatheringScope.File;
    public bool IsSupported(MetadataTarget target, MetadataGatheringInput input,
        IDictionary<string, object> properties) => input.FileName is not null;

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

    public string OutputSchemaId => ExecutableSchema.MetadataSchemaId;
    public int OutputSchemaVersion => ExecutableSchema.MetadataSchemaVersion;
    public IReadOnlyList<string> OutputPropertyKeys => ExecutableSchema.MetadataPropertyKeys;
    public IReadOnlyDictionary<string, string>? OutputUnits => ExecutableSchema.MetadataUnits;
    public IReadOnlyList<string> SupportedExtensions => ExecutableSchema.Extensions;
    public IReadOnlyList<string> SupportedContentTypes => ExecutableSchema.ContentTypes;
    public int GatheringPriority => ProviderPriority;
    public bool IsOptIn => false;

    public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
    {
        if (!IsSupported(target, input, properties))
            return MetadataGatheringResult.Skip(SourceId);

        cancellationToken.ThrowIfCancellationRequested();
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
            image = await ExecutableImage.ReadAsync(imageSource, cancellationToken).ConfigureAwait(false);
        }
        catch (ExecutableReadException)
        {
            input.Progress?.Report(new MediaProgress(1));
            return MetadataGatheringResult.Skip(SourceId);
        }

        input.Progress?.Report(new MediaProgress(0.4));

        properties[ExecutableSchema.Container] = image.Container;

        AddText(properties, ExecutableSchema.Architecture, image.MachineName);
        if (image.IsPortableExecutable)
        {
            properties[ExecutableSchema.IsExecutableImage] = image.IsExecutableImage;
            properties[ExecutableSchema.IsDotNet] = image.IsDotNet;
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

        var facts = await ExecutableIconExtractor
            .ExtractAsync(source, resources, options, cancellationToken)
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
