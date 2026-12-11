using System.Text.Json;
using Orleans.Storage;

namespace Demo.Configuration;

/// <summary>Plain System.Text.Json grain state serializer: no <c>$type</c> annotations, readable in the bucket.</summary>
public class SystemTextJsonGrainStorageSerializer: IGrainStorageSerializer
{
    private readonly JsonSerializerOptions _options;

    public SystemTextJsonGrainStorageSerializer(JsonSerializerOptions? options = null) =>
        _options = options ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public BinaryData Serialize<T>(T? input) =>
        BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(input, _options));

    public T Deserialize<T>(BinaryData input) =>
        input.ToMemory().Length == 0 ? default! : JsonSerializer.Deserialize<T>(input.ToMemory().Span, _options)!;
}
