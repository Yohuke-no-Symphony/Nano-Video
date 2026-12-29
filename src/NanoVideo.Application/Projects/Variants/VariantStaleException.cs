using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

public sealed class VariantStaleException() : InvalidOperationException(LanguageCatalog.Get("VariantStale"));
