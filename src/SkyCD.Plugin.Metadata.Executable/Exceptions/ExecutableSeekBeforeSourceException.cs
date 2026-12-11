namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableSeekBeforeSourceException()
    : ExecutableReadException("the reader seeked before the start of the source");
