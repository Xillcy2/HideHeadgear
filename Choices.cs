using Meitou.Modding;
using Meitou.Simulation;

namespace HideHeadgear;

/// <summary>
/// The hand-set choices of the player's people (the keys and the inventory boxes), by person: their name and CHARACTER record id. A save holds no id of a
/// person that stays the same from one session to the next for one made after the load, so the name stands for them (renaming someone drops their
/// choice; two of your people with the same name and record share one). Kept in the save by <see cref="ChoicesSystem"/>.
/// The window thread reads and writes them; the simulation thread copies them for a save and replaces them on a load: one immutable map, swapped.
/// </summary>
static class Choices
{
    static readonly object gate = new();
    static volatile Dictionary<string, Choice> map = new(StringComparer.Ordinal);

    /// <summary>The key a person's choice is kept under.</summary>
    internal static string KeyOf(string name, string recordId) => name + "\u001f" + recordId;

    internal static Choice Of(string key) => map.TryGetValue(key, out var c) ? c : default;

    internal static int Count => map.Count;

    /// <summary>Changes one person's choice (an empty choice removes them).</summary>
    internal static void Set(string key, Func<Choice, Choice> change)
    {
        lock (gate)
        {
            var next = new Dictionary<string, Choice>(map, StringComparer.Ordinal);
            var c = change(next.TryGetValue(key, out var old) ? old : default);
            if (c.IsEmpty) next.Remove(key);
            else next[key] = c;
            map = next;
        }
    }

    /// <summary>A copy for a save.</summary>
    internal static KeyValuePair<string, Choice>[] Snapshot() => [.. map];

    /// <summary>Replaces every choice (a load; empty for a new game).</summary>
    internal static void Replace(IEnumerable<KeyValuePair<string, Choice>> choices)
    {
        lock (gate) map = new Dictionary<string, Choice>(choices, StringComparer.Ordinal);
    }

    // ------------------------------------------------------------------ save format

    /// <summary>
    /// Version 1: count, then per person the key (UTF-8 string) and one byte per gear (0 follow the rule, 1 hidden, 2 shown), headgear then backpack.
    /// </summary>
    internal static void Write(Stream stream, IReadOnlyCollection<KeyValuePair<string, Choice>> choices)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(1);
        w.Write(choices.Count);
        foreach (var (key, c) in choices.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            w.Write(key);
            w.Write(Byte(c.Headgear));
            w.Write(Byte(c.Backpack));
        }
        static byte Byte(bool? hidden) => hidden switch { true => 1, false => 2, _ => 0 };
    }

    /// <summary>The choices in a save written by <see cref="Write"/>; null with the reason for a version this build does not know.</summary>
    internal static List<KeyValuePair<string, Choice>>? Read(Stream stream, out string? problem)
    {
        using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        int version = r.ReadInt32();
        if (version != 1)
        {
            problem = $"save data version {version} is newer than this Hide Headgear: nobody's own choice was read";
            return null;
        }
        int n = r.ReadInt32();
        var list = new List<KeyValuePair<string, Choice>>(n);
        for (int i = 0; i < n; i++)
        {
            string key = r.ReadString();
            var c = new Choice(Bool(r.ReadByte()), Bool(r.ReadByte()));
            if (!c.IsEmpty) list.Add(new(key, c));
        }
        problem = null;
        return list;
        static bool? Bool(byte b) => b switch { 1 => true, 2 => false, _ => null };
    }
}

/// <summary>
/// Keeps the people's choices in the save (the mod's sidecar, <c>IModSaveData</c>). Made again for every new game and load: a new game starts with
/// no choices, a load reads them right after the save's own data. It ticks nothing.
/// </summary>
public sealed class ChoicesSystem : ITickSystem, IModSaveData
{
    readonly ModContext? context;

    public ChoicesSystem(ModContext? context)
    {
        this.context = context;
        Choices.Replace([]);
        FightMemory.NewWorld();
    }

    public void Write(Stream stream) => Choices.Write(stream, Choices.Snapshot());

    public void Read(Stream stream)
    {
        try
        {
            if (Choices.Read(stream, out string? problem) is { } list)
            {
                Choices.Replace(list);
                context?.Log($"{list.Count} people's own choices read from the save");
            }
            else context?.LogError(problem!);
        }
        catch (EndOfStreamException)
        {
            context?.LogError("the save's Hide Headgear data is cut short: nobody's own choice was read");
        }
    }
}
