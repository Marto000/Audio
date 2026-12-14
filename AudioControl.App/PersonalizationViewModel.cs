using System.ComponentModel;
using System.Windows.Input;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed class PersonalizationViewModel : INotifyPropertyChanged
{
    private readonly Dictionary<string, ItemEditor> editors = new();
    private readonly Func<ItemAppearance[], bool> save;
    private readonly Func<string, string> translate;
    private string search = "";
    private bool professional;
    private bool showHidden;

    public PersonalizationViewModel(ItemAppearance[] items, Func<ItemAppearance[], bool> save,
        Func<string, string> translate)
    {
        this.save = save;
        this.translate = translate;
        foreach (var item in ItemAppearance.Normalize(items))
            editors.Add(item.Key, new(this, item, translate));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? FilterChanged;
    public event Action? AppearanceChanged;
    public string SearchLabel => translate("GlobalSearch");
    public string ShowHiddenLabel => translate("ShowHidden");
    public bool Browsing => string.IsNullOrWhiteSpace(Search);
    public bool Professional
    {
        get => professional;
        set
        {
            if (professional == value)
                return;
            professional = value;
            PropertyChanged?.Invoke(this, new(nameof(Professional)));
        }
    }

    public string Search
    {
        get => search;
        set
        {
            if (search == value)
                return;
            search = value ?? "";
            PropertyChanged?.Invoke(this, new(nameof(Search)));
            PropertyChanged?.Invoke(this, new(nameof(Browsing)));
            FilterChanged?.Invoke();
        }
    }

    public bool ShowHidden
    {
        get => showHidden;
        set
        {
            if (showHidden == value)
                return;
            showHidden = value;
            PropertyChanged?.Invoke(this, new(nameof(ShowHidden)));
            FilterChanged?.Invoke();
        }
    }

    internal AudioDeviceSnapshot WithAliases(AudioDeviceSnapshot snapshot) => snapshot with
    {
        Devices = snapshot.Devices.Select(device => Device(device.Id) is { Alias.Length: > 0 } editor
            ? device with { Name = editor.Display(device.Name ?? translate("AudioUnnamed")) } : device).ToArray()
    };

    public ItemEditor Device(string id) => Editor(ItemAppearance.DeviceKey(id));
    public ItemEditor? Application(AudioSessionGroupKey group) =>
        ItemAppearance.ApplicationKey(group) is { } key ? Editor(key) : null;

    private ItemEditor Editor(string key)
    {
        if (!editors.TryGetValue(key, out var item))
            editors.Add(key, item = new(this, new(key), translate));
        return item;
    }

    public bool Matches(string? name) =>
        Browsing || name?.Contains(Search.Trim(), StringComparison.CurrentCultureIgnoreCase) == true;

    internal void Change(ItemEditor editor, ItemAppearance next)
    {
        if (next == editor.Value)
            return;
        var entries = editors.Values.Select(item => item == editor ? next : item.Value)
            .Where(item => item != new ItemAppearance(item.Key)).ToArray();
        if (save(entries))
        {
            editor.Replace(next);
            AppearanceChanged?.Invoke();
        }
        else
            editor.Refresh();
    }

    public void Reset()
    {
        foreach (var item in editors.Values)
            item.Replace(new(item.Value.Key));
        ShowHidden = false;
        Search = "";
        AppearanceChanged?.Invoke();
    }

    public void UpdateLanguage()
    {
        foreach (var item in editors.Values)
            item.Refresh();
        PropertyChanged?.Invoke(this, new(null));
    }
}

internal sealed record IconOption(ItemIcon Icon, string Glyph, string Caption)
{
    public override string ToString() => $"{Glyph}  {Caption}";
}

internal sealed class ItemEditor : INotifyPropertyChanged
{
    private readonly PersonalizationViewModel owner;
    private readonly Func<string, string> translate;
    private static readonly string[] Glyphs = ["", "◖", "♫", "●", "♪", "✜", "✉"];
    public event PropertyChangedEventHandler? PropertyChanged;

    public ItemEditor(PersonalizationViewModel owner, ItemAppearance value, Func<string, string> translate)
    {
        this.owner = owner;
        this.translate = translate;
        Value = value;
        ToggleFavorite = new UiCommand(() => Favorite = !Favorite);
        ToggleHidden = new UiCommand(() => Hidden = !Hidden);
        Clear = new UiCommand(() => owner.Change(this, new(Value.Key)));
        Edit = new UiCommand(() => IsExpanded = true);
        Refresh();
    }

    public ItemAppearance Value { get; private set; }
    public bool IsDevice => Value.Key.StartsWith("device:", StringComparison.Ordinal);
    public string Title => translate("ItemEdit");
    public string AliasLabel => translate("ItemAlias");
    public string OrderLabel => translate("ItemOrder");
    public string IconLabel => translate("ItemIcon");
    public string ClearLabel => translate("ItemClear");
    public string FavoriteLabel => translate(Favorite ? "ItemUnfavorite" : "ItemFavorite");
    public string HideLabel => translate(Hidden ? "ItemRestore" : "ItemHide");
    public string Glyph => Glyphs[(int)Icon];
    public string Marker => (Favorite ? "★ " : "") + (Hidden ? translate("ItemHidden") + " " : "") + Glyph;
    public string Display(string original) => Alias.Length == 0 ? original : $"{Alias} ({original})";
    public int Rank => Order == 0 ? int.MaxValue : Order;
    public IconOption[] Options { get; private set; } = [];
    public ICommand ToggleFavorite { get; }
    public ICommand ToggleHidden { get; }
    public ICommand Clear { get; }
    public ICommand Edit { get; }

    public bool IsExpanded
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(IsExpanded)));
        }
    }

    public string Alias
    {
        get => Value.Alias;
        set
        {
            if (value is { Length: <= ItemAppearance.AliasLimit })
                owner.Change(this, Value with { Alias = value.Trim() });
        }
    }

    public int Order
    {
        get => Value.Order;
        set => owner.Change(this, Value with { Order = Math.Clamp(value, 0, ItemAppearance.OrderLimit) });
    }

    public ItemIcon Icon
    {
        get => Value.Icon;
        set
        {
            if (Enum.IsDefined(value))
                owner.Change(this, Value with { Icon = value });
        }
    }

    public bool Favorite
    {
        get => Value.Favorite;
        set => owner.Change(this, Value with { Favorite = value });
    }

    public bool Hidden
    {
        get => Value.Hidden;
        set => owner.Change(this, Value with { Hidden = value });
    }

    internal void Replace(ItemAppearance value)
    {
        Value = value;
        PropertyChanged?.Invoke(this, new(null));
    }

    internal void Refresh()
    {
        Options = Enum.GetValues<ItemIcon>().Select(icon =>
            new IconOption(icon, Glyphs[(int)icon], translate($"ItemIcon{icon}"))).ToArray();
        PropertyChanged?.Invoke(this, new(null));
    }
}
