using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Meitou.Data.Characters;
using Meitou.Simulation;

namespace HideHeadgear;

/// <summary>
/// The looks drawn instead of a person's own: the same look without the hidden gear, made by the game's own builder from the look's loadout with
/// the hidden items taken out (<c>IAppearanceSource.Create</c>, the call the game makes when someone changes clothes). So whatever the game does
/// when a hat comes off happens here too: the hair and beard it hid come back, the head parts it hid are drawn, an item with an <c>overlap mesh</c>
/// goes back to its own mesh. The simulation never sees these looks: the person still wears the items, with their armour and stats.
/// Made on a worker thread, at most one per look and hidden set, kept as long as the look itself (a <see cref="ConditionalWeakTable{TKey,TValue}"/>).
/// </summary>
static class Looks
{
    /// <summary>The variants of one look, by hidden set: null = could not be made (not asked again).</summary>
    sealed class Variants
    {
        public readonly ConcurrentDictionary<int, CharacterAppearance?> Made = new();
        public readonly ConcurrentDictionary<int, byte> Asked = new();
    }

    sealed record Request(WeakReference<CharacterAppearance> Look, string RecordId, Hide Mask, Variants Into);

    static readonly ConditionalWeakTable<CharacterAppearance, Variants> table = new();
    static readonly BlockingCollection<Request> queue = new(new ConcurrentQueue<Request>());
    static Thread? worker;

    /// <summary>The world's look builder (<c>PopulationData.Appearances</c>), set by each world's system factory.</summary>
    internal static volatile IAppearanceSource? Source;
    internal static Action<string>? Log, LogError;

    static long made, failed, skipped;
    internal static long Made => Interlocked.Read(ref made);
    internal static long Failed => Interlocked.Read(ref failed);
    internal static int Waiting => queue.Count;

    // ------------------------------------------------------------------ reflection, found once

