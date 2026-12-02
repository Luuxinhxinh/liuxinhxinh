using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace DynamicIsland.Services;

/// <summary>
/// Multi-language engine supporting both original Russian keys and Vietnamese Island UI keys across 8 languages:
/// vi, en, ru, uk, es, de, pt, zh.
/// </summary>
public static class Loc
{
    public static readonly (string Code, string Name)[] Languages =
    [
        ("vi", "Tiếng Việt"), ("en", "English"), ("ru", "Русский"), ("uk", "Українська"), ("es", "Español"),
        ("de", "Deutsch"), ("pt", "Português"), ("zh", "中文"),
    ];

    public static string Lang { get; private set; } = "vi";
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("vi-VN");
    private static Dictionary<string, string> _table = new(StringComparer.Ordinal);

    /// <summary>"" = follow Windows (falls back to English for languages we don't have).</summary>
    public static string Resolve(string setting)
    {
        if (Languages.Any(l => l.Code == setting)) return setting;
        var os = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        if (os == "be") os = "ru";
        return Languages.Any(l => l.Code == os) ? os : "en";
    }

    public static void Init(string setting)
    {
        Lang = Resolve(setting);
        Culture = CultureInfo.GetCultureInfo(Lang switch
        {
            "vi" => "vi-VN", "en" => "en-US", "uk" => "uk-UA", "es" => "es-ES", "de" => "de-DE", "pt" => "pt-BR", "zh" => "zh-CN", _ => "ru-RU",
        });
        CultureInfo.DefaultThreadCurrentCulture = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
        Thread.CurrentThread.CurrentCulture = Culture;
        Thread.CurrentThread.CurrentUICulture = Culture;
        try
        {
            FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
                new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(Culture.IetfLanguageTag)));
        }
        catch { /* already set */ }

        _table = new Dictionary<string, string>(StringComparer.Ordinal);

        if (Lang == "vi")
        {
            // Russian keys translate to Vietnamese (with English fallback so raw Cyrillic never leaks);
            // Vietnamese keys stay natively in Vietnamese.
            LoadFlatJson("en", _table);
            LoadFlatJson("vi", _table);
            return;
        }

        if (Lang == "ru")
        {
            // Russian keys stay native Russian; Vietnamese Island & Settings keys translate to Russian (with English fallback).
            LoadFlatJson("island_en", _table);
            LoadFlatJson("settings_en", _table);
            LoadNestedJson("island_other", "ru", _table);
            LoadNestedJson("settings_other", "ru", _table);
            return;
        }

        // For en / uk / es / de / pt / zh:
        // 1. Load complete English baseline for Russian keys, Vietnamese Island keys, and Settings keys
        LoadFlatJson("en", _table);
        LoadFlatJson("island_en", _table);
        LoadFlatJson("settings_en", _table);

        // 2. Overlay target language tables
        if (Lang != "en")
        {
            LoadFlatJson(Lang, _table);
            LoadNestedJson("island_other", Lang, _table);
            LoadNestedJson("settings_other", Lang, _table);
        }
    }

    private static void LoadFlatJson(string resourceName, Dictionary<string, string> target)
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"DynamicIsland.Assets.lang.{resourceName}.json");
            if (s == null) return;
            var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(s);
            if (loaded == null) return;
            foreach (var kv in loaded)
                if (!string.IsNullOrEmpty(kv.Value)) target[kv.Key] = kv.Value;
        }
        catch (Exception e) { Log.Write("lang: " + e.Message); }
    }

    private static void LoadNestedJson(string resourceName, string langKey, Dictionary<string, string> target)
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"DynamicIsland.Assets.lang.{resourceName}.json");
            if (s == null) return;
            var all = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(s);
            if (all == null || !all.TryGetValue(langKey, out var map)) return;
            foreach (var kv in map)
                if (!string.IsNullOrEmpty(kv.Value)) target[kv.Key] = kv.Value;
        }
        catch (Exception e) { Log.Write("lang nested: " + e.Message); }
    }

    /// <summary>Translate a UI string (Russian or Vietnamese key) into the active language.</summary>
    public static string T(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        if (Lang == "ru" && HasCyrillic(s)) return s;
        if (Lang == "vi" && !HasCyrillic(s)) return s;
        return _table.TryGetValue(s, out var t) && t.Length > 0 ? t : s;
    }

    /// <summary>Translate a format string and fill in arguments.</summary>
    public static string F(string fmt, params object?[] args) => string.Format(Culture, T(fmt), args);

    private static bool HasCyrillic(string s) => s.Any(c => c is >= 'А' and <= 'я' or 'Ё' or 'ё');

    /// <summary>Translate every text the XAML declared under <paramref name="root"/>: texts, button captions, tool tips.</summary>
    public static void TranslateTree(DependencyObject root)
    {
        var seen = new HashSet<DependencyObject>();
        void Walk(DependencyObject d)
        {
            if (!seen.Add(d)) return;
            switch (d)
            {
                case Window win when win.Title.Length > 0:
                    win.Title = T(win.Title);
                    break;
                case TextBlock tb when tb.Inlines.Count <= 1 && tb.Text.Length > 0:
                    tb.Text = T(tb.Text);
                    break;
                case Views.WeightWaveText wt when wt.Text.Length > 0:
                    wt.Text = T(wt.Text);
                    break;
                case ContentControl cc when cc.Content is string s && s.Length > 0:
                    cc.Content = T(s);
                    break;
                case HeaderedItemsControl hc when hc.Header is string h && h.Length > 0:
                    hc.Header = T(h);
                    break;
            }
            if (d is FrameworkElement fe)
            {
                if (fe.ContextMenu != null) Walk(fe.ContextMenu);
                if (fe.ToolTip is string tip && tip.Length > 0) fe.ToolTip = T(tip);
                // "Name|glyph" tags (settings sections) and placeholder tags
                if (fe.Tag is string tag && tag.Length > 0)
                {
                    var bar = tag.IndexOf('|');
                    if (bar < 0)
                    {
                        if (HasCyrillic(tag) || _table.ContainsKey(tag)) fe.Tag = T(tag);
                    }
                    else
                    {
                        var head = tag[..bar];
                        if (HasCyrillic(head) || _table.ContainsKey(head)) fe.Tag = T(head) + tag[bar..];
                    }
                }
            }
            if (d is TextBlock { Inlines.Count: > 1 } multi)
                foreach (var run in multi.Inlines.OfType<System.Windows.Documents.Run>())
                    if (run.Text.Length > 0) run.Text = T(run.Text);

            foreach (var child in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
                Walk(child);
        }
        Walk(root);
    }
}
