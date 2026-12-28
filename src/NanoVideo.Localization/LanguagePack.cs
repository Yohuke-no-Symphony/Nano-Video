namespace NanoVideo.Localization;

public sealed record LanguagePack(string LanguageID, string LanguageName, IReadOnlyDictionary<string, string> Strings);
