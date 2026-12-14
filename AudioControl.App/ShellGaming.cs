using AudioControl.Core;

namespace AudioControl.App;

internal sealed partial class ShellViewModel
{
    private enum GamingAction { Panel, OutputUp, OutputDown, OutputMute, InputUp, InputDown, InputMute }

    internal Guid EscapeId { get; } = Guid.NewGuid();
    internal event Action<bool, bool>? GamingRequested;
    private IProfileShortcuts? gamingKeys;
    private Dictionary<ProfileShortcut, (Guid Id, GamingAction Action)> registeredGaming = [];
    private string gamingStatus = "";
    private GamingAction? failedAction;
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
    public string GamingStandaloneLabel => Translate("GamingStandalone");
    public string GamingOpenLabel => Translate("GamingOpen");
    public string GamingAudioHint => Translate("GamingAudioHint");
    public string GamingStatus => failedAction is { } action
        ? $"{(action == GamingAction.Panel ? GamingKeyLabel : Translate($"Gaming{action}"))} · {Translate(gamingStatus)}"
        : gamingStatus.Length == 0 ? "" : Translate(gamingStatus);
    public string[] GamingCorners => Enum.GetValues<GamingCorner>().Select(c => Translate($"Gaming{c}")).ToArray();
    public string GamingShortcut { get; set; }
    public string OutputUpKey { get; set; }
    public string OutputUpKeyLabel => Translate("GamingOutputUp");
    public string OutputDownKey { get; set; }
    public string OutputDownKeyLabel => Translate("GamingOutputDown");
    public string OutputMuteKey { get; set; }
    public string OutputMuteKeyLabel => Translate("GamingOutputMute");
    public string InputUpKey { get; set; }
    public string InputUpKeyLabel => Translate("GamingInputUp");
    public string InputDownKey { get; set; }
    public string InputDownKeyLabel => Translate("GamingInputDown");
    public string InputMuteKey { get; set; }
    public string InputMuteKeyLabel => Translate("GamingInputMute");
    public bool GamingStandalone { get; set; }
    public int GamingPosition { get; set; }
    public int GamingOpacity { get; set; }
    public UiCommand SaveGaming { get; }
    public UiCommand OpenGamingWindow { get; }
    internal GamingCorner Corner => Enum.IsDefined(preferences.Corner) ? preferences.Corner : GamingCorner.TopRight;
    internal double OverlayOpacity => Math.Clamp(preferences.GamingOpacity, 45, 100) / 100d;

    internal void AttachGaming(IProfileShortcuts keys)
    {
        gamingKeys = keys;
        ConfigureGaming(save: false);
    }

    private void SaveGamingSettings() => ConfigureGaming(save: true);

    private void ConfigureGaming(bool save)
    {
        var settings = preferences with
        {
            GamingShortcut = GamingShortcut.Trim(), GamingStandalone = GamingStandalone,
            GamingOpacity = Math.Clamp(GamingOpacity, 45, 100),
            Corner = GamingPosition is >= 0 and <= 3 ? (GamingCorner)GamingPosition : Corner,
            AudioHotkeys = new(OutputUpKey.Trim(), OutputDownKey.Trim(), OutputMuteKey.Trim(),
                InputUpKey.Trim(), InputDownKey.Trim(), InputMuteKey.Trim())
        };
        var requested = new Dictionary<GamingAction, string>
        {
            [GamingAction.Panel] = settings.GamingShortcut,
            [GamingAction.OutputUp] = settings.AudioHotkeys.OutputUp,
            [GamingAction.OutputDown] = settings.AudioHotkeys.OutputDown,
            [GamingAction.OutputMute] = settings.AudioHotkeys.OutputMute,
            [GamingAction.InputUp] = settings.AudioHotkeys.InputUp,
            [GamingAction.InputDown] = settings.AudioHotkeys.InputDown,
            [GamingAction.InputMute] = settings.AudioHotkeys.InputMute,
        };

        // Keep registrations by gesture so two actions can swap shortcuts atomically.
        var next = new Dictionary<ProfileShortcut, (Guid Id, GamingAction Action)>();
        failedAction = null;
        gamingStatus = "";
        foreach (var (action, text) in requested)
        {
            if (text.Length == 0) continue;
            var valid = ProfileShortcut.TryParse(text, out var gesture);
            var reuse = registeredGaming.TryGetValue(gesture, out var current);
            var id = reuse ? current.Id : Guid.NewGuid();
            if (!valid || next.ContainsKey(gesture) || (!reuse && gamingKeys?.Register(id, gesture) != true))
            {
                failedAction = action;
                gamingStatus = valid ? "ProfileShortcutConflict" : "ProfileShortcutInvalid";
                if (save) break;
                continue; // At startup keep all other available shortcuts.
            }
            next.Add(gesture, (id, action));
        }

        if (save && (failedAction.HasValue || !Save(settings)))
        {
            foreach (var added in next.Keys.Except(registeredGaming.Keys))
                gamingKeys?.Unregister(next[added].Id, added);
        }
        else
        {
            foreach (var removed in registeredGaming.Keys.Except(next.Keys))
                gamingKeys?.Unregister(registeredGaming[removed].Id, removed);
            registeredGaming = next;
            if (save) gamingStatus = "GamingSaved";
        }
        Refresh();
    }

    internal bool HandleGamingShortcut(Guid id)
    {
        foreach (var binding in registeredGaming.Values)
        {
            if (binding.Id != id) continue;
            switch (binding.Action)
            {
                case GamingAction.Panel: GamingRequested?.Invoke(preferences.GamingStandalone, true); break;
                case GamingAction.OutputUp: Adjust(AudioDevices.Featured, 2); break;
                case GamingAction.OutputDown: Adjust(AudioDevices.Featured, -2); break;
                case GamingAction.OutputMute: AudioDevices.Featured?.ToggleMute.Execute(null); break;
                case GamingAction.InputUp: Adjust(AudioDevices.FeaturedInput, 2); break;
                case GamingAction.InputDown: Adjust(AudioDevices.FeaturedInput, -2); break;
                case GamingAction.InputMute: AudioDevices.FeaturedInput?.ToggleMute.Execute(null); break;
            }
            return true;
        }
        return false;

        static void Adjust(AudioEndpointRowViewModel? row, int delta)
        {
            if (row is { CanVolume: true })
                row.SliderValue = Math.Clamp(row.SliderValue + delta, 0, 100);
        }
    }

    internal void SetGamingVisible(bool visible)
    {
        gamingVisible = visible;
        UpdateMeters();
    }
}
