namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableTruncatedReadRangeException()
    : ExecutableReadException("the source ended before the requested range");
