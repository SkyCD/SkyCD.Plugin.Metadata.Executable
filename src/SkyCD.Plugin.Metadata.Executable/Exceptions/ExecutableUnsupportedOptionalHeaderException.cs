namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableUnsupportedOptionalHeaderException()
    : ExecutableReadException("the optional header is not supported");
