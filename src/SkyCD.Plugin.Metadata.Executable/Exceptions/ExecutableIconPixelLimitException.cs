namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableIconPixelLimitException()
    : ExecutableIconException("the icon image exceeds the allowed pixel count");
