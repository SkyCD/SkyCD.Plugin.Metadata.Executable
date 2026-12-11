namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableMissingPeSignatureException()
    : ExecutableReadException("the PE header signature is missing");
