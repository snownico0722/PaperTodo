using System.Globalization;
using System.IO;
using System.Resources;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace PaperTodo;

public static class Strings
{
    private static readonly ResourceManager Manager = new("PaperTodo.Resources.Strings", typeof(Strings).Assembly);
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo(UiLanguages.English);
    private static readonly Dictionary<string, string>? Custom = LoadCustomLanguage();

    internal static bool HasCustomLanguage => Custom != null;

    public static string Get(string key)
    {
        if (UiLanguages.IsCustomActive)
        {
            if (Custom != null && Custom.TryGetValue(key, out var value)) return value;
            return Manager.GetString(key, English) ?? key;
        }

        return Manager.GetString(key, UiLanguages.EffectiveUiCulture) ?? key;
    }

    public static string Format(string key, params object[] args)
    {
        return string.Format(UiLanguages.EffectiveCulture, Get(key), args);
    }

    // Read a single snapshot beside the executable. Never deserialize .resx objects or file references.
    private static Dictionary<string, string>? LoadCustomLanguage()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Strings.resx");
        if (!File.Exists(path)) return null;

        try
        {
            using var file = File.OpenRead(path);
            using var reader = XmlReader.Create(file, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 2 * 1024 * 1024
            });
            var root = XDocument.Load(reader, LoadOptions.PreserveWhitespace).Root;
            if (root == null || root.Name != "root") return null;

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var data in root.Elements("data"))
            {
                var key = (string?)data.Attribute("name");
                if (string.IsNullOrEmpty(key) || key == "ResourceTextVersion" ||
                    data.Attribute("type") != null || data.Attribute("mimetype") != null ||
                    data.Element("value") is not { HasElements: false } element) continue;

                var value = element.Value;
                if (string.IsNullOrWhiteSpace(value) || Manager.GetString(key, English) is not { } original ||
                    !HasValidSyntax(key, original, value)) continue;

                values.TryAdd(key, value);
            }
            return values.Count > 0 ? values : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            return null;
        }
    }

    private static bool HasValidSyntax(string key, string original, string value)
    {
        // Translations may reorder or repeat existing format items, but cannot add a new
        // index, alignment, format specifier or stray brace.
        static IEnumerable<string> Tokens(string text) =>
            Regex.Matches(text, @"\{[^{}]*\}|[{}]").Select(match => match.Value);

        if (!Tokens(original).ToHashSet(StringComparer.Ordinal).SetEquals(Tokens(value))) return false;

        // File dialogs use pipes between labels and patterns. Only the labels are translatable.
        if (key is "ImageFileDialogFilter" or "StudioFileFilter" or "StudioImageFilter")
        {
            var fields = value.Split('|');
            var expected = original.Split('|');
            return fields.Length == expected.Length &&
                fields.Where((_, i) => i % 2 == 1).SequenceEqual(expected.Where((_, i) => i % 2 == 1));
        }
        if (key is "NoteExportMarkdownZipType" or "NoteExportHtmlZipType" or "NoteExportMarkdownType" or "NoteExportHtmlType" or
            "EditorImageExportPng" or "EditorImageExportJpeg")
            return !value.Contains('|');

        return true;
    }
}
