using System.Buffers;
using System.Text.Json;
using NATS.Client.Core;

namespace K4os.Orleans.Clustering.NATS;

/// <summary>NATS serializer backed by <c>System.Text.Json</c>.</summary>
/// <typeparam name="T">Serialized type.</typeparam>
public class NatsSystemJsonSerializer<T>: INatsSerializer<T>
{
    private readonly JsonSerializerOptions _options;
    private readonly INatsSerializer<T>? _next;

    /// <summary>Creates serializer.</summary>
    /// <param name="options">JSON options, defaults are used when null.</param>
    /// <param name="next">Next serializer in chain.</param>
    public NatsSystemJsonSerializer(
        JsonSerializerOptions? options = null,
        INatsSerializer<T>? next = null)
    {
        _options = options ?? new JsonSerializerOptions();
        _next = next;
    }
    
    /// <inheritdoc/>
    public void Serialize(IBufferWriter<byte> bufferWriter, T value)
    {
        var utfWriter = new Utf8JsonWriter(bufferWriter);
        JsonSerializer.Serialize(utfWriter, value, _options);
    }

    /// <inheritdoc/>
    public T? Deserialize(in ReadOnlySequence<byte> buffer)
    {
        var utfReader = new Utf8JsonReader(buffer);
        return JsonSerializer.Deserialize<T>(ref utfReader, _options);
    }

    /// <inheritdoc/>
    public INatsSerializer<T> CombineWith(INatsSerializer<T> next) =>
        new NatsSystemJsonSerializer<T>(_options, _next is null ? next : _next.CombineWith(next));
}
