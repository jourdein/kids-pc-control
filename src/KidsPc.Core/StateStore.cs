using System.Text.Json;

namespace KidsPc.Core;

/// <summary>Keeps the settings and state in state.json, with the previous save in state.json.bak.</summary>
public class StateStore(string directory)
{
    private record Saved(Settings Settings, ControlState State);

    // Without these, a missing or null field would load as null or as a default that unlocks the PC.
    private static readonly JsonSerializerOptions Json = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    private readonly string _file = Path.Combine(directory, "state.json");
    private readonly string _backup = Path.Combine(directory, "state.json.bak");
    private readonly string _temporary = Path.Combine(directory, "state.json.tmp");

    /// <summary>Returns null if nothing has been saved.</summary>
    /// <exception cref="InvalidDataException">There are saved files but none can be read.</exception>
    public (Settings, ControlState)? Load()
    {
        var saved = TryRead(_file) ?? TryRead(_backup);
        if (saved is not null)
            return (saved.Settings, saved.State);
        if (File.Exists(_file) || File.Exists(_backup))
            throw new InvalidDataException($"The saved settings in {directory} cannot be read.");
        return null;
    }

    public void Save(Settings s, ControlState c)
    {
        Directory.CreateDirectory(directory);
        using (var stream = new FileStream(_temporary, FileMode.Create, FileAccess.Write))
        {
            JsonSerializer.Serialize(stream, new Saved(s, c), Json);
            stream.Flush(flushToDisk: true);
        }

        // Only a readable file may become the backup, so a damaged one is simply overwritten.
        if (TryRead(_file) is not null)
            File.Replace(_temporary, _file, _backup);
        else
            File.Move(_temporary, _file, overwrite: true);
    }

    private static Saved? TryRead(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            return JsonSerializer.Deserialize<Saved>(stream, Json);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
