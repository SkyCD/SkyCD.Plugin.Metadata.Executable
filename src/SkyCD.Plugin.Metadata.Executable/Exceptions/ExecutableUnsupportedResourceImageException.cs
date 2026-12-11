namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableUnsupportedResourceImageException()
    : ExecutableIconException("the icon resource is not a supported bitmap or PNG");
