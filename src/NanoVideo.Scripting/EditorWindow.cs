namespace NanoVideo.Scripting;

/// <summary>One instance lives in one editor worker. SaveState is the optional recovery point for a reload or worker restart.</summary>
public abstract class EditorWindow : IDisposable
{
    public abstract void CreateGUI(EditorWindowContext ui);

    public virtual void OnSelectionChange(EditorWindowContext ui)
    {
    }

    public virtual void OnProjectChange(EditorWindowContext ui)
    {
    }

    public virtual string? SaveState() => null;

    public virtual void RestoreState(string state)
    {
    }

    /// <summary>Opt in to storing local view preferences across project restarts. Never include drafts or secrets.</summary>
    public virtual string? SaveLocalState() => null;

    public virtual void RestoreLocalState(string state)
    {
    }

    public virtual void Dispose()
    {
    }
}
