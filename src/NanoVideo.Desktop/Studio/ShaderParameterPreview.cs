using System.Globalization;
using NanoVideo.Core.Projects;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Studio;

internal sealed record ShaderParameterPreview(string Name, string Key, string Value, string? Swatch,
    bool Inherited, bool Unmatched)
{
    public static ShaderParameterPreview[] List(MaterialAsset asset, MaterialProgram program, ProjectAsset[]? resources = null)
    {
        var fields = new MaterialParameterSet(asset, program, null);
        var textures = program.TextureBindings().ToDictionary();
        return [.. fields.Editable.Select(Current), .. fields.Unmatched.Select(Previous)];

        string Texture(Guid id) => id == Guid.Empty ? "—" :
            resources?.FirstOrDefault(item => item.Id == id)?.Name ?? id.ToString("D");

        ShaderParameterPreview Current(ShaderProperty field)
        {
            var key = field.Name;
            var inherited = MaterialEdits.HasValue(asset, field);
            var values = inherited && field.IsNumeric ? asset.Values[key] : field.Defaults;
            var color = field.Widget == "color" && values.Length is 3 or 4 ? Color(values) : null;
            var value = color ?? (field.Type, field.Widget) switch
            {
                ("Texture2D", "gradient") => Gradient(asset.Gradients.GetValueOrDefault(key, [0xFF000000, 0xFFFFFFFF])),
                ("Texture2D", "curve") => Curve(asset.Curves.GetValueOrDefault(key, [new(0, 0), new(1, 1)])),
                ("Texture2D", _) => Texture(textures.GetValueOrDefault(key)),
                ("SamplerState", _) => RuntimeEffectPass.SamplerMode(asset.Samplers.GetValueOrDefault(key, key)),
                (_, "enum") when values is [var index] && index >= 0 && index < field.Options.Length => field.Options[(int)index],
                (_, "toggle" or "bool") when values is [var flag] => flag == 0 ? "false" : "true",
                _ => Numbers(values)
            };
            return new(field.Title, key, value, color, inherited, false);
        }

        ShaderParameterPreview Previous(MaterialSetting setting)
        {
            var key = setting.Name;
            var value = setting.Kind switch
            {
                MaterialSettingKind.Texture => Texture(asset.Textures[key]),
                MaterialSettingKind.Sampler => RuntimeEffectPass.SamplerMode(asset.Samplers[key]),
                MaterialSettingKind.Gradient => Gradient(asset.Gradients[key]),
                MaterialSettingKind.Curve => Curve(asset.Curves[key]),
                _ => Numbers(asset.Values[key])
            };
            return new(key, key, value, null, false, true);
        }
    }

    private static string Color(float[] values)
    {
        byte Channel(int i) => (byte)Math.Clamp(Math.Round(values[i] * 255), 0, 255);
        return $"#{(values.Length == 4 ? Channel(3) : 255):X2}{Channel(0):X2}{Channel(1):X2}{Channel(2):X2}";
    }

    private static string Numbers(float[] values) =>
        string.Join(", ", values.Select(value => value.ToString("G", CultureInfo.InvariantCulture)));

    private static string Gradient(uint[] colors) => string.Join(" → ", colors.Select(color => $"#{color:X8}"));

    private static string Curve(Keyframe[] keys) =>
        string.Join(" → ", keys.Select(key => FormattableString.Invariant($"{key.Time:G}:{key.Value:G}")));
}