    static readonly MethodInfo? cloneMethod = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
    /// <summary>The backing field of the get-only <c>Loadout.Clothing</c> list (the copy gets a list of its own).</summary>
    internal static readonly FieldInfo? ClothingField = typeof(Loadout).GetField("<Clothing>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
    /// <summary>
    /// <c>IAppearanceSource.Create(string, Loadout, bool?)</c> with the head shaven or not (0.17.3 on, with <c>CharacterAppearance.Shaved</c>); the
    /// older games have only <c>Create(string, Loadout)</c>.
    /// </summary>
    internal static readonly MethodInfo? CreateShaved = typeof(IAppearanceSource).GetMethod("Create", [typeof(string), typeof(Loadout), typeof(bool?)]);
    internal static readonly PropertyInfo? ShavedProperty = typeof(CharacterAppearance).GetProperty("Shaved", BindingFlags.Instance | BindingFlags.Public);

    /// <summary>Why variants cannot be made in this game, or null.</summary>
    internal static string? Missing => cloneMethod is null ? "object.MemberwiseClone" : ClothingField is null ? "Loadout.Clothing's backing field" : null;

    // ------------------------------------------------------------------ the window thread's side

    /// <summary>
    /// The look to draw instead of <paramref name="look"/> with <paramref name="mask"/> hidden: the look itself when it wears nothing to hide (or is
    /// an animal's, or has no loadout); null while the variant is being made (draw the look meanwhile); else the variant.
    /// </summary>
    internal static CharacterAppearance? For(CharacterAppearance look, string recordId, Hide mask)
    {
        mask = Applicable(look, mask);
        if (mask == Hide.None) return look;
        var variants = table.GetValue(look, static _ => new Variants());
        if (variants.Made.TryGetValue((int)mask, out var made)) return made ?? look;
        if (variants.Asked.TryAdd((int)mask, 0))
        {
            EnsureWorker();
            queue.Add(new Request(new WeakReference<CharacterAppearance>(look), recordId, mask, variants));
        }
        return null;
    }

    /// <summary>
    /// The part of <paramref name="mask"/> that changes this look: the headgear only when the loadout has an item in the hat slot (eyewear when one
    /// is in the eyes slot), the backpack only when it has one. Nothing for an animal or a look without a loadout.
    /// </summary>
    internal static Hide Applicable(CharacterAppearance look, Hide mask)
    {
        if (mask == Hide.None || look.Animal is not null || look.Loadout is not { } lo) return Hide.None;
        bool hat = false, eyes = false;
        foreach (var c in lo.Clothing)
        {
            int slot = c.Record.GetInt("slot", Layout.BodySlot);
            hat |= slot == Layout.HatSlot;
            eyes |= slot == Layout.EyesSlot;
        }
        var result = Hide.None;
        if (mask.HasFlag(Hide.Headgear) && hat) result |= Hide.Headgear | (mask & Hide.KeepHairHidden);
        if (mask.HasFlag(Hide.Headgear) && mask.HasFlag(Hide.Eyewear) && eyes) result |= Hide.Eyewear | Hide.Headgear | (mask & Hide.KeepHairHidden);
        if (mask.HasFlag(Hide.Backpack) && lo.Backpack is not null) result |= Hide.Backpack;
        return result;
    }

    // ------------------------------------------------------------------ the worker

    static void EnsureWorker()
    {
        if (worker is not null) return;
        lock (queue)
        {
            if (worker is not null) return;
            worker = new Thread(Work) { IsBackground = true, Name = "Hide Headgear looks", Priority = ThreadPriority.BelowNormal };
            worker.Start();
        }
    }

    static void Work()
    {
        foreach (var r in queue.GetConsumingEnumerable())
        {
            CharacterAppearance? variant = null;
            try
            {
                if (!r.Look.TryGetTarget(out var look))
                {
                    Interlocked.Increment(ref skipped);
                    continue;
                }
                variant = Make(Source, look, r.RecordId, r.Mask, out string? why);
                if (variant is null)
                {
                    if (Interlocked.Increment(ref failed) <= 5) LogError?.Invoke($"no look without the gear for '{r.RecordId}': {why}; it is drawn as worn");
                }
                else Interlocked.Increment(ref made);
            }
            catch (Exception e)
            {
                if (Interlocked.Increment(ref failed) <= 5) LogError?.Invoke($"making a look for '{r.RecordId}' failed: {e.GetType().Name}: {e.Message}");
            }
            r.Into.Made[(int)r.Mask] = variant;
        }
    }

    /// <summary>
    /// The variant: the look's loadout copied without the hidden items, built by <paramref name="source"/>; then given the look's lights (a lantern
    /// hangs on a backpack: its light stays when the backpack is hidden) and shape, and without the hair and beard the hat had hidden when
    /// <see cref="Hide.KeepHairHidden"/> says so. Null with the reason when it cannot be made.
    /// </summary>
    internal static CharacterAppearance? Make(IAppearanceSource? source, CharacterAppearance look, string recordId, Hide mask, out string? why)
    {
        why = null;
        if (source is null) { why = "no world yet"; return null; }
        if (look.Loadout is not { } loadout) { why = "the look has no loadout"; return null; }
        if (Missing is { } missing) { why = $"this game lacks {missing}"; return null; }

        var copy = Without(loadout, mask);
        bool? shaved = ShavedProperty?.GetValue(look) as bool?;
        var variant = CreateShaved is not null
            ? CreateShaved.Invoke(source, [recordId, copy, shaved]) as CharacterAppearance
            : source.Create(recordId, copy);
        if (variant is null) { why = "the game's builder made no look"; return null; }

        variant.Lights.Clear();
        variant.Lights.AddRange(look.Lights);
        variant.Shape = look.Shape;
        if (mask.HasFlag(Hide.KeepHairHidden))
        {
            if (look.Hair is null && variant.Hair is { } hair) variant.Parts.RemoveAll(p => ReferenceEquals(p.Record, hair));
            if (look.Beard is null && variant.Beard is { } beard) variant.Parts.RemoveAll(p => ReferenceEquals(p.Record, beard));
        }
        return variant;
    }

    /// <summary>
    /// A copy of <paramref name="loadout"/> (every field, so what a later game adds comes along) with a clothing list of its own, without the items
    /// in the hat slot (with <see cref="Hide.Headgear"/>) and the eyes slot (with <see cref="Hide.Eyewear"/>), and without the backpack (with
    /// <see cref="Hide.Backpack"/>). The look's own loadout is not touched.
    /// </summary>
    internal static Loadout Without(Loadout loadout, Hide mask)
    {
        var copy = (Loadout)cloneMethod!.Invoke(loadout, null)!;
        var clothing = new List<LoadoutItem>(loadout.Clothing.Count);
        foreach (var c in loadout.Clothing)
        {
            int slot = c.Record.GetInt("slot", Layout.BodySlot);
            if (mask.HasFlag(Hide.Headgear) && slot == Layout.HatSlot) continue;
            if (mask.HasFlag(Hide.Eyewear) && slot == Layout.EyesSlot) continue;
            clothing.Add(c);
        }
        ClothingField!.SetValue(copy, clothing);
        if (mask.HasFlag(Hide.Backpack)) copy.Backpack = null;
        return copy;
    }
}
