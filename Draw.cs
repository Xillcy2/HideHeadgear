using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Simulation;

namespace HideHeadgear;

/// <summary>
/// The drawing side, on the window thread. Every frame the game turns each person in the snapshot into a draw instance through one method, the
/// operator's held-tool look (<c>HeldToolLooks.HeldLook</c> from 0.17.3, <c>GameHost.HeldLook</c> before), which already does what this mod needs:
/// it draws the plain look until the renderer has prepared the other one, and lists the other one hidden so it gets prepared. A prefix swaps in
/// this mod's variant once it is prepared; until then the person is drawn as worn and the variant goes out as that "pending" look. Portraits, the
/// squad bar and the dialogue faces are drawn from the same instances, so they follow.
/// </summary>
static class Draw
{
    internal static MethodBase? Target;
    [ThreadStatic] static CharacterAppearance? pendingVariant;
    static int errors;
    static long swapped;
    internal static long Swapped => Interlocked.Read(ref swapped);

    /// <summary>The held-tool look method of this game: HeldToolLooks.HeldLook (0.17.3 on), else GameHost.HeldLook; null when there is neither.</summary>
    internal static MethodBase? Find()
    {
        var client = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "MeitouClient");
        if (client is null) return null;
        Type[] types;
        try { types = client.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types.OfType<Type>().ToArray(); }
        foreach (var name in new[] { "HeldToolLooks", "GameHost" })
            foreach (var t in types.Where(t => t.Name == name))
                if (AccessTools.Method(t, "HeldLook", [typeof(CharacterAppearance), typeof(string), typeof(CharacterAppearance).MakeByRefType()]) is { } m)
                    return m;
        return null;
    }

    public static void Prefix(object __instance, ref CharacterAppearance look)
    {
        pendingVariant = null;
        try
        {
            var o = Options.Current;
            if (!o.Enabled || look is null) return;
            var host = Host.Of(__instance);
            if (host?.Index() is not { } index || !index.TryGet(look, out var person)) return;
            var mask = Rules.MaskFor(o, person.Facts, person.Own, Kinds.Of(Worn.Of(look), o));
            if (mask == Hide.None) return;
            var variant = Looks.For(look, person.RecordId, mask);
            if (variant is null || ReferenceEquals(variant, look)) return;
            if (host.IsPrepared(variant))
            {
                look = variant;
                if (Interlocked.Increment(ref swapped) == 1) HideHeadgearMod.Context?.Log($"first look drawn without its {Hidden(mask)} ({person.Name})");
            }
            else pendingVariant = variant;
        }
        catch (Exception e)
        {
            if (Interlocked.Increment(ref errors) <= 3) HideHeadgearMod.Context?.LogError($"drawing: {e.GetType().Name}: {e.Message}");
        }
    }

    static string Hidden(Hide mask) => string.Join(" and ", new[]
    {
        mask.HasFlag(Hide.Headgear) ? "headgear" : null,
        mask.HasFlag(Hide.Backpack) ? "backpack" : null,
    }.OfType<string>());

    /// <summary>The variant still being prepared goes out as the pending look, unless the operator's tool look already took that place.</summary>
    public static void Postfix(ref CharacterAppearance? pending)
    {
        if (pendingVariant is { } v && pending is null) pending = v;
        pendingVariant = null;
    }
}

/// <summary>One drawn person as the rules see them.</summary>
/// <param name="Id">The person.</param>
/// <param name="Name">Their name.</param>
/// <param name="RecordId">Their CHARACTER record (the look builder's first argument).</param>
/// <param name="Facts">What the rules read.</param>
/// <param name="ChoiceKey">The key of their own choice: only the player's people have one.</param>
/// <param name="Selected">One of the player's, selected.</param>
/// <param name="Look">Their look as the snapshot gives it (what they wear).</param>
sealed record Person(CharacterId Id, string Name, string RecordId, Facts Facts, string? ChoiceKey, bool Selected, CharacterAppearance? Look = null)
{
    /// <summary>Their own choice (none for someone who is not the player's).</summary>
    public Choice Own => ChoiceKey is { } key ? Choices.Of(key) : default;

    /// <summary>What they wear in the slots this mod switches.</summary>
    public Worn Worn => Worn.Of(Look);
}

/// <summary>The people of one snapshot, by look (each person's look is their own; animals share one per species and are left out).</summary>
sealed class SnapshotIndex
{
    readonly Dictionary<CharacterAppearance, Person> byLook = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<CharacterId, Person> byId = [];
    public readonly WorldSnapshot Snapshot;
    public readonly List<Person> Selected = [];

