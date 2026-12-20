using System.Text;
using System.Text.Json;

namespace DSU;

public sealed class JournalEntry
{
    public DateTime Time { get; set; }
    public string Name { get; set; } = "";
    public string PackageId { get; set; } = "";
    public string Source { get; set; } = "";
    public string Method { get; set; } = "";
    public string What { get; set; } = "";   // Loc key
    public string Arg { get; set; } = "";
    public bool Ok { get; set; }
    /// <summary>Failed updates: winget command and its last output lines.</summary>
    public string Detail { get; set; } = "";
    /// <summary>Version before and after the update (for the program card's history).</summary>
    public string From { get; set; } = "";
    public string To { get; set; } = "";
}

/// <summary>Update log: one JSON line per finished update, newest shown first.</summary>
public static class Journal
{
    static string FilePath => Path.Combine(Settings.DataDir, "journal.jsonl");
    const long MaxBytes = 1_000_000;

    public static void Add(JournalEntry e)
    {
        try
        {
            var fi = new FileInfo(FilePath);
            if (fi.Exists && fi.Length > MaxBytes)
            {
                // keep the newest half
                var lines = File.ReadAllLines(FilePath);
                File.WriteAllLines(FilePath, lines.Skip(lines.Length / 2));
            }
            File.AppendAllText(FilePath, JsonSerializer.Serialize(e) + "\n", Encoding.UTF8);
        }
        catch { }
    }

    public static List<JournalEntry> Load(int max = 500)
    {
        var res = new List<JournalEntry>();
        try
        {
            if (!File.Exists(FilePath)) return res;
            foreach (var l in File.ReadLines(FilePath).Reverse().Take(max))
            {
                try { if (JsonSerializer.Deserialize<JournalEntry>(l) is { } e) res.Add(e); } catch { }
            }
        }
        catch { }
        return res;
    }
}
