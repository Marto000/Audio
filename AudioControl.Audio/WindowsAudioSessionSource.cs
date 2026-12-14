using System.Runtime.InteropServices;
using System.Threading.Channels;
using AudioControl.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using static AudioControl.Audio.AudioSessionInterop;
using static AudioControl.Audio.CoreAudioInterop;
using IAudioSessionControl2 = AudioControl.Audio.AudioSessionInterop.IAudioSessionControl2;
using IAudioSessionEnumerator = AudioControl.Audio.AudioSessionInterop.IAudioSessionEnumerator;
using IAudioSessionEvents = AudioControl.Audio.AudioSessionInterop.IAudioSessionEvents;
using IAudioSessionManager2 = AudioControl.Audio.AudioSessionInterop.IAudioSessionManager2;
using IAudioSessionNotification = AudioControl.Audio.AudioSessionInterop.IAudioSessionNotification;

namespace AudioControl.Audio;

internal sealed class WindowsAudioSessionSource(IAudioProcessResolver resolver, Action changed,
    Action<string, Exception> report, SessionStartPolicy starts) : IAudioSessionSource
{
    private readonly CoreAudioInterop.IMMDeviceEnumerator enumerator = CreateEnumerator();
    private readonly Dictionary<string, EndpointWatch> endpoints = new(StringComparer.Ordinal);

    public AudioSessionInventory Read(IReadOnlyList<AudioSessionEndpoint> outputs, bool forceEnumeration)
    {
        var ids = outputs.Select(endpoint => endpoint.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in endpoints.Keys.Where(id => !ids.Contains(id)).ToArray())
            RemoveEndpoint(id);

        var sessions = new List<AudioSession>();
        var hasErrors = false;
        foreach (var output in outputs)
        {
            try
            {
                if (!endpoints.TryGetValue(output.Id, out var watch))
                {
                    var id = output.Id;
                    watch = new EndpointWatch(OpenManager(id), resolver, () => IsEndpointActive(id), changed, report, starts);
                    endpoints.Add(output.Id, watch);
                    watch.Refresh();
                }
                else if (forceEnumeration)
                    watch.Refresh();

                var inventory = watch.Read(output);
                sessions.AddRange(inventory.Sessions);
                hasErrors |= inventory.HasErrors;
            }
            catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error))
            {
                report("audio.sessions.endpoint", error);
                RemoveEndpoint(output.Id);
                hasErrors = true;
            }
        }

        return new(sessions.AsReadOnly(), hasErrors);
    }

    public ISessionVolume? Resolve(AudioSessionTarget target) =>
        endpoints.TryGetValue(target.Key.EndpointId, out var watch) && IsEndpointActive(target.Key.EndpointId)
            ? watch.Resolve(target) : null;

    private bool IsEndpointActive(string id)
    {
        if (enumerator.GetDevice(id, out var device) < 0)
            return false;

        try { return device.GetState(out var state) >= 0 && state == DeviceState.Active; }
        finally { Release(device); }
    }

    public IReadOnlyDictionary<AudioSessionKey, int> ReadPeaks()
    {
        var peaks = new Dictionary<AudioSessionKey, int>();
        foreach (var watch in endpoints.Values)
            watch.ReadPeaks(peaks);

        return peaks;
    }

    public void Dispose()
    {
        try
        {
            foreach (var id in endpoints.Keys.ToArray())
                RemoveEndpoint(id);
        }
        finally { Release(enumerator); }
    }

    private IAudioSessionManager2 OpenManager(string endpointId)
    {
        Check(enumerator.GetDevice(endpointId, out var device));
        try
        {
            var iid = typeof(IAudioSessionManager2).GUID;
            Check(device.Activate(in iid, InProcessServer, 0, out var service));
            try { return (IAudioSessionManager2)service; }
            catch
            {
                Release(service);
                throw;
            }
        }
        finally { Release(device); }
    }

    private void RemoveEndpoint(string id)
    {
        if (endpoints.Remove(id, out var watch))
            watch.Dispose();
    }

    private sealed class EndpointWatch : IDisposable
    {
        private readonly IAudioSessionManager2 manager;
        private readonly IAudioProcessResolver resolver;
        private readonly Func<bool> endpointActive;
        private readonly Action changed;
        private readonly Action<string, Exception> report;
        private readonly Dictionary<string, SessionWatch> sessions = new(StringComparer.Ordinal);
        private readonly Channel<Arrival> arrivals = Channel.CreateBounded<Arrival>(256);
        private readonly SessionStartPolicy starts;
        private int overflow;
        private readonly SessionArrival callback;
        private bool registered;
        private bool importFailed;

        public EndpointWatch(IAudioSessionManager2 manager, IAudioProcessResolver resolver, Func<bool> endpointActive, Action changed,
            Action<string, Exception> report, SessionStartPolicy starts)
        {
            this.starts = starts;
            this.manager = manager;
            this.resolver = resolver;
            this.endpointActive = endpointActive;
            this.changed = changed;
            this.report = report;
            callback = new SessionArrival(arrivals.Writer, starts, changed, () =>
            {
                Interlocked.Exchange(ref overflow, 1);
                changed();
            });
        }

        private void DrainArrivals()
        {
            while (arrivals.Reader.TryRead(out var arrival))
                Import(arrival.Pointer, arrival.Policy);
        }

        public void Refresh()
        {
            importFailed = false;
            DrainArrivals();
            if (!registered)
            {
                try
                {
                    Check(manager.RegisterSessionNotification(callback));
                    registered = true;
                }
                catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error))
                {
                    report("audio.sessions.subscribe", error);
                }
            }

            // GetCount arms delivery of new-session notifications.
            Check(manager.GetSessionEnumerator(out var collection));
            try
            {
                Check(collection.GetCount(out var count));
                for (var index = 0; index < count; index++)
                {
                    try
                    {
                        Check(collection.GetSession(index, out var pointer));
                        Import(pointer);
                    }
                    catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error))
                    {
                        report("audio.sessions.item", error);
                        importFailed = true;
                    }
                }
            }
            finally { Release(collection); }

            foreach (var session in sessions.Values)
                session.RequestRefresh();
        }

        public AudioSessionInventory Read(AudioSessionEndpoint output)
        {
            DrainArrivals();

            if (Interlocked.Exchange(ref overflow, 0) != 0)
                Refresh();

            var values = new List<AudioSession>(sessions.Count);
            var hasErrors = !registered || importFailed;
            foreach (var key in sessions.Keys.ToArray())
            {
                var watch = sessions[key];
                try
                {
                    var value = watch.Read(new AudioSessionKey(output.Id, key), output.Name);
                    if (watch.ApplyStartLevel(starts, value))
                        value = watch.Read(value.Key, output.Name);
                    values.Add(value);
                    if (value.State is AudioStreamState.Expired || value.ProcessExited)
                        RemoveSession(key);
                    else
                        hasErrors |= !watch.EventsRegistered;
                }
                catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error))
                {
                    report("audio.sessions.session", error);
                    hasErrors = true;
                    RemoveSession(key);
                }
            }

            return new(values, hasErrors);
        }

        public ISessionVolume? Resolve(AudioSessionTarget target)
        {
            if (!sessions.TryGetValue(target.Key.InstanceKey, out var session) || session.Value?.ControlTarget != target)
                return null;

            session.Reconcile();
            return session;
        }

        public void ReadPeaks(Dictionary<AudioSessionKey, int> peaks)
        {
            foreach (var session in sessions.Values)
            {
                if (session.Value is { } value && session.ReadPeak() is int peak)
                    peaks.Add(value.Key, peak);
            }
        }

        private void Import(nint pointer, SessionStartPolicy.Setting? policy = null)
        {
            if (pointer == 0)
                return;

            object? instance = null;
            try
            {
                instance = Marshal.GetObjectForIUnknown(pointer);
                var session = (IAudioSessionControl2)instance;
                var instanceId = ReadString(session.GetSessionInstanceIdentifier);
                string key;
                if (!string.IsNullOrEmpty(instanceId))
                    key = "instance:" + instanceId;
                else
                {
                    // Hold the session RCW for the lifetime of this transient identity.
                    var identity = Marshal.GetIUnknownForObject(instance);
                    try { key = $"runtime:{identity:X}"; }
                    finally { Marshal.Release(identity); }
                }

                if (sessions.ContainsKey(key))
                    return;

                var watch = new SessionWatch(session, instanceId, resolver, endpointActive, changed, report);
                watch.InitialSetting = policy;
                sessions.Add(key, watch);
                instance = null; // Ownership transferred to the watch.
            }
            catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error))
            {
                report("audio.sessions.import", error);
                importFailed = true;
            }
            finally
            {
                if (instance is not null)
                    Release(instance);
                Marshal.Release(pointer);
            }
        }

        private void RemoveSession(string key)
        {
            if (sessions.Remove(key, out var watch))
                watch.Dispose();
        }

        public void Dispose()
        {
            arrivals.Writer.TryComplete();
            try
            {
                if (registered)
                    Check(manager.UnregisterSessionNotification(callback));
            }
            catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error))
            {
                report("audio.sessions.unsubscribe", error);
            }
            finally
            {
                while (arrivals.Reader.TryRead(out var arrival))
                    Marshal.Release(arrival.Pointer);

                try
                {
                    foreach (var key in sessions.Keys.ToArray())
                        RemoveSession(key);
                }
                finally { Release(manager); }
            }
        }
    }

    private readonly record struct Arrival(nint Pointer, SessionStartPolicy.Setting? Policy);

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class SessionArrival(ChannelWriter<Arrival> arrivals, SessionStartPolicy starts, Action changed, Action overflow) : IAudioSessionNotification
    {
        public int OnSessionCreated(nint session)
        {
            if (session == 0)
                return 0;

            Marshal.AddRef(session);
            if (arrivals.TryWrite(new(session, starts.Current)))
                changed();
            else
            {
                Marshal.Release(session);
                overflow();
            }

            return 0;
        }
    }
}
