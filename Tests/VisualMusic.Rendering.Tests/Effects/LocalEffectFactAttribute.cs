namespace VisualMusic.Rendering.Tests.Effects;

public sealed class LocalEffectFactAttribute : FactAttribute
{
    public LocalEffectFactAttribute(string variable)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable)))
        {
            Skip = $"本地素材验收需要指定 {variable}。";
        }
    }
}
