namespace NanoVideo.Core.Scripting;

/// <summary>Optional entry point for preparing component resources. The worker reuses results by version and instance and releases them on unload.</summary>
public interface IComponentPreparation
{
    /// <summary>Creates resources for any frame to read through ComponentInputs.Resources during evaluation.</summary>
    IDisposable Prepare(ComponentPreparationContext context);
}
