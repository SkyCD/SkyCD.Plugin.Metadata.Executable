namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableInvalidPeHeaderOffsetException()
    : ExecutableReadException("the PE header offset lies outside the file");
