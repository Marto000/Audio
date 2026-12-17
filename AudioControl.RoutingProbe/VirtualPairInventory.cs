using AudioControl.Audio;
using AudioControl.Core;
using NAudio.CoreAudioApi;

namespace AudioControl.RoutingProbe;

internal sealed record VirtualEndpoint(string Id, DataFlow Flow, string Parent, bool Default);
internal sealed record VirtualDriver(string Parent, string Provider, string Version, string MatchingId, bool Signed, string Signer);
internal sealed record VirtualPair(string Render, string Capture, VirtualDriver Driver)
{
    // The historical 4F test is scoped to one installation. Never infer a route from a display name.
    internal const string SteamParent = @"ROOT\SteamStreamingMicrophone\0000";
    internal const string SteamRender = "{0.0.0.00000000}.{8bc5389c-32d1-4487-ab1e-f136d6b5dbb9}";
    internal const string SteamCapture = "{0.0.1.00000000}.{47afa5d3-6bfd-496b-9b5b-d7bdea27acc6}";

    public bool IsHistoricalPair => Render == SteamRender && Capture == SteamCapture &&
        Driver.Parent.Equals(SteamParent, StringComparison.OrdinalIgnoreCase) &&
        Driver.Provider == "Valve Corporation" && Driver.Version == "8.33.15.17" &&
        Driver.Signed && Driver.Signer == "Microsoft Windows Hardware Compatibility Publisher";
}

internal sealed record VirtualPairInventory(VirtualPair? Steam, int CableCandidates)
{
    private static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;

    internal static VirtualPairInventory Evaluate(IReadOnlyList<VirtualEndpoint> active, IReadOnlyList<VirtualDriver> drivers)
    {
        if (active.Any(e => string.IsNullOrWhiteSpace(e.Id) || string.IsNullOrWhiteSpace(e.Parent)) ||
            active.Select(e => e.Id).Distinct(Ids).Count() != active.Count)
            throw new InvalidOperationException();

        VirtualPair? steam = null;
        var cables = 0;
        foreach (var group in active.GroupBy(e => e.Parent, Ids))
        {
            if (group.Count() != 2 || group.Any(e => e.Default) ||
                group.Count(e => e.Flow == DataFlow.Render) != 1 || group.Count(e => e.Flow == DataFlow.Capture) != 1)
                continue;
            var matches = drivers.Where(d => Ids.Equals(group.Key, d.Parent)).ToArray();
            if (matches is not [var driver] || !driver.Signed || string.IsNullOrWhiteSpace(driver.Signer) ||
                !Version.TryParse(driver.Version, out _))
                continue;

            var pair = new VirtualPair(group.Single(e => e.Flow == DataFlow.Render).Id,
                group.Single(e => e.Flow == DataFlow.Capture).Id, driver);
            if (pair.IsHistoricalPair)
                steam = pair;
            // Inventory only. These fields do not prove a cable or a particular channel mapping.
            if (driver.Parent.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase) &&
                driver.Provider == "VB-Audio Software" && Ids.Equals(driver.MatchingId, "VBAudioVACWDM"))
                cables++;
        }
        return new(steam, cables);
    }

    // Keep the 9E inventory scoped to active devices and reuse the catalog result during its marker.
    public static VirtualPairInventory Read(VirtualDriver? duringProbe)
    {
        var known = duringProbe is null ? null : new CableDriver(duringProbe.Parent, duringProbe.Provider,
            duringProbe.MatchingId, Version.Parse(duringProbe.Version), "", duringProbe.Signer, duringProbe.Signed);
        var inventory = WindowsVirtualCableInventory.Read(activeOnly: true, known);
        return Evaluate(inventory.Endpoints.Select(e => new VirtualEndpoint(e.Id,
            e.Flow == AudioDirection.Output ? DataFlow.Render : DataFlow.Capture, e.Parent,
            e.Roles != AudioDeviceRoles.None)).ToArray(), inventory.Drivers.Select(d => new VirtualDriver(d.Parent,
            d.Provider, d.Version.ToString(), d.MatchingId, d.CatalogVerified, d.Signer)).ToArray());
    }

    internal static bool IsPublishedInf(string inf) => WindowsVirtualCableInventory.IsPublishedInf(inf);
}
