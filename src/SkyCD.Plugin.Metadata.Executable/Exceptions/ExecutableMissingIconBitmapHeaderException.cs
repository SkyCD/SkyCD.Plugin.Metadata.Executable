namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableMissingIconBitmapHeaderException()
    : ExecutableIconException("the icon resource has no recognizable bitmap header");
