using System.Text.Json.Serialization;

namespace HunterSlice;

// source generated serializers, NativeAOT has no reflection based JSON
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, IncludeFields = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(HuntRecord))]
[JsonSerializable(typeof(HuntDetailFile))]
partial class HistoryJson : JsonSerializerContext;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, WriteIndented = true)]
[JsonSerializable(typeof(ConfigFile))]
partial class ConfigJson : JsonSerializerContext;
