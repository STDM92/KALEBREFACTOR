using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;

namespace KALEB.UI.Wpf.ViewModels;

public sealed partial class SettingsEditorViewModel : ObservableObject
{
    public ObservableCollection<SettingsSectionViewModel> Sections { get; } = new();

    [ObservableProperty]
    private bool isDirty;

    private string _originalNormalized = string.Empty;
    private readonly JsonSerializerOptions _minified = new() { WriteIndented = false };
    private readonly JsonSerializerOptions _indented = new() { WriteIndented = true };

    public void Load(string baseAppsettingsPath, string userAppsettingsPath)
    {

        var baseRoot = LoadRootOrEmpty(baseAppsettingsPath);
        var userRoot = LoadRootOrEmpty(userAppsettingsPath);

        // merged = base + user overrides
        var merged = DeepMerge(baseRoot, userRoot);
        Sections.Clear();

        foreach (var kvp in merged)
        {
            var name = kvp.Key;
            var node = kvp.Value;

            var section = new SettingsSectionViewModel(name)
            {
                // Top-Level-Value wenn kein Objekt und nicht null
                WasTopLevelValue = node is not JsonObject && node is not null
            };

            if (node is null)
            {
                // Null Section – nichts anzeigen
            }
            else if (node is JsonObject obj)
            {
                // JsonObject innerhalb der Section wird rekursiv aufgeflacht
                FlattenIntoEntries(prefix: string.Empty, obj, section.Entries);
                // Handler für Dirty-Tracking registrieren
                foreach (var entry in section.Entries)
                {
                    entry.PropertyChanged += EntryOnPropertyChanged;
                }
            }
            else
            {
                // Top-level ist kein Objekt -> als einzelner Wert editierbar machen
                var entry = SettingsEntryViewModel.FromJson(name, node);
                entry.PropertyChanged += EntryOnPropertyChanged;
                section.Entries.Add(entry);
            }

            Sections.Add(section);
        }

        _originalNormalized = Normalize(ToJsonObject());
        IsDirty = false;
    }

    public void SaveUserOverride(string userAppsettingsPath)
    {
        var root = ToJsonObject();
        var json = root.ToJsonString(_indented);

        var dir = Path.GetDirectoryName(userAppsettingsPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllText(userAppsettingsPath, json);

        _originalNormalized = Normalize(root);
        IsDirty = false;
    }


    private void EntryOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsEntryViewModel.ValueText))
        {
            RecomputeDirty();
        }
    }

    private void RecomputeDirty()
    {
        var normalized = Normalize(ToJsonObject());
        IsDirty = !string.Equals(normalized, _originalNormalized, StringComparison.Ordinal);
    }

    private string Normalize(JsonObject root) => root.ToJsonString(_minified);

    private static JsonObject LoadRootOrEmpty(string path)
    {
        if (!File.Exists(path))
            return new JsonObject();

        var text = File.ReadAllText(path);
        return JsonNode.Parse(text) as JsonObject
               ?? throw new InvalidOperationException($"JSON Root ist kein Objekt: {path}");
    }
    private static JsonObject DeepMerge(JsonObject baseObj, JsonObject overrideObj)
    {
        // clone base
        var result = JsonNode.Parse(baseObj.ToJsonString(new JsonSerializerOptions { WriteIndented = false })) as JsonObject
                     ?? new JsonObject();

        foreach (var (k, overrideNode) in overrideObj)
        {
            if (overrideNode is JsonObject overrideChild &&
                result[k] is JsonObject baseChild)
            {
                result[k] = DeepMerge(baseChild, overrideChild);
            }
            else
            {
                // arrays/primitives/null replace base
                result[k] = overrideNode?.DeepClone();
            }
        }

        return result;
    }

    private JsonObject ToJsonObject()
    {
        var root = new JsonObject();
        foreach (var section in Sections)
        {
            // Wenn die Section ursprünglich ein Top-Level-Value war (kein Objekt), dann speichern wir diesen Wert direkt.
            if (section.WasTopLevelValue)
            {
                var only = section.Entries.FirstOrDefault();
                root[section.Name] = only is null ? null : SettingsEntryViewModel.ToJsonNode(only);
            }
            else
            {
                // Section ist ein Objekt: baue verschachteltes Objekt aus den flachen Pfaden
                var obj = new JsonObject();
                foreach (var entry in section.Entries)
                {
                    var valueNode = SettingsEntryViewModel.ToJsonNode(entry);
                    SetByPath(obj, entry.Key, valueNode);
                }
                root[section.Name] = obj;
            }
        }
        return root;
    }

    public void Save(string appsettingsPath)
    {
        var root = ToJsonObject();
        var json = root.ToJsonString(_indented);
        File.WriteAllText(appsettingsPath, json);

        // Nach erfolgreichem Speichern: neuen Normalzustand setzen
        _originalNormalized = Normalize(root);
        IsDirty = false;
    }

    private static void FlattenIntoEntries(string prefix, JsonObject obj, ObservableCollection<SettingsEntryViewModel> target)
    {
        foreach (var prop in obj)
        {
            var keyPath = string.IsNullOrEmpty(prefix) ? prop.Key : prefix + "." + prop.Key;
            var value = prop.Value;

            if (value is JsonObject childObj)
            {
                // Nur Objekte rekursiv aufklappen
                FlattenIntoEntries(keyPath, childObj, target);
            }
            else
            {
                var entry = SettingsEntryViewModel.FromJson(keyPath, value);
                entry.PropertyChanged += (s, e) => { /* Handler wird beim Hinzufügen in Load ergänzt */ };
                target.Add(entry);
            }
        }
    }

    private static void SetByPath(JsonObject root, string dottedPath, JsonNode? value)
    {
        if (string.IsNullOrWhiteSpace(dottedPath))
        {
            throw new ArgumentException("Pfad darf nicht leer sein", nameof(dottedPath));
        }

        var parts = dottedPath.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            throw new ArgumentException("Pfad ist ungültig", nameof(dottedPath));

        JsonObject current = root;
        for (int i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            var isLeaf = i == parts.Length - 1;
            if (isLeaf)
            {
                current[part] = value;
            }
            else
            {
                var nextNode = current[part];
                if (nextNode is not JsonObject nextObj)
                {
                    nextObj = new JsonObject();
                    current[part] = nextObj;
                }
                current = nextObj;
            }
        }
    }
}

