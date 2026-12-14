using AudioControl.Core;

namespace AudioControl.App;

internal sealed partial class ShellViewModel
{
    internal Guid GamingId { get; } = Guid.NewGuid();
    internal Guid EscapeId { get; } = Guid.NewGuid();
    private IProfileShortcuts? gamingKeys;
    private ProfileShortcut? registeredGaming;
    private string gamingStatus = "";
    private bool gamingVisible;
    public string GamingTitle => Translate("GamingTitle");
    public string GamingHint => Translate("GamingHint");
    public string GamingKeyLabel => Translate("GamingKey");
    public string GamingPositionLabel => Translate("GamingPosition");
    public string GamingOpacityLabel => Translate("GamingOpacity");
    public string GamingSaveLabel => Translate("GamingSave");
    public string GamingCloseLabel => Translate("GamingClose");
    public string GamingAppsLabel => Translate("GamingApps");
    public string GamingEmpty => Translate("GamingEmpty");
    public string GamingStatus => gamingStatus.Length == 0 ? "" : Translate(gamingStatus);
    public string[] GamingCorners => Enum.GetValues<GamingCorner>().Select(c => Translate($"Gaming{c}")).ToArray();
    public string GamingShortcut { get; set; }
    public int GamingPosition { get; set; }
    public int GamingOpacity { get; set; }
    public UiCommand SaveGaming { get; }
    internal GamingCorner Corner => Enum.IsDefined(preferences.Corner) ? preferences.Corner : GamingCorner.TopRight;
    internal double OverlayOpacity => Math.Clamp(preferences.GamingOpacity, 45, 100) / 100d;

    internal void AttachGaming(IProfileShortcuts keys)
    {
        gamingKeys = keys;
        if (GamingShortcut.Length == 0) return;
        if (ProfileShortcut.TryParse(GamingShortcut, out var gesture) && keys.Register(GamingId, gesture))
            registeredGaming = gesture;
        else
            gamingStatus = "ProfileShortcutConflict";
        Refresh();
    }

    private void SaveGamingSettings()
    {
        var text = GamingShortcut.Trim();
        ProfileShortcut? next = null;
        if (text.Length != 0)
        {
            if (!ProfileShortcut.TryParse(text, out var gesture))
            {
                gamingStatus = "ProfileShortcutInvalid";
                Refresh();
                return;
            }
            next = gesture;
        }
        var replace = next != registeredGaming;
        if (replace && next is { } key && gamingKeys?.Register(GamingId, key) != true)
        {
            gamingStatus = "ProfileShortcutConflict";
            Refresh();
            return;
        }

        gamingStatus = "";
        if (!Save(preferences with { GamingShortcut = text, GamingOpacity = Math.Clamp(GamingOpacity, 45, 100),
                Corner = GamingPosition is >= 0 and <= 3 ? (GamingCorner)GamingPosition : Corner }))
        {
            if (replace && next.HasValue) gamingKeys?.Unregister(GamingId, next.Value);
            return;
        }
        if (replace && registeredGaming is { } previous)
            gamingKeys?.Unregister(GamingId, previous);
        registeredGaming = next;
        gamingStatus = "GamingSaved";
        Refresh();
    }

    internal void SetGamingVisible(bool visible)
    {
        gamingVisible = visible;
        UpdateMeters();
    }
}
