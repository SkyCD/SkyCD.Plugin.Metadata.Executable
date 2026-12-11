namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableInvalidSectionTableException()
    : ExecutableReadException("the section table is not plausible");
