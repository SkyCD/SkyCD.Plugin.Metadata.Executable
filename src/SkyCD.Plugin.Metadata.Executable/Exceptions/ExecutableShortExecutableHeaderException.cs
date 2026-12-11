namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableShortExecutableHeaderException()
    : ExecutableReadException("the file is too small to be an executable");
