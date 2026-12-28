using NanoVideo.Core.Graph;

namespace NanoVideo.Graph;

public static class NodeCatalog
{
    public static IReadOnlyDictionary<string, string> Kinds { get; } = new Dictionary<string, string>
    {
        ["Audio"] = "音频输入", ["Spectrum"] = "频谱分析", ["Waveform"] = "波形分析",
        ["Energy"] = "音量包络", ["Map"] = "数值映射", ["Bars"] = "频谱柱",
        ["SpectrumBand"] = "频段取值", ["Beat"] = "节拍", ["Oscillator"] = "振荡器", ["Pulse"] = "脉冲",
        ["Number"] = "数值", ["Time"] = "时间", ["Math"] = "数学运算", ["Compare"] = "比较",
        ["Chapter"] = "当前章节", ["Marker"] = "标记与区间",
        ["Branch"] = "数值分支", ["LayerBranch"] = "图层分支", ["Transform"] = "图层变换", ["Remap"] = "区间映射",
        ["SetVariable"] = "写入变量", ["GetVariable"] = "读取变量",
        ["LoopInput"] = "循环输入", ["For"] = "For 循环",
        ["Midi"] = "MIDI 输入", ["Notes"] = "音符横条", ["Image"] = "画面输入", ["Blend"] = "图层合成",
        ["LayerProperties"] = "图层属性",
        ["Stage"] = "分章舞台", ["Lanes"] = "弧形光轨", ["MirrorSpectrum"] = "镜像频谱", ["DualSpectrum"] = "双窗频谱",
        ["Ring"] = "环形频谱", ["MarchBars"] = "分组横条谱",
        ["Particles"] = "粒子", ["Mask"] = "透明度遮罩", ["Backdrop"] = "动态背景",
        ["Code"] = "C# 计算", ["Draw"] = "C# 绘制", ["Shader"] = "SkSL 光效", ["Output"] = "画面输出"
    };