public sealed class SettingsSectionViewModel
{
    public string Name { get; }
    public string? Description { get; set; }
    public ObservableCollection<SettingsEntryViewModel> Entries { get; } = new();

    // Merker, falls diese Section ursprünglich ein Top-Level-Value war (kein Objekt)
    public bool WasTopLevelValue { get; init; }

    public SettingsSectionViewModel(string name)
    {
        Name = name;
    }
}

public sealed partial class SettingsEntryViewModel : ObservableObject
{
    public string Key { get; }
    public string DisplayKey => Key.Replace('.', ' ');

    [ObservableProperty]
    private string? valueText;

    public string TypeHint { get; }
    public JsonValueKind Kind { get; }


    private SettingsEntryViewModel(string key, string? valueText, string typeHint, JsonValueKind kind)
    {
        Key = key;
        ValueText = valueText;
        TypeHint = typeHint;
        Kind = kind;
    }

    public static SettingsEntryViewModel FromJson(string key, JsonNode? node)
    {
        if (node is null)
        {
            return new SettingsEntryViewModel(key, "null", "null", JsonValueKind.Null);
        }

        if (node is JsonArray or JsonObject)
        {
            var elem = node.Deserialize<JsonElement>();
            var raw = elem.GetRawText(); // minified
            var kind = elem.ValueKind; // Object/Array
            return new SettingsEntryViewModel(key, raw, kind == JsonValueKind.Array ? "array" : "object", kind);
        }

        // JsonValue: könnte String/Number/Bool sein
        var e = node.Deserialize<JsonElement>();
        switch (e.ValueKind)
        {
            case JsonValueKind.String:
                return new SettingsEntryViewModel(key, e.GetString(), "string", JsonValueKind.String);
            case JsonValueKind.Number:
                return new SettingsEntryViewModel(key, e.GetRawText(), "number", JsonValueKind.Number);
            case JsonValueKind.True:
            case JsonValueKind.False:
                return new SettingsEntryViewModel(key, e.GetRawText(), "bool", e.ValueKind);
            case JsonValueKind.Null:
                return new SettingsEntryViewModel(key, "null", "null", JsonValueKind.Null);
            default:
                // Fallback: Rohtext
                return new SettingsEntryViewModel(key, e.GetRawText(), e.ValueKind.ToString(), e.ValueKind);
        }
    }

    public static JsonNode? ToJsonNode(SettingsEntryViewModel vm)
    {
        var text = vm.ValueText ?? string.Empty;
        switch (vm.Kind)
        {
            case JsonValueKind.String:
                return JsonValue.Create(text);
            case JsonValueKind.Number:
                if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var dec))
                    return JsonValue.Create(dec);
                throw new FormatException($"Wert für '{vm.Key}' ist keine gültige Zahl (invariant): '{text}'.");
            case JsonValueKind.True:
            case JsonValueKind.False:
                if (bool.TryParse(text, out var b))
                    return JsonValue.Create(b);
                throw new FormatException($"Wert für '{vm.Key}' ist kein gültiges bool: '{text}'.");
            case JsonValueKind.Null:
                if (string.Equals(text.Trim(), "null", StringComparison.OrdinalIgnoreCase))
                    return JsonValue.Create((object?)null);
                // Nutzer wollte doch etwas anderes eingeben -> versuchen zu parsen
                // Fällt zurück auf Parse unten
                goto default;
            case JsonValueKind.Array:
            case JsonValueKind.Object:
                try
                {
                    return JsonNode.Parse(text);
                }
                catch (Exception ex)
                {
                    throw new FormatException($"Wert für '{vm.Key}' ist kein gültiges JSON: {ex.Message}");
                }
            default:
                // Sicherheitsnetz: versuche generisch zu parsen
                try
                {
                    var parsed = JsonNode.Parse(text);
                    return parsed;
                }
                catch
                {
                    // Behandle als String
                    return JsonValue.Create(text);
                }
        }
    }
}
