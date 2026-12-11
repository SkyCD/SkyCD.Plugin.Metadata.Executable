namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableInvalidStreamWindowException()
    : ExecutableReadException("the stream window lies outside the readable image");
