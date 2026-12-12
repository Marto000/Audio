using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AudioControl.Core;

public static class RoutingWire
{
    private const int MaxCharacters = 16384;
    private static readonly JsonSerializerOptions Options = new()
    {
        MaxDepth = 12,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static async Task<T?> ReadAsync<T>(TextReader reader, CancellationToken token)
    {
        var buffer = new char[1024];
        var message = new StringBuilder();
        while (true)
        {
            var count = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
            if (count == 0)
                break;
            if (message.Length + count > MaxCharacters)
                throw new InvalidDataException("Routing message exceeds the limit.");
            message.Append(buffer, 0, count);
        }

        return JsonSerializer.Deserialize<T>(message.ToString(), Options);
    }

    public static Task WriteAsync<T>(TextWriter writer, T value, CancellationToken token)
    {
        var message = JsonSerializer.Serialize(value, Options);
        if (message.Length > MaxCharacters)
            throw new InvalidDataException("Routing message exceeds the limit.");
        return writer.WriteAsync(message.AsMemory(), token);
    }
}
