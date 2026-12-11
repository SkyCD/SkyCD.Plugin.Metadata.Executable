namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableUnsupportedIconBitDepthException(int bitCount)
    : ExecutableIconException($"the icon bitmap uses {bitCount} bits per pixel");
