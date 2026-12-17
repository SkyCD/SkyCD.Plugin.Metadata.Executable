using System.Collections.Generic;

namespace SkyCD.Plugin.Metadata.Executable.Models;

/// <summary>Published field keys remain stable across metadata schema versions.</summary>
public static class ExecutableSchema
{
    public const string MetadataSchemaId = "skycd.executable.metadata";

    /// <summary>Identity of the icon preview contract; it stores a PNG artifact rather than metadata values.</summary>
    public const string PreviewSchemaId = "skycd.executable.icon";

    public const int MetadataSchemaVersion = 2;
    public const string SchemaVersion = "SchemaVersion";

    /// <summary>Executable family: pe, mz-16, elf, mach-o or mach-o-universal.</summary>
    public const string Container = "Container";

    /// <summary>Machine name; universal Mach-O images list distinct names separated by commas.</summary>
    public const string Architecture = "Architecture";

    /// <summary>True when the image can be started as a program rather than only loaded as a library.</summary>
    public const string IsExecutableImage = "IsExecutableImage";

    public const string IsDotNet = "IsDotNet";
    public const string PeFormat = "PeFormat";
    public const string FileVersion = "FileVersion";
    public const string ProductVersion = "ProductVersion";
    public const string CompanyName = "CompanyName";
    public const string ProductName = "ProductName";
    public const string FileDescription = "FileDescription";
    public const string OriginalFilename = "OriginalFilename";
    public const string InternalName = "InternalName";
    public const string LegalCopyright = "LegalCopyright";
    public const string IconImageCount = "IconImageCount";
    public const string LargestIconWidth = "LargestIconWidth";
    public const string LargestIconHeight = "LargestIconHeight";

    public const string Bitness = "Bitness";
    public const string Endianness = "Endianness";
    public const string FileType = "FileType";
    public const string ElfInterpreter = "ElfInterpreter";
    public const string ElfBuildId = "ElfBuildId";
    public const string ElfAbi = "ElfAbi";
    public const string ElfAbiVersion = "ElfAbiVersion";
    public const string MachOPlatform = "MachOPlatform";
    public const string MachOMinimumOs = "MachOMinimumOs";
    public const string MachOSdkVersion = "MachOSdkVersion";
    public const string MachOHasCodeSignature = "MachOHasCodeSignature";
    public const string MachOUuid = "MachOUuid";
    public const string MachOSliceCount = "MachOSliceCount";

    public static readonly IReadOnlyList<string> Extensions =
        [".exe", ".dll", ".scr", ".com", ".elf", ".so", ".appimage", ".dylib", ".bundle"];

    public static readonly IReadOnlyList<string> ContentTypes =
    [
        "application/vnd.microsoft.portable-executable",
        "application/x-msdownload",
        "application/x-msdos-program",
        "application/x-dosexec",
        "application/x-executable",
        "application/x-pie-executable",
        "application/x-sharedlib",
        "application/x-elf",
        "application/x-mach-binary",
        "application/x-appimage",
        "application/x-iso9660-appimage"
    ];

    /// <summary>
    /// Sources the byte-reading icon capability claims: Windows images with PE icon resources, macOS
    /// <c>.icns</c> containers and AppImage files whose <c>.DirIcon</c> the plugin can read.
    /// </summary>
    public static readonly IReadOnlyList<string> IconExtensions = [".exe", ".dll", ".scr", ".com", ".icns", ".appimage"];

    public static readonly IReadOnlyList<string> IconContentTypes =
    [
        "application/vnd.microsoft.portable-executable",
        "application/x-msdownload",
        "application/x-msdos-program",
        "application/x-dosexec",
        "image/icns",
        "image/x-icns",
        "application/x-appimage",
        "application/x-iso9660-appimage"
    ];

    /// <summary>Sources whose icon lives beside the entry and is resolved through its local path.</summary>
    public static readonly IReadOnlyList<string> LauncherExtensions = [".desktop"];

    public static readonly IReadOnlyList<string> LauncherContentTypes = ["application/x-desktop"];

}
