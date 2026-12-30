namespace NanoVideo.Core.Scripting;

/// <summary>同一宿主只能挂一个声明此约束的类型或其派生类型，禁用后仍占用名额。</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class DisallowMultipleComponentAttribute : Attribute
{
}
