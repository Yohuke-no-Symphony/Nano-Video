using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Projects;
using NanoVideo.Export;
using NanoVideo.Timeline;
using System.ComponentModel;
using System.Globalization;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ExportOptionsViewModel : ObservableObject
{
    private readonly ProjectDocument source;
    private readonly VideoTime duration;
    private bool adjusting;
    private int codec;
    private int container;
    private int preset;
    private string width;
    private string height;
    private string scale = "100";

    public ExportOptionsViewModel(ProjectDocument source, string directory)
    {
        this.source = source;
        duration = new TimelineEngine(source.Sequence).Duration;
        width = source.Width.ToString();
        height = source.Height.ToString();
        rate = VideoFormats.FormatRate(source.FrameRate);
        start = source.Range.Start.ToString("R");
        end = (source.Range.End ?? duration).ToString("R");
        codec = source.Export.Hevc ? 2 : 1;
        encodeMode = (int)source.Export.EncodeMode;
        decodeMode = (int)source.Export.DecodeMode;
        audio = source.Export.CopyCompatibleAudio ? 0 : 1;
        path = System.IO.Path.Combine(directory, source.TimelineName + ".mp4");
        Refresh(false);
    }

    public string Title => source.TimelineName;
    public string SourceFormat => $"{source.Width} × {source.Height}    {VideoFormats.FormatRate(source.FrameRate)} fps";
    public string[] Codecs { get; } = [UiLanguage.Get("HardwareAuto") + " · H.264", .. VideoExportCapabilities.All.Select(c => c.Title)];
    private static readonly (string Title, VideoCodec Codec, int Width, int Height)[] presets =
    [
        ("H.264 · 720p", VideoCodec.H264, 1280, 720),
        ("H.264 · 1080p", VideoCodec.H264, 1920, 1080),
        ("H.264 · 2160p", VideoCodec.H264, 3840, 2160),
        ("H.264 · 1080 × 1920", VideoCodec.H264, 1080, 1920),
        ("ProRes 4444 · Alpha", VideoCodec.ProRes4444, 0, 0)
    ];
    public string[] Presets { get; } = [UiLanguage.Get("Output.Match"), .. presets.Select(p => p.Title), UiLanguage.Get("Output.Custom")];
    public string[] Speeds { get; } = ["ultrafast", "superfast", "veryfast", "faster", "fast", "medium", "slow", "slower", "veryslow"];
    public string[] Containers => Spec.Containers
        .Select(c => c == VideoContainer.WebM ? "WebM" : c.Extension()[1..].ToUpperInvariant()).ToArray();
    public string[] AudioModes => AudioChoices.Select(a => a switch
    {
        AudioExportMode.CopyCompatible => UiLanguage.Get("Output.AutoCopy"),
        AudioExportMode.None => UiLanguage.Get("Output.NoAudio"),
        AudioExportMode.Pcm => "PCM · 48 kHz",
        AudioExportMode.Aac => "AAC",
        _ => "Opus"
    }).ToArray();
    public string[] Controls => EncodeMode == (int)HardwareMode.Gpu
        ? [UiLanguage.Get("HardwareAuto"), "VBR", "CBR"]
        : [UiLanguage.Get("HardwareAuto"), Spec.Codec == VideoCodec.Vp8 ? "CQ" : "CRF", "VBR", "CBR"];
    public bool HasHardware => Spec.Hardware;
    public bool ProRes => Spec.ProRes;
    public bool CustomRange => RangeMode == 2;
    public bool ShowQuality => !ProRes && Control == VideoRateControl.Quality;
    public bool ShowBitrate => !ProRes && (Control is VideoRateControl.Vbr or VideoRateControl.Cbr ||
        ShowQuality && Spec.Codec == VideoCodec.Vp8);
    public bool ShowAudioBitrate => SelectedAudio is AudioExportMode.Aac or AudioExportMode.Opus;
    public string QualityLabel => $"{UiLanguage.Get("Output.Quality")} ({Spec.Minimum}–{Spec.Maximum})";
    public string Extension => SelectedContainer.Extension();
    public VideoExportSettings? Settings { get; private set; }
    public bool CanExport => Settings is not null && !string.IsNullOrWhiteSpace(Path);
    public string Error { get; private set; } = "";
    public string Summary { get; private set; } = "";
    public string Timing { get; private set; } = "";
    private VideoExportCapabilities Spec => VideoExportCapabilities.Get((VideoCodec)Math.Max(0, Codec - 1));
    private VideoContainer SelectedContainer => Spec.Containers.ElementAtOrDefault(Container);
    private IReadOnlyList<AudioExportMode> AudioChoices => VideoExportCapabilities.AudioModes(SelectedContainer);
    private AudioExportMode SelectedAudio => AudioChoices.ElementAtOrDefault(Audio);
    private VideoRateControl Control => (VideoRateControl)(RateControl > 0 && EncodeMode == (int)HardwareMode.Gpu
        ? RateControl + 1 : RateControl);

    [ObservableProperty] private bool locked = true;
    [ObservableProperty] private int fit;
    [ObservableProperty] private string rate;
    [ObservableProperty] private int rangeMode;
    [ObservableProperty] private string start;
    [ObservableProperty] private string end;
    [ObservableProperty] private int encodeMode;
    [ObservableProperty] private int decodeMode;
    private int rateControl;
    [ObservableProperty] private int speed = 5;
    [ObservableProperty] private bool alpha;
    [ObservableProperty] private string quality = "20";
    [ObservableProperty] private string videoBitrate = "8";
    [ObservableProperty] private string audioBitrate = "256";
    private int audio;
    [ObservableProperty] private string path;

    // Replacing ItemsSource can write the previous selection back at a new index.
    public int Audio
    {
        get => audio;
        set
        {
            if (!adjusting && value >= 0 && value < AudioChoices.Count)
            {
                SetProperty(ref audio, value);
            }
        }
    }

    public int RateControl
    {
        get => rateControl;
        set
        {
            if (!adjusting && value >= 0 && value < Controls.Length)
            {
                SetProperty(ref rateControl, value);
            }
        }
    }

    public int Codec
    {
        get => codec;
        set
        {
            if (value < 0 || value >= Codecs.Length || value == codec || adjusting)
            {
                return;
            }
            ChangeCodec(value);
        }
    }

    private void ChangeCodec(int value)
    {
        adjusting = true;
        ClearSelections();
        codec = value;
        container = 0;
        audio = 0;
        rateControl = 0;
        EncodeMode = Spec.Hardware ? (int)source.Export.EncodeMode : (int)HardwareMode.Cpu;
        Quality = Spec.Maximum > 51 ? "32" : "20";
        Alpha = ProRes;
        SetExtension();
        adjusting = false;
        NotifyCodec();
    }

    private void ClearSelections()
    {
        // Avalonia preserves an equal item when the list changes, even if its index moved.
        container = -1;
        OnPropertyChanged(nameof(Container));
        audio = -1;
        rateControl = -1;
        OnPropertyChanged(nameof(Audio));
        OnPropertyChanged(nameof(RateControl));
    }

    private void NotifyCodec()
    {
        adjusting = true;
        foreach (var key in new[] { nameof(Codec), nameof(Containers), nameof(Container), nameof(HasHardware),
                     nameof(ProRes), nameof(AudioModes), nameof(Audio), nameof(Controls), nameof(RateControl),
                     nameof(QualityLabel), nameof(Extension) })
        {
            OnPropertyChanged(key);
        }
        adjusting = false;
        Refresh();
    }

    public int Container
    {
        get => container;
        set
        {
            if (value < 0 || value >= Spec.Containers.Count || adjusting || value == container)
            {
                return;
            }
            adjusting = true;
            container = value;
            audio = -1;
            OnPropertyChanged(nameof(Audio));
            audio = 0;
            SetExtension();
            OnPropertyChanged(nameof(Container));
            OnPropertyChanged(nameof(Extension));
            OnPropertyChanged(nameof(AudioModes));
            OnPropertyChanged(nameof(Audio));
            adjusting = false;
            Refresh();
        }
    }

    private void SetExtension()
    {
        if (!string.IsNullOrWhiteSpace(Path))
        {
            Path = System.IO.Path.ChangeExtension(Path, Extension);
        }
    }

    public int Preset
    {
        get => preset;
        set
        {
            if (value < 0 || value >= Presets.Length || value == preset || adjusting)
            {
                return;
            }
            if (value == Presets.Length - 1)
            {
                SetProperty(ref preset, value);
                return;
            }
            var selected = value == 0 ? default : presets[value - 1];
            var selectedCodec = value == 0 ? VideoExportSettings.From(source).Codec : selected.Codec;
            ChangeCodec((int)selectedCodec + 1);
            adjusting = true;
            var w = selected.Width > 0 ? selected.Width : source.Width;
            var h = selected.Height > 0 ? selected.Height : source.Height;
            Locked = w * (long)source.Height == h * (long)source.Width;
            Width = w.ToString();
            Height = h.ToString();
            Fit = 0;
            Rate = VideoFormats.FormatRate(source.FrameRate);
            DecodeMode = (int)source.Export.DecodeMode;
            if (value == 0)
            {
                audio = source.Export.CopyCompatibleAudio ? 0 : 1;
                OnPropertyChanged(nameof(Audio));
                RangeMode = 0;
            }
            UpdateScale();
            SetProperty(ref preset, value);
            adjusting = false;
            Refresh(false);
        }
    }

    public string Width
    {
        get => width;
        set => ChangeSize(ref width, value, nameof(Width));
    }

    public string Height
    {
        get => height;
        set => ChangeSize(ref height, value, nameof(Height));
    }

    public string Scale
    {
        get => scale;
        set => ChangeSize(ref scale, value, nameof(Scale));
    }

    private void ChangeSize(ref string field, string value, string name)
    {
        if (!SetProperty(ref field, value, name) || adjusting)
        {
            return;
        }
        adjusting = true;
        if (name == nameof(Scale))
        {
            if (TryScale(out var ratio))
            {
                Width = Even(source.Width * ratio);
                Height = Even(source.Height * ratio);
                Locked = true;
            }
        }
        else
        {
            if (Locked && int.TryParse(value, out var side) && side > 0)
            {
                if (name == nameof(Width))
                {
                    Height = Even(side * (double)source.Height / source.Width);
                }
                else
                {
                    Width = Even(side * (double)source.Width / source.Height);
                }
            }
            UpdateScale();
        }
        adjusting = false;
        Refresh();
    }

    private static string Even(double value) =>
        Math.Max(2, Math.Round(value / 2, MidpointRounding.AwayFromZero) * 2).ToString("0");

    private bool TryScale(out double ratio)
    {
        var parsed = double.TryParse(Scale, out var percent);
        ratio = percent / 100;
        return parsed && double.IsFinite(ratio) && ratio > 0 && ratio * Math.Max(source.Width, source.Height) <= int.MaxValue;
    }

    private void UpdateScale()
    {
        Scale = Locked && int.TryParse(Width, out var pixels) ? (100d * pixels / source.Width).ToString("0.####") : "";
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (adjusting || e.PropertyName is nameof(Width) or nameof(Height) or nameof(Scale) or nameof(Preset))
        {
            return;
        }
        if (e.PropertyName == nameof(EncodeMode))
        {
            adjusting = true;
            rateControl = -1;
            OnPropertyChanged(nameof(RateControl));
            rateControl = 0;
            OnPropertyChanged(nameof(Controls));
            OnPropertyChanged(nameof(RateControl));
            adjusting = false;
        }
        if (e.PropertyName == nameof(Locked))
        {
            adjusting = true;
            if (Locked && int.TryParse(Width, out var pixels))
            {
                Height = Even(pixels * (double)source.Height / source.Width);
            }
            UpdateScale();
            adjusting = false;
        }
        Refresh(e.PropertyName != nameof(Path));
    }

    private void Refresh(bool custom = true)
    {
        adjusting = true;
        if (custom)
        {
            PresetCustom();
        }
        Settings = null;
        Summary = Timing = Error = "";
        try
        {
            var candidate = Build();
            candidate.Validate(Path);
            var length = candidate.Range.Duration(duration);
            if (length <= 0)
            {
                throw new InvalidDataException(UiLanguage.Get("ExportEmptyTimeline"));
            }
            var count = candidate.FrameRate.CountFrames(candidate.Range.Start, length);
            Summary = $"{candidate.Geometry.Width} × {candidate.Geometry.Height}    {VideoFormats.FormatRate(candidate.FrameRate)} fps";
            Timing = $"{Spec.Title}  ·  {Containers[Container]}  ·  {length.Format()}  ·  " + UiLanguage.Format("Output.Frames", count);
            Settings = candidate;
        }
        catch (InvalidDataException ex)
        {
            Error = ex.Message;
        }
        catch (OverflowException)
        {
            Error = UiLanguage.Get("ExportInvalidDimensionsOrRange");
        }
        foreach (var name in new[] { nameof(Settings), nameof(CanExport), nameof(Error), nameof(Timing),
                     nameof(Summary), nameof(CustomRange), nameof(ShowBitrate), nameof(ShowQuality), nameof(ShowAudioBitrate) })
        {
            OnPropertyChanged(name);
        }
        adjusting = false;
    }

    private void PresetCustom()
    {
        if (preset != Presets.Length - 1)
        {
            preset = Presets.Length - 1;
            OnPropertyChanged(nameof(Preset));
        }
    }

    private VideoExportSettings Build()
    {
        if (!int.TryParse(Width, out var w) || !int.TryParse(Height, out var h) ||
            Locked && !TryScale(out _) || !VideoFormats.TryParseRate(Rate, out var fps))
        {
            throw new InvalidDataException(UiLanguage.Get("InvalidCanvasRate"));
        }
        var range = RangeMode == 0 ? source.Range : new VideoRange();
        if (CustomRange)
        {
            if (!VideoTime.TryParse(Start, fps, out var begin) || !VideoTime.TryParse(End, fps, out var finish))
            {
                throw new InvalidDataException(UiLanguage.Get("VideoRangeInvalid"));
            }
            range = new(begin, finish, source.Range.RestartAnimation);
        }
        int.TryParse(Quality, out var q);
        decimal.TryParse(VideoBitrate, NumberStyles.Number, CultureInfo.CurrentCulture, out var mbps);
        int.TryParse(AudioBitrate, out var kbps);
        if (ShowQuality && !int.TryParse(Quality, out _) || ShowBitrate && mbps is < .1m or > 200m ||
            ShowAudioBitrate && kbps is < 32 or > 512 || Audio < 0)
        {
            throw new InvalidDataException(UiLanguage.Get("Output.InvalidEncoding"));
        }
        return new(new(w, h, (ExportFit)Fit), fps, range)
        {
            Codec = Spec.Codec, Container = SelectedContainer, Alpha = Alpha, Quality = q,
            EncodeMode = (HardwareMode)EncodeMode, DecodeMode = (HardwareMode)DecodeMode,
            RateControl = Control, Speed = Speed, Audio = SelectedAudio,
            VideoBitrate = ShowBitrate ? (int)(mbps * 1000) * 1000 : 8000000,
            AudioBitrate = ShowAudioBitrate ? kbps * 1000 : 256000
        };
    }
}
