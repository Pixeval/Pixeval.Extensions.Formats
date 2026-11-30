using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Pixeval.Extensions.SDK;
using QuestPDF.Drawing;
using QuestPDF.Infrastructure;

namespace Pixeval.Extensions.Formats.Pdf.FormatProviders;

internal static class QuestPdfNativeDependencyResolver
{
    private static readonly Lock _InitializationLock = new();
    private static bool _IsInitialized;

    public static void Configure()
    {
        lock (_InitializationLock)
        {
            if (!_IsInitialized)
            {
                NativeLibrary.SetDllImportResolver(typeof(QuestPDF.Settings).Assembly, ResolveNativeLibrary);
                _IsInitialized = true;
            }
        }

        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.UseSystemFonts = true;
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = Debugger.IsAttached;

        var extensionDirectory = ExtensionsHostBase.ExtensionDirectory;
        if (Directory.Exists(extensionDirectory))
        {
            FontManager.RegisterFontsFromDirectory(extensionDirectory);
            RegisterPackagedLatoFonts(extensionDirectory);
        }
    }

    private static void RegisterPackagedLatoFonts(string extensionDirectory)
    {
        // QuestPDF looks for its font archive next to the application. Pixeval installs it next to the plugin.
        var archivePath = Path.Combine(extensionDirectory, "questpdf_fonts_lato.br");
        if (!File.Exists(archivePath) || FontManager.GetRegisteredFonts().Any(font => font.FamilyName == "Lato"))
            return;

        using var file = File.OpenRead(archivePath);
        using var decompressed = new BrotliStream(file, CompressionMode.Decompress);
        using var reader = new BinaryReader(decompressed);
        var signature = "QUESTPDF-ARCHIVE"u8;
        if (!reader.ReadBytes(signature.Length).AsSpan().SequenceEqual(signature) || reader.ReadByte() != 1)
            throw new InvalidDataException("Unsupported QuestPDF font archive.");

        var entryCount = reader.ReadInt32();
        for (var i = 0; i < entryCount; i++)
        {
            var name = reader.ReadString();
            var size = reader.ReadInt32();
            var data = reader.ReadBytes(size);
            if (data.Length != size)
                throw new EndOfStreamException("Incomplete QuestPDF font archive.");
            if (name.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase))
                FontManager.RegisterFontFromBinaryData(data);
        }
    }

    private static IntPtr ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        var extensionDirectory = ExtensionsHostBase.ExtensionDirectory;
        if (string.IsNullOrWhiteSpace(extensionDirectory))
            return 0;

        var fileName = GetMappedLibraryName(libraryName);
        var candidates = new[]
        {
            Path.Combine(extensionDirectory, fileName),
            Path.Combine(extensionDirectory, "runtimes", GetRuntimeIdentifier(), "native", fileName)
        };

        foreach (var candidate in candidates)
            if (NativeLibrary.TryLoad(candidate, out var handle))
                return handle;

        return 0;
    }

    private static string GetMappedLibraryName(string libraryName)
    {
        if (Path.HasExtension(libraryName))
            return libraryName;

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return libraryName + ".dll";

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return "lib" + libraryName + ".dylib";

        return "lib" + libraryName + ".so";
    }

    private static string GetRuntimeIdentifier()
    {
        var os = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "win"
            : RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? "osx"
                : "linux";

        var architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X86 => "x86",
            Architecture.X64 => "x64",
            Architecture.Arm => "arm",
            Architecture.Arm64 => "arm64",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()
        };

        return os + "-" + architecture;
    }
}