    public SnapshotIndex(WorldSnapshot snapshot)
    {
        Snapshot = snapshot;
        int shown = snapshot.ActiveSquad;
        foreach (var c in snapshot.Characters)
        {
            if (c.Appearance is not { Animal: null } look) continue;
            bool inFight = FightMemory.Step(c.Id, Fights.Fighting(c.InCombat, c.CombatMode), c.Body is { Unconscious: true, Dead: false }, snapshot.Tick);
            var facts = new Facts(c.IsPlayer, c.IsPlayer && c.SquadId >= 0 && c.SquadId == shown, inFight);
            var person = new Person(c.Id, c.Name, c.RecordId, facts, c.IsPlayer ? Choices.KeyOf(c.Name, c.RecordId) : null, c.IsPlayer && c.Selected,
                look);
            byLook.TryAdd(look, person);
            byId.TryAdd(c.Id, person);
            if (person.Selected) Selected.Add(person);
        }
        FightMemory.Prune(snapshot.Tick);
    }

    public bool TryGet(CharacterAppearance look, out Person person) => byLook.TryGetValue(look, out person!);

    public Person? ById(CharacterId id) => byId.GetValueOrDefault(id);
}

/// <summary>
/// The tick each person was last held in a fight (<see cref="Fights"/>), on the window thread, read as each new snapshot is indexed. Forgotten when a
/// world starts or loads (<see cref="NewWorld"/>, from the simulation thread), and pruned once a fight is long over.
/// </summary>
static class FightMemory
{
    static readonly object gate = new();
    static readonly Dictionary<CharacterId, long> last = [];
    static int world, seen;
    static long prunedAt = -1;

    /// <summary>A new game or a load: nobody is remembered in a fight.</summary>
    internal static void NewWorld() => Interlocked.Increment(ref world);

    internal static int Count { get { lock (gate) return last.Count; } }

    /// <summary>Whether the look counts the person in a fight at <paramref name="tick"/> (<see cref="Fights.Step"/>), remembering it.</summary>
    internal static bool Step(CharacterId id, bool fighting, bool knockedOut, long tick)
    {
        lock (gate)
        {
            if (Volatile.Read(ref world) != seen)
            {
                seen = Volatile.Read(ref world);
                last.Clear();
                prunedAt = -1;
            }
            if (!fighting && last.Count == 0) return false;
            var (inFight, keep) = Fights.Step(fighting, knockedOut, tick, last.TryGetValue(id, out long l) ? l : null);
            if (keep is { } k) last[id] = k;
            else last.Remove(id);
            return inFight;
        }
    }

    /// <summary>Drops the people whose fight is over (also those no longer drawn), every hold or so.</summary>
    internal static void Prune(long tick)
    {
        lock (gate)
        {
            if (last.Count == 0 || prunedAt >= 0 && tick >= prunedAt && tick - prunedAt < Fights.HoldTicks) return;
            prunedAt = tick;
            foreach (var (id, l) in last.ToArray())
                if (tick < l || tick - l > Fights.HoldTicks) last.Remove(id);
        }
    }
}

/// <summary>
/// How to reach, from the patched method's instance, what this mod reads: the GameHost (the instance itself to 0.17.2, the GameHost field of
/// HeldToolLooks from 0.17.3), its world session (<c>Session</c>, classic <c>session</c>) and that session's <c>CurrentSnapshot</c>, its GPU frame
/// (<c>Gpu</c>, classic <c>gpu</c>) and that frame's character renderer (<c>Characters</c>) with its public <c>IsPrepared(CharacterAppearance)</c>.
/// Found once per owner type, by type alone, so the offline check walks the very same chain (<see cref="For"/>).
/// </summary>
sealed class HostChain
{
    public required Func<object, object?>? ToGame { get; init; }
    public required Func<object, object?> Session { get; init; }
    public required Func<object, object?> Snapshot { get; init; }
    public required Func<object, object?> Gpu { get; init; }
    public required Func<object, object?> Characters { get; init; }
    public required MethodInfo IsPrepared { get; init; }

    static readonly Dictionary<Type, (HostChain? Chain, string Problem)> known = [];

    /// <summary>The chain for the patched method's owner type; null with the missing member named.</summary>
    internal static HostChain? For(Type owner, out string problem)
    {
        lock (known)
        {
            if (!known.TryGetValue(owner, out var found)) known[owner] = found = Make(owner);
            problem = found.Problem;
            return found.Chain;
        }
    }

