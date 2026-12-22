using System.IO;
using System.Text.Json;

namespace CoinTrace.WPF.Modules;

/// <summary>One finished calculation: what was typed and its answer.</summary>
public sealed record CalcEntry(string Expression, string Answer);

/// <summary>
/// The calculations of the Standard calculator, newest first, in calchistory.json. It is only a convenience: a file that cannot be read or written
/// is ignored (the history then lasts until the app closes), and it is not part of the backup.
/// </summary>
public sealed class CalcHistory
{
    public const int Max = 100;

    // made on first use only (see SafetyTests)
    private static readonly Lazy<CalcHistory> _instance = new(() => new CalcHistory(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace")));

    public static CalcHistory Instance => _instance.Value;

    private readonly string _path;
    private readonly List<CalcEntry> _items = [];

    public CalcHistory(string dataFolder)
    {
        _path = Path.Combine(dataFolder, "calchistory.json");
        try
        {
            if (File.Exists(_path))
                _items.AddRange((JsonSerializer.Deserialize<List<CalcEntry>>(File.ReadAllText(_path)) ?? [])
                    .Where(e => e?.Expression != null && e.Answer != null).Take(Max));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
    }

    public IReadOnlyList<CalcEntry> All => _items;

    public void Add(string expression, string answer)
    {
        _items.Insert(0, new(expression, answer));
        if (_items.Count > Max) _items.RemoveRange(Max, _items.Count - Max);
        Save();
    }

    public void Clear()
    {
        _items.Clear();
        Save();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(_items));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
