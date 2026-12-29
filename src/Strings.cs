using System.Resources;

namespace PaperTodo;

public static class Strings
{
    private static readonly ResourceManager Manager = new("PaperTodo.Resources.Strings", typeof(Strings).Assembly);

    public static string Get(string key) =>
        Manager.GetString(key, UiLanguages.EffectiveUiCulture) ?? key;

    public static string Format(string key, params object[] args)
    {
        return string.Format(UiLanguages.EffectiveCulture, Get(key), args);
    }
}

internal static class CopyTranslationStrings
{
    private static readonly ResourceManager Manager = new(
        "PaperTodo.Resources.CopyTranslationStrings",
        typeof(CopyTranslationStrings).Assembly);

    internal static string Get(string key) =>
        Manager.GetString(key, UiLanguages.EffectiveUiCulture) ?? key;
}

internal static class TelemetryStrings
{
    private static readonly ResourceManager Manager = new("PaperTodo.Resources.TelemetryStrings", typeof(TelemetryStrings).Assembly);

    public static string Get(string key)
    {
        return Manager.GetString(key, UiLanguages.EffectiveUiCulture) ?? key;
    }
}