    static (HostChain?, string) Make(Type owner)
    {
        Func<object, object?>? toGame = null;
        Type game = owner;
        if (owner.Name != "GameHost")
        {
            var field = owner.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault(f => f.FieldType.Name == "GameHost");
            if (field is null) return (null, $"{owner.Name} holds no GameHost");
            toGame = field.GetValue;
            game = field.FieldType;
        }
        if (Host.Getter(game, out var sessionType, "Session", "session") is not { } session) return (null, "GameHost has no Session");
        if (Host.Getter(sessionType!, out _, "CurrentSnapshot") is not { } snapshot) return (null, $"{sessionType!.Name} has no CurrentSnapshot");
        if (Host.Getter(game, out var gpuType, "Gpu", "gpu") is not { } gpu) return (null, "GameHost has no Gpu");
        if (Host.Getter(gpuType!, out var rendererType, "Characters") is not { } characters) return (null, $"{gpuType!.Name} has no Characters");
        if (rendererType!.GetMethod("IsPrepared", BindingFlags.Instance | BindingFlags.Public, [typeof(CharacterAppearance)]) is not { } isPrepared)
            return (null, $"{rendererType.Name} has no IsPrepared(CharacterAppearance)");
        return (new HostChain { ToGame = toGame, Session = session, Snapshot = snapshot, Gpu = gpu, Characters = characters, IsPrepared = isPrepared },
            $"{owner.Name} -> {game.Name}.Session.CurrentSnapshot, Gpu.Characters.IsPrepared");
    }
}

/// <summary>The game host being drawn, as this mod reads it (<see cref="HostChain"/>).</summary>
sealed class Host
{
    static readonly object gate = new();
    static object? lastOwner;
    static Host? lastHost;
    /// <summary>The host last drawn: the keys act on its selection.</summary>
    internal static volatile Host? Current;
    internal static string Status = "not drawn yet";

    readonly object game;
    readonly HostChain chain;
    object? renderer;
    Func<CharacterAppearance, bool>? prepared;
    SnapshotIndex? index;

    Host(object game, HostChain chain) => (this.game, this.chain) = (game, chain);

    /// <summary>The host behind the patched method's instance (cached: the same instance is drawn every frame).</summary>
    internal static Host? Of(object owner)
    {
        if (ReferenceEquals(owner, lastOwner)) return lastHost;
        lock (gate)
        {
            Host? host = null;
            if (HostChain.For(owner.GetType(), out string problem) is not { } chain) Status = problem;
            else if ((chain.ToGame is null ? owner : chain.ToGame(owner)) is not { } game) Status = "no game host yet";
            else
            {
                host = new Host(game, chain);
                Status = "drawing";
            }
            (lastOwner, lastHost) = (owner, host);
            if (host is not null) Current = host;
            return host;
        }
    }

    /// <summary>The people of the snapshot being drawn, made again when the snapshot changes (a tick, or a paused publish).</summary>
    internal SnapshotIndex? Index()
    {
        if (chain.Session(game) is not { } s || chain.Snapshot(s) is not WorldSnapshot snapshot) return null;
        if (index is { } known && ReferenceEquals(known.Snapshot, snapshot)) return known;
        index = new SnapshotIndex(snapshot);
        RefreshRenderer();
        return index;
    }

    /// <summary>The last snapshot's people (for the keys: the window thread, between frames).</summary>
    internal SnapshotIndex? LastIndex => index;

    /// <summary>Whether the character renderer has prepared the look (so drawing it shows no gap); true when there is no renderer to ask.</summary>
    internal bool IsPrepared(CharacterAppearance look) => prepared?.Invoke(look) ?? true;

    void RefreshRenderer()
    {
        var r = chain.Gpu(game) is { } frame ? chain.Characters(frame) : null;
        if (ReferenceEquals(r, renderer)) return;
        renderer = r;
        prepared = r is null ? null : (Func<CharacterAppearance, bool>)Delegate.CreateDelegate(typeof(Func<CharacterAppearance, bool>), r, chain.IsPrepared);
    }

    /// <summary>
    /// A getter of the first property or field of <paramref name="t"/> with one of the names (any visibility), and the member's type; null if none.
    /// Compiled when it can be, else reflection.
    /// </summary>
    internal static Func<object, object?>? Getter(Type t, out Type? memberType, params string[] names)
    {
        foreach (var n in names)
        {
            MemberInfo? m = AccessTools.Property(t, n) is { GetMethod: not null } p ? p : AccessTools.Field(t, n);
            if (m is null) continue;
            memberType = m is PropertyInfo pi ? pi.PropertyType : ((FieldInfo)m).FieldType;
            try
            {
                var o = Expression.Parameter(typeof(object), "o");
                var access = Expression.MakeMemberAccess(m is PropertyInfo { GetMethod.IsStatic: true } or FieldInfo { IsStatic: true } ? null : Expression.Convert(o, t), m);
                return Expression.Lambda<Func<object, object?>>(Expression.Convert(access, typeof(object)), o).Compile();
            }
            catch (Exception)
            {
                return m is PropertyInfo prop ? prop.GetValue : ((FieldInfo)m).GetValue;
            }
        }
        memberType = null;
        return null;
    }
}
