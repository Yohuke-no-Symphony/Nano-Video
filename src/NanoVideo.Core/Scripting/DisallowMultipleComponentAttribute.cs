namespace NanoVideo.Core.Scripting;

/// <summary>A host accepts only one instance of this type or any derived type, even when the instance is disabled.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class DisallowMultipleComponentAttribute : Attribute
{
}
