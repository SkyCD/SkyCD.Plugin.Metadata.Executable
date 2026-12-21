using SkyCD.SDK.Database.Catalog.Properties;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Scanning.Metadata.Gathering;

namespace SkyCD.Plugin.Metadata.Executable.Tests;

internal static class ExecutableGatheringTestInput
{
    internal static async Task<Dictionary<string, object>> GatherAsync(IMetadataGathererCapability gatherer, string path,
        Stream? source, CancellationToken token)
    {
        using (source)
        using (var input = source is null ? new MetadataGatheringInput(path) : new MetadataGatheringInput(path, source))
        {
            var properties = new Dictionary<string, object>();
            await gatherer.GatherAsync(input, properties, token);
            return properties;
        }
    }

    internal static async Task<IReadOnlyList<byte[]>> GetPreviewAsync(IMetadataGathererCapability gatherer,
        string path, Stream? source, CancellationToken token)
    {
        var properties = await GatherAsync(gatherer, path, source, token);
        return properties.GetValueOrDefault(KnownPropertyKeys.Thumbnail) is byte[] artifact
            ? [artifact]
            : [];
    }
}
