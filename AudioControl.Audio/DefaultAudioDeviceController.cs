using AudioControl.Core;

namespace AudioControl.Audio;

public sealed class DefaultAudioDeviceController : IDefaultAudioDeviceControl
{
    private static readonly AudioDeviceRoles[] OrderedRoles =
        [AudioDeviceRoles.Console, AudioDeviceRoles.Multimedia, AudioDeviceRoles.Communications];
    private const AudioDeviceRoles KnownRoles =
        AudioDeviceRoles.Console | AudioDeviceRoles.Multimedia | AudioDeviceRoles.Communications;
    private readonly Func<IDefaultDeviceSession> open;
    private readonly Action<string, Exception> report;
    private readonly object gate = new();

    public DefaultAudioDeviceController(Action<string, Exception> report) : this(() => new DefaultDeviceSession(), report) { }

    internal DefaultAudioDeviceController(Func<IDefaultDeviceSession> open, Action<string, Exception> report)
    {
        this.open = open;
        this.report = report;
    }

    public Task<DefaultDeviceSupport> ProbeAsync(CancellationToken token) => Task.Run(() =>
    {
        lock (gate)
        {
            token.ThrowIfCancellationRequested();
            using var session = TryOpen(out var support);
            return support;
        }
    }, token);

    public Task<DefaultDeviceChangeResult> SetDefaultAsync(string id, AudioDirection direction, AudioDeviceRoles roles,
        CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Contains('\0'))
            throw new ArgumentException("Expected an endpoint ID.", nameof(id));
        if (direction is not (AudioDirection.Input or AudioDirection.Output))
            throw new ArgumentOutOfRangeException(nameof(direction));
        if (roles == AudioDeviceRoles.None || (roles & ~KnownRoles) != 0)
            throw new ArgumentOutOfRangeException(nameof(roles));

        return Task.Run(() =>
        {
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                var selected = OrderedRoles.Where(role => roles.HasFlag(role)).ToArray();
                using var session = TryOpen(out var support);
                if (session is null)
                {
                    var failure = support switch
                    {
                        DefaultDeviceSupport.Unsupported => DefaultRoleStatus.Unsupported,
                        DefaultDeviceSupport.AccessDenied => DefaultRoleStatus.AccessDenied,
                        _ => DefaultRoleStatus.Failed
                    };
                    return new DefaultDeviceChangeResult(selected.Select(role => new DefaultRoleResult(role, failure)).ToArray(), support);
                }

                // Verify all targets after the last setter. Windows can associate Console and Multimedia.
                var attempts = selected.Select(role => (Role: role, Status: TrySet(session, id, direction, role, token))).ToArray();
                var verified = attempts.Select(attempt => Verify(session, id, direction, attempt.Role, attempt.Status)).ToArray();
                return new DefaultDeviceChangeResult(verified, support);
            }
        }, token);
    }

    private IDefaultDeviceSession? TryOpen(out DefaultDeviceSupport support)
    {
        try
        {
            var session = open();
            support = DefaultDeviceSupport.Available;
            return session;
        }
        catch (Exception error) when (IsEndpointFailure(error))
        {
            report("audio.default.probe", error);
            support = StatusFor(error) switch
            {
                DefaultRoleStatus.Unsupported => DefaultDeviceSupport.Unsupported,
                DefaultRoleStatus.AccessDenied => DefaultDeviceSupport.AccessDenied,
                _ => DefaultDeviceSupport.Failed
            };
            return null;
        }
    }

    private DefaultRoleStatus TrySet(IDefaultDeviceSession session, string id, AudioDirection direction,
        AudioDeviceRoles role, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (!session.IsActive(id, direction))
                return DefaultRoleStatus.Unavailable;

            if (string.Equals(id, session.ReadDefault(direction, role), StringComparison.Ordinal))
                return DefaultRoleStatus.AlreadyDefault;

            if (!session.IsActive(id, direction))
                return DefaultRoleStatus.Unavailable;

            token.ThrowIfCancellationRequested();
            session.SetDefault(id, role);
            return DefaultRoleStatus.Applied;
        }
        catch (Exception error) when (IsEndpointFailure(error))
        {
            report("audio.default.write", error);
            return StatusFor(error);
        }
    }

    private DefaultRoleResult Verify(IDefaultDeviceSession session, string id, AudioDirection direction,
        AudioDeviceRoles role, DefaultRoleStatus status)
    {
        var shouldMatch = status is DefaultRoleStatus.Applied or DefaultRoleStatus.AlreadyDefault;
        try
        {
            var effective = session.ReadDefault(direction, role);
            if (shouldMatch && !string.Equals(id, effective, StringComparison.Ordinal))
                status = DefaultRoleStatus.Unverified;
            return new(role, status, effective, Verified: true);
        }
        catch (Exception error) when (IsEndpointFailure(error))
        {
            report("audio.default.verify", error);
            return new(role, shouldMatch ? DefaultRoleStatus.Unverified : status);
        }
    }

    private static bool IsEndpointFailure(Exception error) => AudioDeviceMonitor.IsReadFailure(error)
        || error is NotImplementedException or ArgumentException;

    private static DefaultRoleStatus StatusFor(Exception error)
    {
        if (error is NotSupportedException or InvalidCastException or NotImplementedException)
            return DefaultRoleStatus.Unsupported;
        if (error is UnauthorizedAccessException)
            return DefaultRoleStatus.AccessDenied;

        return error.HResult switch
        {
            unchecked((int)0x80040154) or unchecked((int)0x80040111) or unchecked((int)0x80004002)
                or unchecked((int)0x80004001) or unchecked((int)0x80070032) => DefaultRoleStatus.Unsupported,
            unchecked((int)0x80070005) => DefaultRoleStatus.AccessDenied,
            unchecked((int)0x80070490) or unchecked((int)0x8007048F) or unchecked((int)0x88890004)
                => DefaultRoleStatus.Unavailable,
            _ => DefaultRoleStatus.Failed
        };
    }
}

internal interface IDefaultDeviceSession : IDisposable
{
    bool IsActive(string id, AudioDirection direction);
    string? ReadDefault(AudioDirection direction, AudioDeviceRoles role);
    void SetDefault(string id, AudioDeviceRoles role);
}
