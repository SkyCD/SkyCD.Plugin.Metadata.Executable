namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableMissingIconPngException()
    : ExecutableIconException("the encoded icon PNG is not available");
