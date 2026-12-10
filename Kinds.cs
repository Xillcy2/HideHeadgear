using System.Runtime.CompilerServices;
using System.Text.Json;
using Meitou.Data;
using Meitou.Data.Characters;

namespace HideHeadgear;

/// <summary>
/// The kinds of gear switched by hand ("The boxes and keys switch: This kind of gear"): an item record (an Iron Hat, a Large Backpack) shown or
/// hidden on everyone who wears it. A matter of taste, not of one game: kept for all games in <c>%LOCALAPPDATA%\Meitou\HideHeadgear\kinds.json</c>
/// (by record id, with the item's name for whoever reads the file). The window thread reads and writes them: one immutable map per gear, swapped.
/// </summary>
static class Kinds
{
    sealed record Entry(bool Hidden, string Name);

    sealed record Map(Dictionary<string, Entry> Headgear, Dictionary<string, Entry> Backpacks)
    {
        public static readonly Map Empty = new(new(StringComparer.Ordinal), new(StringComparer.Ordinal));
        public Dictionary<string, Entry> Of(Switch.Gear gear) => gear == Switch.Gear.Headgear ? Headgear : Backpacks;
    }

    static readonly object gate = new();
    static volatile Map map = Map.Empty;

    /// <summary>The file the kinds are kept in; null keeps them in memory only (the offline check).</summary>
    internal static string? File = DefaultFile();
    internal static Action<string>? LogError;

    static string? DefaultFile()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return root.Length == 0 ? null : Path.Combine(root, "Meitou", "HideHeadgear", "kinds.json");
    }

    internal static int Count => map.Headgear.Count + map.Backpacks.Count;

    /// <summary>The choice for a person wearing these items: shown or hidden by their kind, null when neither kind was switched.</summary>
    internal static Choice Of(Worn worn, Options o)
    {
        var m = map;
        if (m.Headgear.Count == 0 && m.Backpacks.Count == 0) return default;
        bool? hat = worn.Headgear(o) is { } h && m.Headgear.TryGetValue(h.StringId, out var he) ? he.Hidden : null;
        bool? bag = worn.Backpack is { } b && m.Backpacks.TryGetValue(b.StringId, out var be) ? be.Hidden : null;
        return new Choice(hat, bag);
    }

    /// <summary>Sets these kinds shown (false), hidden (true) or back on the rule (null), then saves.</summary>
    internal static void Set(Switch.Gear gear, IEnumerable<GameRecord> kinds, bool? hidden)
    {
        lock (gate)
        {
            var next = new Map(new(map.Headgear, StringComparer.Ordinal), new(map.Backpacks, StringComparer.Ordinal));
            var of = next.Of(gear);
            foreach (var r in kinds)
            {
                if (hidden is { } h) of[r.StringId] = new Entry(h, r.Name);
                else of.Remove(r.StringId);
            }
            map = next;
            Save(next);
        }
    }

    /// <summary>Forgets every kind (the offline check).</summary>
    internal static void Clear()
    {
        lock (gate) map = Map.Empty;
    }

    // ------------------------------------------------------------------ the file

    sealed class FileEntry
    {
        public bool Hidden { get; set; }
        public string Name { get; set; } = "";
    }

    sealed class FileShape
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, FileEntry> Headgear { get; set; } = [];
        public Dictionary<string, FileEntry> Backpacks { get; set; } = [];
    }

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Reads the kinds file (none yet: no kinds). An unreadable file gives no kinds and an error line, and is left as it is.</summary>
    internal static int Load()
    {
        if (File is not { } path) return 0;
        try
        {
            if (!System.IO.File.Exists(path)) return 0;
            var f = JsonSerializer.Deserialize<FileShape>(System.IO.File.ReadAllText(path), Json) ?? new();
            if (f.Version > 1)
            {
                LogError?.Invoke($"{path} is from a newer Hide Headgear (version {f.Version}): no kinds of gear read");
                return 0;
            }
            static Dictionary<string, Entry> Read(Dictionary<string, FileEntry>? d) =>
                (d ?? []).Where(p => p.Key.Length > 0 && p.Value is not null)
                    .ToDictionary(p => p.Key, p => new Entry(p.Value.Hidden, p.Value.Name ?? ""), StringComparer.Ordinal);
            lock (gate) map = new Map(Read(f.Headgear), Read(f.Backpacks));
            return Count;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            LogError?.Invoke($"{path} unreadable, no kinds of gear read: {e.Message}");
            return 0;
        }
    }

    static void Save(Map m)
    {
        if (File is not { } path) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            static Dictionary<string, FileEntry> Write(Dictionary<string, Entry> d) =>
                d.OrderBy(p => p.Value.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Key, StringComparer.Ordinal)
                    .ToDictionary(p => p.Key, p => new FileEntry { Hidden = p.Value.Hidden, Name = p.Value.Name });
            string text = JsonSerializer.Serialize(new FileShape { Headgear = Write(m.Headgear), Backpacks = Write(m.Backpacks) }, Json);
            string temp = path + ".tmp";
            System.IO.File.WriteAllText(temp, text);
            System.IO.File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogError?.Invoke($"kinds of gear not saved to {path}: {e.Message}");
        }
    }
}

/// <summary>
/// What a look wears where this mod looks: the item in the hat slot, in the eyes slot, and the backpack (null for none). Read once per look from its
/// loadout (a look is made again when its clothes change) and kept as long as the look.
/// </summary>
sealed record Worn(GameRecord? Hat, GameRecord? Eyes, GameRecord? Backpack)
{
    static readonly ConditionalWeakTable<CharacterAppearance, Worn> table = new();
    static readonly Worn Nothing = new(null, null, null);

    /// <summary>The headgear kind: the hat, else the eyewear when eyewear goes with the headgear.</summary>
    public GameRecord? Headgear(Options o) => Hat ?? (o.Eyewear ? Eyes : null);

    /// <summary>The kind of <paramref name="gear"/> worn, or null.</summary>
    public GameRecord? Kind(Switch.Gear gear, Options o) => gear == Switch.Gear.Headgear ? Headgear(o) : Backpack;

    internal static Worn Of(CharacterAppearance? look)
    {
        if (look is not { Animal: null, Loadout: not null }) return Nothing;
        return table.GetValue(look, static l =>
        {
            GameRecord? hat = null, eyes = null;
            foreach (var c in l.Loadout!.Clothing)
            {
                int slot = c.Record.GetInt("slot", Layout.BodySlot);
                if (slot == Layout.HatSlot) hat ??= c.Record;
                else if (slot == Layout.EyesSlot) eyes ??= c.Record;
            }
            return new Worn(hat, eyes, l.Loadout.Backpack?.Record);
        });
    }
}
