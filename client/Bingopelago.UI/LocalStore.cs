using System.Text.Json;

namespace Bingopelago.UI;

/// <summary>Last known look of one slot's board. Marks in Unsent never reached the server.</summary>
public sealed record SavedBoard(string Slot, int Marked, int MaxNumber, int[] Unsent, DateTime SavedAt);

public sealed class LocalData
{
    public string Host { get; set; } = "archipelago.gg:38281";
    public string Slot { get; set; } = "";
    public bool AutoCall { get; set; }
    public bool ShowRewards { get; set; }
    /// <summary>Visual cache, by seed, team and slot.</summary>
    public Dictionary<string, SavedBoard> Boards { get; set; } = [];
}

/// <summary>
/// The only file the app writes: Bingopelago.json next to the executable, or in the user's data folder when that
/// place is read-only. The room password is never saved.
/// </summary>
public sealed class LocalStore
{
    private const string FileName = "Bingopelago.json";
    private const int MaxBoards = 20;
    private readonly string? _path;

    private LocalStore(string? path, LocalData data) => (_path, Data) = (path, data);

    public LocalData Data { get; }

    public static LocalStore Open()
    {
        var portable = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, FileName);
        var user = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Bingopelago", FileName);
        return Open(IsWritable(portable) ? portable : user);
    }

    public static LocalStore Open(string path)
    {
        try
        {
            if (File.Exists(path)) return new LocalStore(path, JsonSerializer.Deserialize<LocalData>(File.ReadAllText(path)) ?? new LocalData());
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // A damaged preferences file must not stop the app from opening.
        }
        return new LocalStore(path, new LocalData());
    }

    /// <summary>Preferences that live only in memory.</summary>
    public static LocalStore InMemory() => new(null, new LocalData());

    public void Save()
    {
        if (_path is null) return;
        foreach (var old in Data.Boards.OrderByDescending(b => b.Value.SavedAt).Skip(MaxBoards).Select(b => b.Key).ToArray())
            Data.Boards.Remove(old);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(Data));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Preferences are a convenience: the game itself lives on the server.
        }
    }

    private static bool IsWritable(string path)
    {
        try
        {
            using var file = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
