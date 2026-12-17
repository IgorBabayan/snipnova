using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Snipnova.Application.Abstractions;
using Snipnova.Core.Input;

namespace Snipnova.Application.ViewModels;

/// <summary>One row of the Keyboard Shortcuts page.</summary>
public sealed partial class ShortcutEntryViewModel : ObservableObject
{
    private readonly KeyboardShortcutsViewModel _owner;
    private bool _updating;

    public ShortcutEntryViewModel(KeyboardShortcutsViewModel owner, ShortcutDefinition definition)
    {
        _owner = owner;
        Definition = definition;
        Refresh();
    }

    public ShortcutDefinition Definition { get; }
    public string Label => Definition.Label;
    public bool IsFixed => Definition.IsFixed;
    public bool IsEditable => !Definition.IsFixed;
    public string FixedKeys => Definition.FixedKeys ?? "";

    [ObservableProperty] private string _gesture = "";
    [ObservableProperty] private bool _isCustomized;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasMessage))] private string _message = "";

    public bool HasMessage => Message.Length > 0;

    [RelayCommand] private void Clear() => Gesture = "";

    [RelayCommand]
    private void Reset()
    {
        Message = _owner.Describe(_owner.Manager.Reset(Definition.Id));
        _owner.Changed(this, keepMessage: true);
    }

    /// <summary>Shows what the manager currently holds for this action.</summary>
    public void Refresh(bool keepMessage = false)
    {
        _updating = true;
        Gesture = _owner.Manager.Gesture(Definition.Id).ToString();
        IsCustomized = _owner.Manager.IsCustomized(Definition.Id);
        if (!keepMessage) Message = "";
        _updating = false;
    }

    partial void OnGestureChanged(string value)
    {
        if (_updating || IsFixed) return;
        HotkeyGesture.TryParse(value, out var gesture);
        // A shortcut that is already taken in this context is refused, and the row goes back to what it had.
        Message = _owner.Describe(_owner.Manager.Set(Definition.Id, gesture));
        _owner.Changed(this, keepMessage: true);
    }
}

public sealed class ShortcutGroupViewModel(string title, IReadOnlyList<ShortcutEntryViewModel> items)
{
    public string Title { get; } = title;
    public IReadOnlyList<ShortcutEntryViewModel> Items { get; } = items;
}

/// <summary>
/// The Keyboard Shortcuts settings page: every in-application shortcut grouped by the context it works in,
/// searchable, editable, and checked for conflicts within its context. Changes are saved immediately and
/// apply from the next capture on.
/// </summary>
public sealed partial class KeyboardShortcutsViewModel : ObservableObject
{
    private readonly ISettingsService _settings;
    private readonly Dictionary<string, ShortcutEntryViewModel> _entries;

    public KeyboardShortcutsViewModel(ISettingsService settings)
    {
        _settings = settings;
        Manager = new ShortcutManager(settings.Current.Shortcuts.Custom);
        _entries = Manager.Definitions.ToDictionary(d => d.Id, d => new ShortcutEntryViewModel(this, d));
        Rebuild();
    }

    public ShortcutManager Manager { get; }
    public ObservableCollection<ShortcutGroupViewModel> Groups { get; } = [];

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _hasResults = true;

    partial void OnSearchChanged(string value) => Rebuild();

    [RelayCommand]
    private void ResetAll()
    {
        Manager.ResetAll();
        foreach (var entry in _entries.Values) entry.Refresh();
        _ = _settings.SaveAsync();
    }

    internal string Describe(ShortcutConflict? conflict) =>
        conflict is { } c ? $"Already used by \"{c.Other.Label}\" in {ShortcutCatalog.ContextLabel(c.Other.Context).ToLowerInvariant()}." : "";

    internal void Changed(ShortcutEntryViewModel entry, bool keepMessage)
    {
        entry.Refresh(keepMessage);
        _ = _settings.SaveAsync();
    }

    private void Rebuild()
    {
        var matches = Manager.Search(Search).Select(d => d.Id).ToHashSet();
        Groups.Clear();
        foreach (var group in Manager.Definitions.Where(d => matches.Contains(d.Id)).GroupBy(d => d.Context))
            Groups.Add(new ShortcutGroupViewModel(ShortcutCatalog.ContextLabel(group.Key), [.. group.Select(d => _entries[d.Id])]));
        HasResults = Groups.Count > 0;
    }
}
