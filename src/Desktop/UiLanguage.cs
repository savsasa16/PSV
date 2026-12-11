using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;

namespace PsvPrint.Desktop;

public static class UiLanguage
{
    private sealed record Entry(string Key, string Thai, string English);
    private static readonly Dictionary<string, Entry> Entries = Load();
    private static readonly string PreferenceFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PsvRemotePrint", "ui-language.txt");
    public static LanguageSource Source { get; } = new();
    public static string Current { get; private set; } = ReadPreference();

    private static Dictionary<string, Entry> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PsvPrint.Strings.json")
            ?? throw new InvalidOperationException("Language catalog is missing.");
        return JsonSerializer.Deserialize<Entry[]>(stream)!.ToDictionary(entry => entry.Key, StringComparer.Ordinal);
    }

    private static string ReadPreference()
    {
        try { return File.ReadAllText(PreferenceFile).Trim() == "en" ? "en" : "th"; }
        catch (IOException) { return "th"; }
        catch (UnauthorizedAccessException) { return "th"; }
    }

    public static void SetLanguage(string code, bool persist = true)
    {
        if (code is not ("th" or "en")) throw new ArgumentException("Supported languages are th and en.", nameof(code));
        if (persist)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PreferenceFile)!);
            var temporary = PreferenceFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.WriteAllText(temporary, code); File.Move(temporary, PreferenceFile, overwrite: true); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        Current = code;
        Source.Refresh();
    }

    public static string Get(string key, params object?[] values)
    {
        if (!Entries.TryGetValue(key, out var entry)) throw new KeyNotFoundException("Unknown language key: " + key);
        var text = Current == "en" ? entry.English : entry.Thai;
        return values.Length == 0 ? text : string.Format(CultureInfo.GetCultureInfo(Current == "en" ? "en-US" : "th-TH"), text, values);
    }

    public static T Bind<T>(T target, DependencyProperty property, Func<string> value) where T : DependencyObject
    {
        BindingOperations.SetBinding(target, property, new Binding(nameof(LocalizedValue.Value)) { Source = new LocalizedValue(value), Mode = BindingMode.OneWay });
        return target;
    }

    public sealed class LanguageSource : INotifyPropertyChanged
    {
        public string this[string key] => Get(key);
        public event PropertyChangedEventHandler? PropertyChanged;
        internal void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    private sealed class LocalizedValue : INotifyPropertyChanged
    {
        private readonly Func<string> value;
        public LocalizedValue(Func<string> value)
        {
            this.value = value;
            PropertyChangedEventManager.AddHandler(Source, Refresh, string.Empty);
        }
        public string Value => value();
        public event PropertyChangedEventHandler? PropertyChanged;
        private void Refresh(object? sender, PropertyChangedEventArgs args) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
    }
}

[MarkupExtensionReturnType(typeof(string))]
public sealed class TextExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => new Binding("[" + key + "]")
    { Source = UiLanguage.Source, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}

public sealed class LanguagePicker : StackPanel
{
    public LanguagePicker()
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Right;
        var thai = new Button { Content = "ไทย", Padding = new Thickness(12, 7, 12, 7), MinWidth = 50, Margin = new Thickness(0, 0, 6, 0) };
        var english = new Button { Content = "EN", Padding = new Thickness(12, 7, 12, 7), MinWidth = 50 };
        Children.Add(thai); Children.Add(english);
        void Refresh()
        {
            thai.IsEnabled = UiLanguage.Current != "th";
            english.IsEnabled = UiLanguage.Current != "en";
        }
        void Select(string code)
        {
            try { UiLanguage.SetLanguage(code); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "PSV language preferences"); }
        }
        thai.Click += (_, _) => Select("th"); english.Click += (_, _) => Select("en");
        PropertyChangedEventManager.AddHandler(UiLanguage.Source, (_, _) => Refresh(), string.Empty);
        Refresh();
    }
}
