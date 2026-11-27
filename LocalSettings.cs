using System.Text.Json;

namespace LapTab;

internal sealed class LocalSettings
{
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LapTab");

    public bool GlobalWheel { get; set; } = true;
    public int DragModifier { get; set; } = 17;
    public bool ExcludePrompter { get; set; } = true;
    public string? OutputFolder { get; set; }

    public string ModifierLabel => DragModifier switch { 16 => "Shift", 18 => "Alt", _ => "Ctrl" };

    public static LocalSettings Load() => Read<LocalSettings>("settings.json") ?? new();
    public void Save() => Write("settings.json", this);

    public static T? Read<T>(string filename) where T : class
    {
        try
        {
            var file = Path.Combine(Root, filename);
            return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file)) : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (JsonException) { return null; }
    }

    public static void Write<T>(string filename, T data)
    {
        Directory.CreateDirectory(Root);
        var file = Path.Combine(Root, filename);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(data));
        File.Move(temp, file, true);
    }
}
