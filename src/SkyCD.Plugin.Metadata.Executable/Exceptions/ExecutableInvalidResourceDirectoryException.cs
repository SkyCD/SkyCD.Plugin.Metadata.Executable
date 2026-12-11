namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableInvalidResourceDirectoryException()
    : ExecutableReadException("a resource directory does not fit in the image");
