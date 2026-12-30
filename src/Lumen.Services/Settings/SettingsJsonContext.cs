using System.Text.Json.Serialization;
using Lumen.Core;

namespace Lumen.Services.Storage;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(SettingsFile))]
[JsonSerializable(typeof(Light))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
