using System.Text.Json;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed partial class ShellViewModel
{
    private bool resetCommitted;
    private string? resetError;
    public string FactoryLabel => Translate("FactoryLabel");
    public string FactoryHint => Translate("FactoryHint");
    public string FactoryDelete => Translate("FactoryDelete");
    public string FactoryError => resetError is null ? "" : Translate(resetError);

    // The owner closes through the normal shutdown path immediately after a successful reset.
    internal bool TryFactoryReset(bool deleteProfiles, Func<string, bool> confirm)
    {
        if (resetCommitted)
            return false;

        bool Reject(string reason)
        {
            resetError = reason;
            PropertyChanged?.Invoke(this, new(nameof(FactoryError)));
            return false;
        }

        var scope = Translate(deleteProfiles ? "FactoryErase" : "FactoryKeep");
        if (!confirm($"{FactoryHint}\n\n{scope}\n\n{Translate("FactoryConfirm")}"))
            return false;

        // A modal dialog pumps messages. Recheck after confirmation, before changing anything.
        if (resetCommitted || Profiles.Busy || Mixer.HasPendingOperation || AudioDevices.HasPendingOperation)
            return Reject("FactoryBusy");

        var removedStartup = false;
        try
        {
            var current = store.Load();
            if (!store.CanAutoSave)
                return Reject("FactoryUnreadable");

            if (startup is not null && startup.IsEnabled())
            {
                startup.SetEnabled(false);
                removedStartup = true;
            }

            // Profiles include their shortcuts and optional processing presets.
            store.Save(new UserPreferences(Profiles: deleteProfiles ? null : current.Profiles));
            sessionPolicy?.ConfigureNewSessions(false, default);
            resetCommitted = true;
            return true;
        }
        catch (Exception error) when (IsStartupFailure(error) || error is JsonException)
        {
            report("preferences.reset", error);
            if (removedStartup)
            {
                try { startup!.SetEnabled(true); }
                catch (Exception recovery) when (IsStartupFailure(recovery))
                {
                    report("startup.restore", recovery);
                    ReadStartup(writeFailed: true);
                    return Reject("FactoryStartupRecovery");
                }
            }
            return Reject("FactoryFailed");
        }
    }
}
