using System.Reflection;
using HarmonyLib;

namespace HideHeadgear;

/// <summary>
/// The switches: a key (Ctrl + a letter), an inventory box and the F10 rows end here, on the window thread. They act on the selected people of the
/// snapshot last drawn (a box on the one person of its window): on those people's own choice, or, with "The boxes and keys switch: This kind of
/// gear", on the kind of item they wear (<see cref="Kinds"/>).
/// </summary>
static class Switch
{
    /// <summary>The last line said, for the note at the top of the screen, and when.</summary>
    internal static volatile string? Note;
    internal static long NoteAt;

    internal enum Gear { Headgear, Backpack }

    /// <summary>The selected people (the player's), or none.</summary>
    internal static IReadOnlyList<Person> Selected() => Host.Current?.LastIndex?.Selected ?? [];

    /// <summary>Whether the person's gear is hidden now (their own choice, its kind's or the rule; before the fight rule).</summary>
    internal static bool Hidden(Options o, Gear gear, Person p)
    {
        var kind = Kinds.Of(p.Worn, o);
        return gear == Gear.Headgear ? Rules.HeadgearHidden(o, p.Facts, p.Own, kind) : Rules.BackpackHidden(o, p.Facts, p.Own, kind);
    }

    /// <summary>
    /// Shows or hides the gear on <paramref name="people"/> (any shows it: all hide it, else all show it), or the kinds of it they wear;
    /// <paramref name="backToRule"/> drops their own choice (or their kinds' choice) instead. Returns the line to show.
    /// </summary>
    internal static string Apply(Gear gear, IReadOnlyList<Person> people, bool backToRule)
    {
        var mine = people.Where(p => p.ChoiceKey is not null).ToList();
        if (mine.Count == 0) return "Hide Headgear: select some of your people first";
        var o = Options.Current;
        if (!o.Enabled) return "Hide Headgear is switched off on the Mod settings page";
        return o.SwitchBy == SwitchBy.Kind ? ApplyKinds(o, gear, mine, backToRule) : ApplyPeople(o, gear, mine, backToRule);
    }

    static string ApplyPeople(Options o, Gear gear, List<Person> mine, bool backToRule)
    {
        string what = gear == Gear.Headgear ? "Headgear" : "Backpack";
        string names = Names(mine.Select(p => p.Name).ToList());
        if (backToRule)
        {
            foreach (var p in mine) Choices.Set(p.ChoiceKey!, c => Without(c, gear));
            return Say($"{what}: {names} follow{(mine.Count == 1 ? "s" : "")} the rule again");
        }
        bool hide = Rules.SwitchTo(mine.Select(p => Hidden(o, gear, p)));
        foreach (var p in mine)
        {
            var kind = Kinds.Of(p.Worn, o);
            bool byRule = gear == Gear.Headgear ? Rules.HeadgearByRule(o, p.Facts, kind) : Rules.BackpackByRule(o, p.Facts, kind);
            bool? keep = Rules.Keep(hide, byRule);
            Choices.Set(p.ChoiceKey!, c => gear == Gear.Headgear ? c with { Headgear = keep } : c with { Backpack = keep });
        }
        return Say($"{what} {(hide ? "hidden" : "shown")}: {names}");
    }

    /// <summary>
    /// The kinds the people wear, shown or hidden on everyone (or back on the rule). The people switched through drop their own choice for that gear,
    /// so what they wear follows its kind at once.
    /// </summary>
    static string ApplyKinds(Options o, Gear gear, List<Person> mine, bool backToRule)
    {
        var wearing = mine.Select(p => (Person: p, Kind: p.Worn.Kind(gear, o))).Where(x => x.Kind is not null).ToList();
        if (wearing.Count == 0)
            return Say($"Hide Headgear: {Names(mine.Select(p => p.Name).ToList())} {(mine.Count == 1 ? "wears" : "wear")} " +
                (gear == Gear.Headgear ? "no headgear" : "no backpack"));
        var kinds = wearing.Select(x => x.Kind!).DistinctBy(r => r.StringId).ToList();
        string names = Names(kinds.Select(k => k.Name).ToList());
        if (backToRule)
        {
            Kinds.Set(gear, kinds, null);
            return Say($"{names}: back to the rule");
        }
        bool hide = Rules.SwitchTo(wearing.Select(x => Hidden(o, gear, x.Person)));
        Kinds.Set(gear, kinds, hide);
        foreach (var (p, _) in wearing) Choices.Set(p.ChoiceKey!, c => Without(c, gear));
        return Say($"{names} {(hide ? "hidden" : "shown")} on everyone");
    }

    static Choice Without(Choice c, Gear gear) => gear == Gear.Headgear ? c with { Headgear = null } : c with { Backpack = null };

    static string Say(string line)
    {
        Note = line;
        Interlocked.Exchange(ref NoteAt, Environment.TickCount64);
        return line;
    }

    static string Names(List<string> names) =>
        names.Count <= 3 ? string.Join(", ", names) : $"{string.Join(", ", names.Take(2))} and {names.Count - 2} more";
}

/// <summary>
/// The keys: a postfix on <c>PlayerInterface.UiKey(key, ctrl, shift)</c>, taking the combination only when the interface did not (an edit box, a
/// window's own key and Esc come first), and before the game's own bindings (H is the medic order, B build mode) see it.
/// </summary>
static class Keys
{
    static PropertyInfo? uiVisible;

    internal static MethodBase? Target()
    {
        var ui = AccessTools.TypeByName("Meitou.Game.PlayerInterface");
        uiVisible = ui is null ? null : AccessTools.Property(ui, "UiVisible");
        return ui is null ? null : AccessTools.Method(ui, "UiKey", [typeof(GameKey), typeof(bool), typeof(bool)]);
    }

    public static void Postfix(object __instance, GameKey key, bool ctrl, bool shift, ref bool __result)
    {
        try
        {
            if (__result || !ctrl) return;
            var o = Options.Current;
            Switch.Gear gear;
            if (o.HeadgearKey.Key == key) gear = Switch.Gear.Headgear;
            else if (o.BackpackKey.Key == key) gear = Switch.Gear.Backpack;
            else return;
            if (uiVisible?.GetValue(__instance) is false) return;
            Switch.Apply(gear, Switch.Selected(), backToRule: shift);
            __result = true;
        }
        catch (Exception e)
        {
            HideHeadgearMod.Context?.LogError($"key: {e.GetType().Name}: {e.Message}");
        }
    }
}