    public static VisualNode Create(string kind, double x, double y)
    {
        var audio = new NodePort("audio", "音频", "Audio", false);
        var energy = new NodePort("energy", "能量", "Number", false);
        var layer = new NodePort("layer", "图层", "Layer", false);
        var series = new NodePort("series", "数据", "Series", false);
        var arc = new NodePort("arc", "弧高", "Number", false);
        var output = layer with { IsOutput = true };
        var result = new NodePort("value", "结果", "Number", true);
        NodePort[] ports = kind switch
        {
            "Number" or "SetVariable" => [new("value", "数值", "Number", false), result],
            "GetVariable" => [result],
            "Chapter" or "Marker" => [new("index", "序号", "Number", true), new("elapsed", "经过秒", "Number", true),
                new("duration", "时长", "Number", true), new("progress", "进度", "Number", true),
                new("active", "活动", "Number", true)],
            "Time" => [new("seconds", "秒", "Number", true), new("frame", "帧", "Number", true),
                new("clipSeconds", "片段秒", "Number", true), new("clipSourceSeconds", "片段源秒", "Number", true),
                new("progress", "进度", "Number", true),
                new("timelineSeconds", "时间轴秒", "Number", true), new("sourceSeconds", "源媒体秒", "Number", true),
                new("timelineProgress", "时间轴进度", "Number", true), new("sourceProgress", "源媒体进度", "Number", true)],
            "Beat" => [new("seconds", "秒", "Number", false), new("bpm", "BPM", "Number", false),
                new("offset", "偏移秒", "Number", false), new("beats", "拍数", "Number", true),
                new("index", "拍序", "Number", true), new("phase", "相位", "Number", true)],
            "Oscillator" => [new("seconds", "秒", "Number", false), new("frequency", "频率 Hz", "Number", false),
                new("shift", "相移", "Number", false), new("sine", "正弦", "Number", true),
                new("triangle", "三角波", "Number", true), new("square", "方波", "Number", true),
                new("phase", "相位", "Number", true)],
            "Pulse" => [new("phase", "相位", "Number", false), new("width", "宽度", "Number", false),
                new("attack", "起音", "Number", false), result with { Name = "包络" }, new("gate", "开关", "Number", true)],
            "Math" or "Compare" => [new("a", "A", "Number", false), new("b", "B", "Number", false), result],
            "Remap" => [new("value", "数值", "Number", false), new("inMin", "输入起点", "Number", false),
                new("inMax", "输入终点", "Number", false), new("outMin", "输出起点", "Number", false),
                new("outMax", "输出终点", "Number", false), new("clamp", "限制范围", "Number", false), result],
            "Branch" => [new("condition", "条件", "Number", false), new("true", "真", "Number", false),
                new("false", "假", "Number", false), result],
            "LayerBranch" => [new("condition", "条件", "Number", false), new("true", "真", "Layer", false),
                new("false", "假", "Layer", false), output],
            "LoopInput" => [new("index", "索引", "Number", true), new("accumulator", "累加值", "Number", true)],
            "For" => [new("count", "次数", "Number", false), new("initial", "初始值", "Number", false),
                new("next", "下一值", "Number", false), new("item", "本轮图层", "Layer", false), result, output],
            "Transform" => [new("input", "图层", "Layer", false), new("x", "水平偏移", "Number", false),
                new("y", "垂直偏移", "Number", false), new("opacity", "不透明度", "Number", false),
                new("scaleX", "水平缩放", "Number", false), new("scaleY", "垂直缩放", "Number", false),
                new("angle", "旋转（度）", "Number", false), new("pivotX", "中心 X", "Number", false),
                new("pivotY", "中心 Y", "Number", false), output],
            "Audio" => [audio with { IsOutput = true }],
            "Midi" => [new("notes", "音符", "Notes", true)],
            "Stage" => [series, output],
            "MirrorSpectrum" => [series, new("notes", "音符", "Notes", false), arc, output],
            "Ring" => [series, new("notes", "音符", "Notes", false), output],
            "Lanes" => [new("notes", "音符", "Notes", false), arc, output],
            "MarchBars" or "Notes" => [new("notes", "音符", "Notes", false), output],
            "DualSpectrum" or "Spectrum" or "Waveform" => [audio, series with { IsOutput = true }],
            "SpectrumBand" => [series with { Name = "频谱" }, new("start", "起点", "Number", false),
                new("end", "终点", "Number", false), new("rms", "均方根", "Number", true),
                new("peak", "峰值", "Number", true)],
            "Energy" => [audio, energy with { IsOutput = true }],
            "Map" => [energy, result],
            "Code" => [energy with { Name = "Energy" }, result with { Name = "Result" }],
            "Draw" => [energy with { Name = "Energy" }, output with { Name = "Layer" }],
            "Particles" => [energy, output],
            "Mask" => [new("input", "图层", "Layer", false), new("mask", "遮罩", "Layer", false), output],
            "Bars" => [series, energy, output],
            "Image" => [output],
            "LayerProperties" => [
                new("active", "活动", "Number", true),
                new("x", "位置 X", "Number", true), new("y", "位置 Y", "Number", true),
                new("anchorX", "锚点 X", "Number", true), new("anchorY", "锚点 Y", "Number", true),
                new("scaleX", "水平缩放", "Number", true), new("scaleY", "垂直缩放", "Number", true),
                new("rotation", "旋转（度）", "Number", true), new("opacity", "不透明度", "Number", true)
            ],
            "Backdrop" => [energy, new("motion", "运动", "Number", false), series, output],
            "Blend" => [new("bottom", "底层", "Layer", false), new("top", "前景", "Layer", false), output],
            "Shader" => [layer with { Id = "input" }, layer with { Id = "inputB", Name = "图层 B" },
                new("progress", "转场进度", "Number", false), energy, new("motion", "运动", "Number", false), series, output],
            "Output" => [layer],
            _ => throw new ArgumentException($"未知节点 {kind}")
        };
        var source = kind switch
        {
            "Code" => "return energy * energy;",
            "Draw" => "return new DrawCommand(240, 520, (float)(1440 * energy), 40, 0xFF73D8C1);",
            "Shader" => """
                uniform shader inputLayer;
                uniform float2 resolution;
                uniform float energy;
                half4 main(float2 p) {
                    half4 base = inputLayer.eval(p);
                    float glow = exp(-8.0 * abs(p.y / resolution.y - 0.66));
                    return base + half4(0.12, 0.34, 0.31, 0.0) * glow * energy;
                }
                """,
            _ => ""
        };
        return new(Guid.NewGuid(), kind, Kinds[kind], x, y) { Ports = ports, Source = source,
            Color = kind is "Ring" or "MarchBars" or "Stage" or "Lanes" or "MirrorSpectrum" ? 0 : 0xFF73D8C1 };
    }

    public static NodeGraph Default()
    {
        var input = Create("Audio", 30, 75);
        var spectrum = Create("Spectrum", 235, 20);
        var energy = Create("Energy", 235, 155);
        var bars = Create("Bars", 445, 20);
        var shader = Create("Shader", 655, 70);
        var output = Create("Output", 865, 70);
        return new([input, spectrum, energy, bars, shader, output],
        [
            new(input.Id, "audio", spectrum.Id, "audio"),
            new(input.Id, "audio", energy.Id, "audio"),
            new(spectrum.Id, "series", bars.Id, "series"),
            new(bars.Id, "layer", shader.Id, "input"),
            new(energy.Id, "energy", shader.Id, "energy"),
            new(shader.Id, "layer", output.Id, "layer")
        ]);
    }
}
