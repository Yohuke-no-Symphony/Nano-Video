using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace NanoVideo.Desktop.Assets;

internal sealed record PluginTypeInfo(string Name, string FullName, string? Role)
{
    public bool IsSettings => Role is "ProjectSettings" or "Preferences";

    // Inspect the PE metadata only. Browsing an untrusted project must never load code or instantiate attributes.
    public static PluginTypeInfo[] Read(string path)
    {
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var image = new PEReader(stream);
            if (!image.HasMetadata)
            {
                return [];
            }
            var reader = image.GetMetadataReader();
            var rows = new Dictionary<string, PluginTypeInfo>(StringComparer.Ordinal);
            foreach (var handle in reader.TypeDefinitions)
            {
                var type = reader.GetTypeDefinition(handle);
                if (!IsPublic(reader, type, out var fullName))
                {
                    continue;
                }
                var role = RoleOf(reader, type);
                rows.TryAdd(fullName, new(reader.GetString(type.Name), fullName, role));
            }
            return rows.Values.ToArray();
        }
        catch (Exception error) when (error is IOException or BadImageFormatException or UnauthorizedAccessException or
            InvalidOperationException or ArgumentException)
        {
            return [];
        }
    }

    private static bool IsPublic(MetadataReader reader, TypeDefinition type, out string fullName)
    {
        fullName = reader.GetString(type.Name);
        var seen = new HashSet<TypeDefinitionHandle>();
        while ((type.Attributes & TypeAttributes.VisibilityMask) == TypeAttributes.NestedPublic)
        {
            var parent = type.GetDeclaringType();
            if (parent.IsNil || !seen.Add(parent))
            {
                return false;
            }
            type = reader.GetTypeDefinition(parent);
            fullName = reader.GetString(type.Name) + "+" + fullName;
        }
        if (!type.Namespace.IsNil)
        {
            fullName = reader.GetString(type.Namespace) + "." + fullName;
        }
        return (type.Attributes & TypeAttributes.VisibilityMask) == TypeAttributes.Public;
    }

    private static string? RoleOf(MetadataReader reader, TypeDefinition type)
    {
        string? role = null;
        foreach (var attribute in type.GetCustomAttributes())
        {
            var constructor = reader.GetCustomAttribute(attribute).Constructor;
            if (constructor.Kind != HandleKind.MemberReference)
            {
                continue;
            }
            var owner = reader.GetMemberReference((MemberReferenceHandle)constructor).Parent;
            if (Reference(reader, owner) is not { } name)
            {
                continue;
            }
            if (name is "ProjectSettingsAttribute" or "PreferencesAttribute")
            {
                return name[..^"Attribute".Length];
            }
            if (name is "CreateAssetMenuAttribute" or "AddComponentMenuAttribute" or "ComponentMenuAttribute" or
                "CustomEditorAttribute" or "EditorToolAttribute" or "EditorWindowMenuAttribute" or "NodeMenuAttribute" or
                "ScriptedImporterAttribute" or "PropertyDrawerAttribute" or "SettingsEditorAttribute")
            {
                role = name[..^"Attribute".Length];
            }
        }
        foreach (var handle in type.GetInterfaceImplementations())
        {
            var contract = Reference(reader, reader.GetInterfaceImplementation(handle).Interface);
            if (contract is "IDesktopExtension" or "IInspectorEditor" or "IComponentDeclaration" or "IStatefulComponent" or
                "ITimedStatefulComponent" or "IComponentPreparation" or "IInspectorPreview")
            {
                role ??= contract;
            }
        }
        var parent = Reference(reader, type.BaseType);
        if (parent is "DataAsset" or "ScriptedImporter" or "EditorWindow")
        {
            role ??= parent;
        }
        foreach (var method in type.GetMethods())
        {
            foreach (var attribute in reader.GetMethodDefinition(method).GetCustomAttributes())
            {
                var constructor = reader.GetCustomAttribute(attribute).Constructor;
                if (constructor.Kind == HandleKind.MemberReference &&
                    Reference(reader, reader.GetMemberReference((MemberReferenceHandle)constructor).Parent) == "MenuItemAttribute")
                {
                    return role ?? "MenuItem";
                }
            }
        }
        return role;
    }

    private static string? Reference(MetadataReader reader, EntityHandle handle)
    {
        if (handle.IsNil || handle.Kind != HandleKind.TypeReference)
        {
            return null;
        }
        var type = reader.GetTypeReference((TypeReferenceHandle)handle);
        return reader.GetString(type.Namespace) is "NanoVideo.Scripting" or "NanoVideo.Desktop.Extensions" or
            "NanoVideo.Core.Assets" or "NanoVideo.Core.Scripting" ? reader.GetString(type.Name) : null;
    }
}
