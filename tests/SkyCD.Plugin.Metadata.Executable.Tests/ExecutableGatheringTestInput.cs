using SkyCD.SDK.Capabilities.Properties;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Metadata.Executable.Tests;

internal static class ExecutableGatheringTestInput
{
    internal static async Task<Dictionary<string, object>> GatherAsync(IMetadataGatherer gatherer, string path,
        Stream? source, CancellationToken token)
    {
        using (source)
        using (var input = source is null ? new MetadataGatheringInput(path) { Target = MetadataTarget.FilePath(path) } : new MetadataGatheringInput(path, source) { Target = MetadataTarget.FilePath(path) })
        {
            var properties = new Dictionary<string, object>();
            await gatherer.GatherAsync(MetadataTarget.FilePath(path), properties, input, token);
            return properties;
        }
    }

    internal static async Task<IReadOnlyList<MediaPreviewArtifact>> GetPreviewAsync(IMetadataGatherer gatherer,
        string path, Stream? source, CancellationToken token)
    {
        var properties = await GatherAsync(gatherer, path, source, token);
        return properties.GetValueOrDefault(KnownPropertyKeys.Thumbnail) is MediaPreviewArtifact artifact
            ? [artifact]
            : [];
    }
}
