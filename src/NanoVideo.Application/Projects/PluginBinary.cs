using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>Identifies plug-in files without loading or running code, including binaries built for other hosts.</summary>
internal static class PluginBinary
{
    internal static PluginImportSettings Inspect(string path, string extension, PluginImportSettings? previous)
    {
        using var file = File.OpenRead(path);
        var settings = new PluginImportSettings
        {
            OperatingSystem = previous?.OperatingSystem ?? "Any",
            Cpu = previous?.Cpu ?? "Any",
            AutoReference = previous?.AutoReference ?? true,
            Managed = false,
            BinaryCpu = "Unknown",
            ContentHash = Convert.ToHexString(SHA256.HashData(file))
        };
        file.Position = 0;
        try
        {
            if (extension == ".dll")
            {
                using var image = new PEReader(file);
                var headers = image.PEHeaders;
                var cpu = headers.CoffHeader.Machine switch
                {
                    Machine.I386 => "X86",
                    Machine.Amd64 => "X64",
                    Machine.Arm64 => "Arm64",
                    Machine.ArmThumb2 => "Arm",
                    _ => "Unknown"
                };
                if (image.HasMetadata && image.GetMetadataReader() is { IsAssembly: true } metadata)
                {
                    var assembly = metadata.GetAssemblyDefinition();
                    var flags = headers.CorHeader!.Flags;
                    var portable = cpu == "X86" && flags.HasFlag(CorFlags.ILOnly) && !flags.HasFlag(CorFlags.Requires32Bit);
                    return settings with
                    {
                        Managed = true,
                        BinaryCpu = portable ? "Any" : cpu,
                        AssemblyName = metadata.GetString(assembly.Name),
                        Version = assembly.Version.ToString()
                    };
                }
                return settings with { BinarySystem = "Windows", BinaryCpu = cpu };
            }
            Span<byte> header = stackalloc byte[20];
            file.ReadExactly(header);
            if (extension == ".so" && header[..4].SequenceEqual("\u007fELF"u8))
            {
                var cpu = BinaryPrimitives.ReadUInt16LittleEndian(header[18..]) switch
                {
                    3 => "X86", 40 => "Arm", 62 => "X64", 183 => "Arm64", _ => "Unknown"
                };
                return settings with { BinarySystem = "Linux", BinaryCpu = cpu };
            }
            if (extension == ".dylib")
            {
                return settings with { BinarySystem = "macOS", BinaryCpu = MachCpu(file, header) };
            }
        }
        catch (Exception error) when (error is BadImageFormatException or EndOfStreamException)
        {
            // A corrupt or partially copied binary must remain selectable for diagnosis and replacement.
        }
        return settings;
    }

    private static string MachCpu(Stream file, ReadOnlySpan<byte> header)
    {
        static string Architecture(uint machine) => machine switch
        {
            7 => "X86", 12 => "Arm", 0x01000007 => "X64", 0x0100000C => "Arm64", _ => "Unknown"
        };
        var magic = BinaryPrimitives.ReadUInt32BigEndian(header);
        if (magic is 0xCFFAEDFE or 0xCEFAEDFE)
        {
            return Architecture(BinaryPrimitives.ReadUInt32LittleEndian(header[4..]));
        }
        if (magic is not (0xCAFEBABE or 0xCAFEBABF))
        {
            return "Unknown";
        }
        var stride = magic == 0xCAFEBABE ? 20 : 32;
        var count = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
        if (count > (file.Length - 8) / stride)
        {
            return "Unknown";
        }
        Span<byte> machine = stackalloc byte[4];
        var cpus = new HashSet<string>();
        file.Position = 8;
        for (var i = 0; i < count; i++)
        {
            file.ReadExactly(machine);
            cpus.Add(Architecture(BinaryPrimitives.ReadUInt32BigEndian(machine)));
            file.Seek(stride - machine.Length, SeekOrigin.Current);
        }
        return string.Join(',', cpus);
    }
}
