using System.Text.Json;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Upshift.App.ViewModels;
using Upshift.Core.Hardware;
using Upshift.Core.Install;
using Upshift.Core.Store;

namespace Upshift.App.Views;

/// <summary>
/// The Upscaling tab as OptiScaler's control panel: presets for this card, render resolution and sharpening, "If the game has
/// problems" (spoofing, which of the game's upscalers OptiScaler takes over), and Advanced (XeSS model, the raw OptiScaler.ini
/// editor with Undo). Only settings the installed OptiScaler.ini has are shown. Store entries that provide an upscaler or
/// frame generation appear in those dropdowns once they're in the game.
/// </summary>
public sealed partial class OptiScalerOptionsView
{
    // ---------------- presets ----------------

    /// <summary>"Best quality / Balanced / Most FPS" for this card from the catalog; "Custom" once something else is changed.</summary>
    private FrameworkElement? PresetSection(GameCardViewModel card, IniFile ini, GpuInfo? gpu)
    {
        var set = OptiScalerSettings.PresetsFor(AppServices.Catalog, gpu);
        if (set is null || set.Presets.Count == 0 || set.Presets.All(p => OptiScalerSettings.PresetValues(p, ini).Count == 0)) return null;
        var current = OptiScalerSettings.CurrentPreset(set, ini);
        var box = Combo("Preset", set.Presets.Select(p => Item(p.Name, p.Name)).Append(Item("Custom", "Custom", enabled: false)));
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == current);
        box.SelectionChanged += async (_, _) =>
        {
            if (_building || box.SelectedItem is not ComboBoxItem { Tag: string name } || name == "Custom") return;
            var preset = set.Presets.First(p => p.Name == name);
            await Save(card, OptiScalerSettings.PresetValues(preset, ini));
        };
        var note = current == "Custom" ? "Custom: your own settings. Pick a preset to set render resolution and sharpening together." : set.Presets.First(p => p.Name == current).Note ?? "";
        return Group(box, Subtle(note));
    }

    // ---------------- plain-word settings ----------------

    /// <summary>One combo per setting in the group that this OptiScaler.ini has.</summary>
    private IEnumerable<FrameworkElement> SettingControls(GameCardViewModel card, IniFile ini, IniComments comments, GpuInfo? gpu, string group)
    {
        foreach (var setting in OptiScalerSettings.Offered(ini, gpu).Where(s => s.Group == group))
        {
            var choices = setting.Choices(ini, comments, gpu);
            var box = Combo(setting.Label, choices.Select((c, i) => Item(i.ToString(), c.Label)));
            var current = OptiScalerSettings.Current(setting, choices, ini);
            if (current is { } index) box.SelectedIndex = index;
            else { box.Items.Add(Item("hand", "Set by hand (in OptiScaler.ini)", enabled: false)); box.SelectedIndex = box.Items.Count - 1; }
            box.SelectionChanged += async (_, _) =>
            {
                if (_building || box.SelectedItem is not ComboBoxItem { Tag: string tag } || !int.TryParse(tag, out var i)) return;
                await Save(card, choices[i].Values);
            };
            yield return Group(box, Subtle(setting.Help));
        }
    }

    /// <summary>"Changes take effect the next time the game starts", or that it's running now.</summary>
    private static FrameworkElement ApplyNote(GameCardViewModel card)
    {
        var running = card.Info.TargetDir is { } dir && OptiScalerInstaller.RunningFrom(dir).Count > 0;
        return Subtle(running ? "The game is running: changes take effect after you restart it." : "Changes take effect the next time the game starts.");
    }

    /// <summary>OptiScaler.ini changed outside Upshift (OptiScaler's in-game menu → Save, or by hand): its values are shown and kept.</summary>
    private static FrameworkElement? InGameChangeNotice(string iniPath, InstallManifest manifest)
    {
        var entry = manifest.Added.FirstOrDefault(f => f.Path.Equals("OptiScaler.ini", StringComparison.OrdinalIgnoreCase));
        if (entry is null || !File.Exists(iniPath)) return null;
        string hash;
        try { hash = OptiScalerInstaller.Sha256(iniPath); } catch (IOException) { return null; }
        if (hash.Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase)) return null;
        return new InfoBar
        {
            IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational, Title = "Changed in the game",
            Message = $"OptiScaler.ini was saved outside Upshift ({File.GetLastWriteTime(iniPath):d MMM HH:mm}), for example from OptiScaler's in-game menu. " +
                      "The settings here show those values, and Upshift keeps them."
        };
    }

    // ---------------- If the game has problems / Advanced ----------------

    private FrameworkElement? ProblemsExpander(GameCardViewModel card, IniFile ini, IniComments comments, GpuInfo? gpu)
    {
        var controls = SettingControls(card, ini, comments, gpu, "problems").ToList();
        if (controls.Count == 0) return null;
        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(Subtle("Only change these if the game crashes, shows no upscaler choice, or looks wrong. The defaults suit most games."));
        foreach (var c in controls) body.Children.Add(c);
        return Expanded("If the game has problems", "game.problems", body);
    }

    private FrameworkElement AdvancedExpander(GameCardViewModel card, IniFile ini, IniComments comments, GpuInfo? gpu, string iniPath)
    {
        var body = new StackPanel { Spacing = 12 };
        foreach (var c in SettingControls(card, ini, comments, gpu, "advanced")) body.Children.Add(c);
        var edit = new Button { Content = UiText.Russian ? "Изменить OptiScaler.ini…" : "Edit OptiScaler.ini…" };
        AutomationProperties.SetName(edit, "Edit OptiScaler.ini");
        edit.Click += async (_, _) => await RawEditAsync(card, iniPath);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { edit } };
        if (LastEdits(card.Info.Id) is { Count: > 0 } edits)
        {
            var undo = new Button { Content = "Undo last edit" };
            AutomationProperties.SetName(undo, "Undo the last OptiScaler.ini edit");
            ToolTipService.SetToolTip(undo, string.Join("\n", edits[^1].Select(v => $"[{v.Section}] {v.Key} = {v.Value}")));
            undo.Click += async (_, _) =>
            {
                var previous = edits[^1];
                await Save(card, previous);
                edits.RemoveAt(edits.Count - 1);
                SaveEdits(card.Info.Id, edits);
                Build();
            };
            buttons.Children.Add(undo);
        }
        body.Children.Add(Group(buttons, Subtle("Every value OptiScaler documents, as text. Saved values are recorded like any other change, so Uninstall still puts the file back.")));
        return Expanded("Advanced", "game.advanced", body);
    }

    private static Expander Expanded(string header, string key, UIElement body)
    {
        var expander = new Expander { Header = UiText.T(header), Content = body, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(expander, header);
        Helpers.Sections.Bind(expander, key);
        return expander;
    }

    /// <summary>The raw editor: values that differ are saved through the usual change (recorded); new keys are refused.</summary>
    private async Task RawEditAsync(GameCardViewModel card, string iniPath)
    {
        if (ShowDialog is null) return;
        var before = File.ReadAllText(iniPath);
        var text = new TextBox
        {
            Text = before, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            FontSize = 12, Height = 420, MinWidth = 640
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(text, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(text, ScrollBarVisibility.Auto);
        AutomationProperties.SetName(text, "OptiScaler.ini text");
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Edit OptiScaler.ini", PrimaryButtonText = UiText.T("Save"), CloseButtonText = UiText.T("Cancel"), DefaultButton = ContentDialogButton.Close,
            Content = new StackPanel
            {
                Spacing = 8,
                Children = { Subtle("Change values after the = sign. Changes take effect the next time the game starts; Undo last edit puts the old values back."), text }
            }
        };
        dialog.Resources["ContentDialogMaxWidth"] = 900.0;
        if (await ShowDialog(dialog) != ContentDialogResult.Primary) return;
        var (changes, refused) = OptiScalerSettings.Diff(before, text.Text);
        if (refused.Count > 0)
            await Notice("Some lines weren't saved", $"OptiScaler.ini has no such setting: {string.Join(", ", refused.Take(8))}. Only values of settings it already has can be changed here.");
        if (changes.Count == 0) return;
        var old = IniFile.Parse(before);
        var undo = changes.Select(c => new IniSetting(c.Section, c.Key, old.Get(c.Section, c.Key) ?? "auto")).ToList();
        await Save(card, changes);
        var edits = LastEdits(card.Info.Id);
        edits.Add(undo);
        SaveEdits(card.Info.Id, edits.TakeLast(10).ToList());
        Build();
    }

    private sealed record SavedValue(string Section, string Key, string? Value);

    private static string EditsPath(string gameId) =>
        Path.Combine(AppServices.DataDir, "ini-edits", string.Concat(gameId.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)) + ".json");

    /// <summary>The raw edits' undo steps (old values), newest last.</summary>
    private static List<List<IniSetting>> LastEdits(string gameId)
    {
        try
        {
            var path = EditsPath(gameId);
            if (!File.Exists(path)) return new();
            var saved = JsonSerializer.Deserialize<List<List<SavedValue>>>(File.ReadAllText(path)) ?? new();
            return saved.Select(step => step.Select(v => new IniSetting(v.Section, v.Key, v.Value)).ToList()).ToList();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    private static void SaveEdits(string gameId, List<List<IniSetting>> edits)
    {
        try
        {
            var path = EditsPath(gameId);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (edits.Count == 0) { if (File.Exists(path)) File.Delete(path); return; }
            File.WriteAllText(path, JsonSerializer.Serialize(edits.Select(step => step.Select(v => new SavedValue(v.Section, v.Key, v.Value)).ToList()).ToList()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ---------------- choices from the Store ----------------

    /// <summary>Entries in this game that provide the kind ("upscaler", "framegen"), with how to choose them.</summary>
    private static List<(StoreEntry Entry, StoreSelect Select)> Providers(GameCardViewModel card, string kind) =>
        Services.StoreService.InGame(card.Info)
            .Select(i => Services.StoreService.Store.Find(i.EntryId) ?? i.Entry)
            .OfType<StoreEntry>()
            .Where(e => e.Provides?.Contains(kind) == true && e.Select?.ContainsKey(kind) == true)
            .Select(e => (e, e.Select![kind])).ToList();

    private static bool IsChosen(StoreSelect select, IniFile ini) =>
        select.Ini.All(v => OptiScalerSettings.Matches(ini.Get(v.Section, v.Key), v.Value));

    private static List<IniSetting> Values(IEnumerable<Core.Catalog.CatalogIniValue> values) =>
        values.Select(v => new IniSetting(v.Section, v.Key, v.Value)).ToList();

    /// <summary>A provider's model/preset options, when it's the one chosen.</summary>
    private FrameworkElement? ProviderOptions(GameCardViewModel card, IniFile ini, string kind)
    {
        var chosen = Providers(card, kind).FirstOrDefault(p => IsChosen(p.Select, ini));
        if (chosen.Entry is null || chosen.Select.Options.Count == 0) return null;
        var options = chosen.Select.Options;
        var box = Combo($"{chosen.Select.Label}: model", options.Select((o, i) => Item(i.ToString(), o.Label)));
        var current = options.FindIndex(o => o.Ini.All(v => OptiScalerSettings.Matches(ini.Get(v.Section, v.Key), v.Value)));
        if (current >= 0) box.SelectedIndex = current;
        box.SelectionChanged += async (_, _) =>
        {
            if (_building || box.SelectedItem is not ComboBoxItem { Tag: string tag } || !int.TryParse(tag, out var i)) return;
            await Save(card, Values(options[i].Ini));
        };
        return box;
    }

    /// <summary>The panel's heading line.</summary>
    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0) };
}
