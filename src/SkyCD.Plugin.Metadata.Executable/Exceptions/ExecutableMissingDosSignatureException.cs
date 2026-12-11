namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableMissingDosSignatureException()
    : ExecutableReadException("the image does not start with a DOS signature");
