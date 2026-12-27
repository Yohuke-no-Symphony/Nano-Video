using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using VisualMusic.Core.Projects;

namespace VisualMusic.Desktop.Scenes;

internal sealed partial class SceneDraft : ObservableObject
{
    private readonly SceneDefinition original;

    public SceneDraft(SceneDefinition original, SceneImage image, double aspect)
    {
        this.original = original;
        Aspect = aspect;
        title = original.Title;
        start = original.StartSeconds.ToString("R");
        transition = original.TransitionSeconds.ToString("R");
        this.image = image;
        variant = original.Variant.ToString(CultureInfo.InvariantCulture);
        centeredTransition = original.CenteredTransition;
        drift = original.Drift.ToString("R");
        anchorX = original.AnchorX.ToString("R");
        anchorY = original.AnchorY.ToString("R");
        startZoom = original.StartZoom.ToString("R");
        endZoom = original.EndZoom.ToString("R");
        panX = original.PanX.ToString("R");
        panY = original.PanY.ToString("R");
    }

    public double Aspect { get; }

    [ObservableProperty]
    private string title;

    [ObservableProperty]
    private string start;

    [ObservableProperty]
    private string transition;

    [ObservableProperty]
    private bool centeredTransition;

    [ObservableProperty]
    private string drift;

    [ObservableProperty]
    private SceneImage image;

    [ObservableProperty]
    private string variant;

    [ObservableProperty]
    private string anchorX;

    [ObservableProperty]
    private string anchorY;

    [ObservableProperty]
    private string startZoom;

    [ObservableProperty]
    private string endZoom;

    [ObservableProperty]
    private string panX;

    [ObservableProperty]
    private string panY;

    public double? StartValue => Parse(Start);

    public void SetAnchor(double x, double y)
    {
        AnchorX = Math.Clamp(x, 0, 1).ToString("0.######");
        AnchorY = Math.Clamp(y, 0, 1).ToString("0.######");
    }

    public SceneDefinition Build()
    {
        if (string.IsNullOrWhiteSpace(Title))
        {
            throw new InvalidDataException("请输入场景名称。");
        }
        if (!int.TryParse(Variant, NumberStyles.Integer, CultureInfo.InvariantCulture, out var variantId) || variantId < 0)
        {
            throw new InvalidDataException("变体编号需为 0 至 2147483647 的整数。");
        }
        if (StartValue is not { } time || time < 0 || Parse(Transition) is not { } duration || duration < 0)
        {
            throw new InvalidDataException("起点和转场需为非负秒数。");
        }

        var x = ReadFloat(AnchorX, "锚点 X");
        var y = ReadFloat(AnchorY, "锚点 Y");
        if (x is < 0 or > 1 || y is < 0 or > 1)
        {
            throw new InvalidDataException("锚点坐标需位于 0 与 1 之间。");
        }

        var startScale = ReadFloat(StartZoom, "起始缩放");
        var endScale = ReadFloat(EndZoom, "结束缩放");
        if (startScale <= 0 || endScale <= 0)
        {
            throw new InvalidDataException("缩放倍数必须大于 0。");
        }

        var amplitude = ReadFloat(Drift, "漂移幅度");
        if (amplitude is < 0 or > 1)
        {
            throw new InvalidDataException("漂移幅度需位于 0 与 1 之间。");
        }
        return original with
        {
            Title = Title.Trim(), StartSeconds = time, TransitionSeconds = duration,
            CenteredTransition = CenteredTransition, Drift = amplitude,
            ImageId = Image?.Id, Variant = variantId, AnchorX = x, AnchorY = y,
            StartZoom = startScale, EndZoom = endScale,
            PanX = ReadFloat(PanX, "水平平移"), PanY = ReadFloat(PanY, "垂直平移")
        };
    }

    public static double? Parse(string value)
    {
        if ((double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out var result)
            || double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result))
            && double.IsFinite(result))
        {
            return result;
        }
        return null;
    }

    private static float ReadFloat(string value, string label)
    {
        if (Parse(value) is not { } number || !float.IsFinite((float)number))
        {
            throw new InvalidDataException($"{label} 需要有效数值。");
        }
        return (float)number;
    }
}
