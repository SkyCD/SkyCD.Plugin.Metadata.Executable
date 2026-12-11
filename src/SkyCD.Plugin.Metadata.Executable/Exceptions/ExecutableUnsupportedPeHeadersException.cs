using System;

namespace SkyCD.Plugin.Metadata.Executable.Exceptions;

public sealed class ExecutableUnsupportedPeHeadersException(Exception innerException)
    : ExecutableReadException("the PE headers are not supported", innerException);
