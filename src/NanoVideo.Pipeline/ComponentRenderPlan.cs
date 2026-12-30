using System.Runtime.CompilerServices;
using NanoVideo.Core.Projects;

namespace NanoVideo.Pipeline;

/// <summary>只缓存不可变实例列表的阶段划分，同阶段沿用用户顺序。动画、事件和文字排版由各自的求值阶段消费。</summary>
internal sealed class ComponentRenderPlan
{
    private static readonly ConditionalWeakTable<EffectInstance[], ComponentRenderPlan> plans = new();
    private static readonly ComponentRenderPlan empty = new([]);

    private ComponentRenderPlan(EffectInstance[] effects)
    {
        List<EffectInstance>? local = null;
        List<EffectInstance>? canvas = null;
        List<EffectInstance>? edges = null;
        foreach (var effect in effects)
        {
            if (!effect.Enabled || effect.MissingDependency || !effect.UsesGraph && effect.Material is null)
            {
                continue;
            }
            switch (effect.Stage)
            {
                case ComponentStage.ContentMaterial:
                    Material = effect;
                    break;
                case ComponentStage.Local:
                    (local ??= []).Add(effect);
                    break;
                case ComponentStage.Canvas:
                    (canvas ??= []).Add(effect);
                    break;
                case ComponentStage.Transition:
                    (edges ??= []).Add(effect);
                    break;
            }
        }
        Local = local?.ToArray() ?? [];
        Canvas = canvas?.ToArray() ?? [];
        Edges = edges?.ToArray() ?? [];
    }

    public EffectInstance? Material { get; }
    public EffectInstance[] Local { get; }
    public EffectInstance[] Canvas { get; }
    public EffectInstance[] Edges { get; }

    public static ComponentRenderPlan For(EffectInstance[] effects) =>
        effects.Length == 0 ? empty : plans.GetValue(effects, static items => new(items));
}
