using SkyCD.SDK.Capabilities.Properties;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Metadata.Executable.Export;
using SkyCD.Plugin.Metadata.Executable.Models;
using SkyCD.Plugin.Metadata.Executable.Parsing;

using SkyCD.SDK.Capabilities.Logging;

namespace SkyCD.Plugin.Metadata.Executable;

/// <summary>
/// Publishes the icon a freedesktop launcher names, read from the launcher's folder or from the icon theme
/// stored on the same volume.
/// </summary>
/// <remarks>
/// A <c>.desktop</c> icon lives beside the entry or in an XDG icon folder, not in the entry's bytes, so this
/// capability is addressed by the host-owned local path: it is executed only while the launcher is available
/// locally, contributes nothing while it is offline, and never persists or logs the path. An unresolved theme
/// name, a path that does not hold a decodable PNG or JPEG, and an image above the existing byte and pixel
/// bounds all produce the explicit "no icon" state.
/// </remarks>
public sealed class LauncherIconPlugin : IMetadataGatherer
{
    public string SourceId => OutputSchemaId;
    public string DisplayName => "Launcher Icon";
    public MetadataGatheringScope Scopes => MetadataGatheringScope.File;
    public bool IsSupported(MetadataTarget target, MetadataGatheringInput input,
        IDictionary<string, object> properties) => target.Kind == MetadataTargetKind.FilePath && System.IO.Path.IsPathFullyQualified(target.Value);

    Task<MetadataGatheringResult> IMetadataGatherer.GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, CancellationToken cancellationToken) =>
        Task.FromResult(MetadataGatheringResult.Skip(SourceId));

    private const int ProviderPriority = 20;

    private readonly ExecutablePluginOptions options;

    private readonly ILogger? logger;

    public LauncherIconPlugin(ILogger? logger = null)
        : this(ExecutablePluginOptions.Default)
    {
        this.logger = logger;
    }

    public LauncherIconPlugin(ExecutablePluginOptions options)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public string OutputSchemaId => ExecutableSchema.PreviewSchemaId;
    public int OutputSchemaVersion => ExecutableSchema.PreviewSchemaVersion;
    public IReadOnlyList<string> OutputPropertyKeys => ExecutableSchema.PreviewPropertyKeys;
    public IReadOnlyDictionary<string, string>? OutputUnits => null;
    public IReadOnlyList<string> SupportedExtensions => ExecutableSchema.LauncherExtensions;
    public IReadOnlyList<string> SupportedContentTypes => ExecutableSchema.LauncherContentTypes;
    public int GatheringPriority => ProviderPriority;
    public bool IsOptIn => false;

    public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
    {
        if (!IsSupported(target, input, properties))
            return MetadataGatheringResult.Skip(SourceId);

        cancellationToken.ThrowIfCancellationRequested();
        var image = await LauncherIconReader.TryReadAsync(target.Value, options, cancellationToken, logger).ConfigureAwait(false);
        input.Progress?.Report(new MediaProgress(1));
        var png = ExecutableIconPublisher.Encode(image, options);
        if (png is not { Length: > 0 })
            return MetadataGatheringResult.Skip(SourceId);

        properties[KnownPropertyKeys.Thumbnail] = new MediaPreviewArtifact(ExecutableIconPlugin.PngContentType, png);
        return MetadataGatheringResult.Success(SourceId);
    }
}
