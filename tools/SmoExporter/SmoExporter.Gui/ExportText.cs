using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace SmoExporter.Gui;

internal static class ExportText
{
    private static readonly Dictionary<string, string> English = Read("en");
    private static readonly Dictionary<string, string> Russian = Read("ru");
    private static Dictionary<string, string> _active = English;

    public static string Get(string key, params object?[] items)
    {
        string text = _active.GetValueOrDefault(key) ?? English[key];
        return items.Length == 0 ? text : string.Format(CultureInfo.CurrentCulture, text, items);
    }

    public static void Apply(ResourceDictionary resources, string language)
    {
        bool russian = language == "ru" || language == "system" &&
            CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru";
        _active = russian ? Russian : English;
        foreach (var (key, value) in _active)
            resources[key] = value;
    }

    private static Dictionary<string, string> Read(string language)
    {
        using Stream stream = typeof(ExportText).Assembly
            .GetManifestResourceStream($"SmoExporter.Gui.Strings.{language}.json")
            ?? throw new InvalidOperationException($"Missing exporter language resources for {language}.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
}
