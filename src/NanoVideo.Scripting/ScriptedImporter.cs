namespace NanoVideo.Scripting;

/// <summary>A fresh instance is populated from serialized settings for each source in the script worker.</summary>
public abstract class ScriptedImporter
{
    public abstract void OnImportAsset(AssetImportContext context);
}
