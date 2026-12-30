using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lumen.Services.Updates;

/// <summary>What has been tried with the newest version. Kept on disk, because installing restarts Lumen.</summary>
internal sealed class UpdateState
{
    public string? Commit { get; set; }
    public int Tries { get; set; }

    public static UpdateState Load(string path)
    {
        try { return JsonSerializer.Deserialize(File.ReadAllBytes(path), UpdateJsonContext.Default.UpdateState) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(this, UpdateJsonContext.Default.UpdateState));
    }
}

[JsonSerializable(typeof(UpdateState))]
internal sealed partial class UpdateJsonContext : JsonSerializerContext;
