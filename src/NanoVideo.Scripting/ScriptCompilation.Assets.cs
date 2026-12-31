using Microsoft.CodeAnalysis;

namespace NanoVideo.Scripting;

internal sealed partial class ScriptCompilation
{
    private bool readingAsset;

    internal ScriptPort[] AssetFields(List<INamedTypeSymbol> hierarchy, List<ScriptDiagnostic> errors)
    {
        readingAsset = true;
        var fields = ReadPorts(hierarchy, true, errors,
            new HashSet<ITypeSymbol>(hierarchy.Take(1), SymbolEqualityComparer.Default), default);
        if (fields.Any(field => field.IsOutput))
        {
            errors.Add(FieldError(hierarchy[0], "VM2050", "ScriptExtension.AssetInvalid"));
        }
        return fields;
    }

    private bool IsAssetNumber(ITypeSymbol type) => readingAsset && type.SpecialType is
        SpecialType.System_Int32 or SpecialType.System_Single;

    private bool IsAssetReference(ITypeSymbol type) => readingAsset &&
        type is INamedTypeSymbol { TypeArguments.Length: 1 } named &&
        SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, Compilation.GetTypeByMetadataName(
            typeof(NanoVideo.Core.Assets.AssetRef<>).FullName!));
}
