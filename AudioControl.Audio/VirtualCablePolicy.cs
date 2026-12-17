using AudioControl.Core;

namespace AudioControl.Audio;

internal sealed record CableEndpoint(string Id, string Parent, AudioDirection Flow, AudioDeviceState State,
    AudioDeviceRoles Roles, string? Pin, bool IndependentMicrophone = false, string? Name = null);

internal sealed record CableDriver(string Parent, string Provider, string MatchingId, Version Version,
    string Inf, string Signer, bool CatalogVerified);

internal sealed record CableInventory(bool Complete, IReadOnlyList<CableEndpoint> Endpoints, IReadOnlyList<CableDriver> Drivers);

internal sealed record CableSelection(string Source, string Render, string Receiver, string? EchoReference = null);

// A validated variant records the complete set of pins, including endpoints currently disabled.
internal sealed record CableVariant(string Provider, string MatchingId, Version Version, string Signer,
    string RenderPin, string CapturePin, IReadOnlyDictionary<string, AudioDirection> Pins);

internal sealed record VerifiedCable(CableSelection Selection, CableDriver Driver,
    string SourceParent, string? ReferenceParent, string Topology);

internal static class VirtualCablePolicy
{
    private static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;

    // Adding a row requires a validated pin mapping, license and isolated transport evidence.
    private static readonly CableVariant[] ApprovedVariants = [];

    public static VerifiedCable? Evaluate(CableInventory inventory, CableSelection selection) =>
        Evaluate(inventory, selection, ApprovedVariants);

    internal static VerifiedCable? Evaluate(CableInventory inventory, CableSelection selection, IReadOnlyList<CableVariant> variants)
    {
        if (!inventory.Complete || inventory.Endpoints.Any(e =>
                string.IsNullOrWhiteSpace(e.Id) || string.IsNullOrWhiteSpace(e.Parent)) ||
            inventory.Endpoints.Select(e => e.Id).Distinct(Ids).Count() != inventory.Endpoints.Count)
            return null;

        var source = Find(selection.Source, AudioDirection.Input);
        var render = Find(selection.Render, AudioDirection.Output);
        var receiver = Find(selection.Receiver, AudioDirection.Input);
        if (source is not { IndependentMicrophone: true } || render is null || receiver is null ||
            !Ids.Equals(render.Parent, receiver.Parent) || Ids.Equals(source.Parent, render.Parent))
            return null;

        var reference = selection.EchoReference is null ? null : Find(selection.EchoReference, AudioDirection.Output);
        if (selection.EchoReference is not null &&
            (reference is null || Ids.Equals(reference.Parent, render.Parent) ||
             !reference.Roles.HasFlag(AudioDeviceRoles.Multimedia)))
            return null;

        var family = inventory.Endpoints.Where(e => Ids.Equals(e.Parent, render.Parent)).ToArray();
        if (family.Any(e => e.Roles != AudioDeviceRoles.None || string.IsNullOrWhiteSpace(e.Pin)) ||
            family.Select(e => e.Pin).Distinct(StringComparer.Ordinal).Count() != family.Length)
            return null;

        var drivers = inventory.Drivers.Where(d => Ids.Equals(d.Parent, render.Parent)).ToArray();
        if (drivers is not [var driver] || !driver.CatalogVerified || string.IsNullOrWhiteSpace(driver.Signer) ||
            !WindowsVirtualCableInventory.IsPublishedInf(driver.Inf))
            return null;

        var count = variants.Count(v => v.Provider == driver.Provider && Ids.Equals(v.MatchingId, driver.MatchingId) &&
            v.Version == driver.Version && v.Signer == driver.Signer && v.RenderPin == render.Pin &&
            v.CapturePin == receiver.Pin && v.Pins.Count == family.Length &&
            family.All(e => v.Pins.TryGetValue(e.Pin!, out var direction) && e.Flow == direction));
        if (count != 1)
            return null;

        // Length prefixes avoid collisions between opaque IDs with delimiter characters.
        var topology = string.Concat(family.OrderBy(e => e.Id, Ids)
            .Select(e => $"{e.Id.Length}:{e.Id}{e.Pin!.Length}:{e.Pin}:{(int)e.Flow}:{(int)e.State};"));
        return new(selection, driver, source.Parent, reference?.Parent, topology);

        CableEndpoint? Find(string id, AudioDirection flow) => inventory.Endpoints.SingleOrDefault(e =>
            Ids.Equals(e.Id, id) && e.Flow == flow && e.State == AudioDeviceState.Active);
    }

}
