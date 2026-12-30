using NanoVideo.Core.Graph;

namespace NanoVideo.Core.Projects;

/// <summary>时间线、Inspector 和桌面自动化共用的内置组件描述。</summary>
public static class ComponentCatalog
{
    private static readonly ComponentParameter[] MOTION =
    [
        new("Offset", "MotionOffset", new(0, 0)),
        new("Amplitude", "MotionAmplitude", new(0, -20)),
        new("Frequency", "MotionFrequency", new(1), 0),
        new("Phase", "MotionPhase", new(0))
    ];

    public static IReadOnlyList<ComponentDescriptor> All { get; } = Array.AsReadOnly<ComponentDescriptor>(
    [
        new(EffectRole.PositionMotion, "ComponentPositionMotion", ComponentStage.Properties) { Parameters = MOTION },
        new(EffectRole.TextMotion, "ComponentTextMotion", ComponentStage.Typography, Requires: ClipKind.Text)
        {
            Parameters =
            [
                .. MOTION,
                new("Stagger", "MotionStagger", new(.08)),
                new("Rotation", "MotionRotation", new(0)),
                new("Scale", "MotionScale", new(1, 1)),
                new("Opacity", "MotionOpacity", new(1), 0, 1)
            ]
        },
        new(EffectRole.ContentMaterial, "ComponentContentMaterial", ComponentStage.ContentMaterial, DisallowMultiple: true),
        new(EffectRole.MaterialEffect, "ComponentMaterialEffect", ComponentStage.Canvas, CanChangeSpace: true),
        new(EffectRole.Graph, "ComponentGraphEffect", ComponentStage.Canvas, GraphKind.Filter, CanChangeSpace: true),
        new(EffectRole.VisualEffect, "ComponentVisualEffect", ComponentStage.Local, GraphKind.Vfx, CanChangeSpace: true),
        new(EffectRole.ScriptMachine, "ComponentScriptMachine", ComponentStage.Properties, GraphKind.Script),
        new(EffectRole.PropertyGraph, "ComponentPropertyGraph", ComponentStage.Properties, GraphKind.Property),
        new(EffectRole.ShaderGraph, "ComponentShaderGraph", ComponentStage.Local, GraphKind.Shader, CanChangeSpace: true),
        new(EffectRole.Entrance, "ComponentEntrance", ComponentStage.Transition, GraphKind.Transition, true),
        new(EffectRole.Exit, "ComponentExit", ComponentStage.Transition, GraphKind.Transition, true)
    ]);

    private static readonly Dictionary<EffectRole, ComponentDescriptor> descriptors = All.ToDictionary(item => item.Role);

    public static ComponentDescriptor Get(EffectRole role) => descriptors[role];

    public static EffectRole RoleFor(GraphKind kind) => kind switch
    {
        GraphKind.Filter => EffectRole.Graph,
        GraphKind.Vfx => EffectRole.VisualEffect,
        GraphKind.Property => EffectRole.PropertyGraph,
        GraphKind.Shader => EffectRole.ShaderGraph,
        GraphKind.Script => EffectRole.ScriptMachine,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static string SourceName(ClipKind kind) => kind switch
    {
        ClipKind.Video => "Movie",
        ClipKind.Effect => "Generator",
        _ => kind.ToString()
    };
}
