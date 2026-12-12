using System.Security.Cryptography;
using System.Text;

namespace AudioControl.Core;

public enum ItemIcon { Automatic, Speaker, Headphones, Microphone, Music, Game, Chat }

public sealed record ItemAppearance(string Key, string Alias = "", ItemIcon Icon = ItemIcon.Automatic,
    bool Favorite = false, bool Hidden = false, int Order = 0)
{
    public const int AliasLimit = 64;
    public const int OrderLimit = 9999;

    public static string DeviceKey(string id) => "device:" + id;

    // Avoid persisting process paths. The process resolver guarantees a local canonical
    // path for exe: and an application identifier for app:. Transient groups stay anonymous.
    public static string? ApplicationKey(AudioSessionGroupKey group)
    {
        if (group.IsSystemSound)
            return "system";
        if (group.IsolatedSession is not null || group.ApplicationKey is not { Length: > 4 } key ||
            !(key.StartsWith("app:", StringComparison.Ordinal) || key.StartsWith("exe:", StringComparison.Ordinal)))
            return null;

        return "application:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }

    public static ItemAppearance[] Normalize(ItemAppearance[]? items) =>
        (items ?? []).Where(item => !string.IsNullOrWhiteSpace(item?.Key))
            .GroupBy(item => item.Key, StringComparer.Ordinal)
            .Where(group => group.Count() == 1)
            .Select(group => group.First())
            .Select(item => item with
            {
                Alias = item.Alias is { Length: <= AliasLimit } alias ? alias.Trim() : "",
                Icon = Enum.IsDefined(item.Icon) ? item.Icon : ItemIcon.Automatic,
                Order = Math.Clamp(item.Order, 0, OrderLimit)
            })
            .Where(item => item != new ItemAppearance(item.Key)).ToArray();
}
