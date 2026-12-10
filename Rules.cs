namespace HideHeadgear;

/// <summary>What a drawn look leaves out. The numbers are part of the variant cache key.</summary>
[Flags]
public enum Hide
{
    None = 0,
    /// <summary>The ARMOUR worn in the hat slot.</summary>
    Headgear = 1,
    /// <summary>The worn backpack (its lantern's light stays).</summary>
    Backpack = 2,
    /// <summary>The ARMOUR worn in the eyes slot (with <see cref="Headgear"/> only).</summary>
    Eyewear = 4,
    /// <summary>The hair and beard the hidden hat covered stay off (with <see cref="Headgear"/> only).</summary>
    KeepHairHidden = 8,
}

/// <summary>What the rules need to know about one drawn person, read from the snapshot the frame draws.</summary>
/// <param name="IsPlayer">One of the player's people.</param>
/// <param name="InShownSquad">In the squad shown on the squad bar (the player's active squad).</param>
/// <param name="InFight">In a fight for the look: fighting now, or a short while after (<see cref="Fights"/>).</param>
public readonly record struct Facts(bool IsPlayer, bool InShownSquad, bool InFight);

/// <summary>
/// A hand-set choice, overriding the rule: null follows the rule, true hides, false shows. A person's own (only the player's people have one,
/// <see cref="Choices"/>), or the kind of item they wear (<see cref="Kinds"/>, on everyone); a person's own comes first.
/// </summary>
public readonly record struct Choice(bool? Headgear, bool? Backpack)
{
    public bool IsEmpty => Headgear is null && Backpack is null;
}

/// <summary>The pure decision: what a person's drawn look leaves out under the settings.</summary>
public static class Rules
{
    /// <summary>Whether <paramref name="who"/> covers a person with these facts.</summary>
    public static bool Covers(Who who, in Facts f) => who switch
    {
        Who.Squad => f.IsPlayer && f.InShownSquad,
        Who.Yours => f.IsPlayer,
        Who.Others => !f.IsPlayer,
        Who.Everyone => true,
        _ => false,
    };

    /// <summary>Whether the headgear is hidden without the person's own choice: the kind's choice, else the rule.</summary>
    public static bool HeadgearByRule(Options o, in Facts f, Choice kind) => kind.Headgear ?? Covers(o.HeadgearOn, f);

    /// <summary>Whether the backpack is hidden without the person's own choice: the kind's choice, else the rule.</summary>
    public static bool BackpackByRule(Options o, in Facts f, Choice kind) => kind.Backpack ?? Covers(o.BackpacksOn, f);

    /// <summary>Whether the person's headgear is hidden: their own choice, else its kind's, else the rule; before the fight rule.</summary>
    public static bool HeadgearHidden(Options o, in Facts f, Choice person, Choice kind = default) => person.Headgear ?? HeadgearByRule(o, f, kind);

    /// <summary>Whether the person's backpack is hidden: their own choice, else its kind's, else the rule.</summary>
    public static bool BackpackHidden(Options o, in Facts f, Choice person, Choice kind = default) => person.Backpack ?? BackpackByRule(o, f, kind);

    /// <summary>
    /// What to leave out of the person's drawn look: nothing when the mod is off; the headgear (and eyewear, and the covered hair when the hair
    /// should not come back) when their own choice, its kind's or the rule hides it and they are not in a fight with "show headgear in a fight"
    /// on; the backpack when their own choice, its kind's or the rule hides it.
    /// </summary>
    public static Hide MaskFor(Options o, in Facts f, Choice person, Choice kind = default)
    {
        if (!o.Enabled) return Hide.None;
        var mask = Hide.None;
        if (HeadgearHidden(o, f, person, kind) && !(o.ShowInFights && f.InFight))
        {
            mask |= Hide.Headgear;
            if (o.Eyewear) mask |= Hide.Eyewear;
            if (!o.ShowHair) mask |= Hide.KeepHairHidden;
        }
        if (BackpackHidden(o, f, person, kind)) mask |= Hide.Backpack;
        return mask;
    }

    /// <summary>
    /// What the switch does for a group of selected people (the key or the button): when any of them shows the gear, all of them hide it, else
    /// all of them show it. Returns the new hidden state.
    /// </summary>
    public static bool SwitchTo(IEnumerable<bool> hiddenNow) => !hiddenNow.All(h => h);

    /// <summary>
    /// The choice to keep after a switch: a choice equal to what the rule gives on its own is dropped (null), so a person switched back follows the
    /// rule again when the rule changes later.
    /// </summary>
    public static bool? Keep(bool wanted, bool byRule) => wanted == byRule ? null : wanted;
}

/// <summary>
/// When a person counts as in a fight for the look ("Show headgear in a fight"). The simulation's fight flag drops between foes and at a knock-down,
/// which would pop the helmet off and on; so a fight is held for <see cref="HoldTicks"/> after the last tick seen fighting, and for as long as the
/// person lies knocked out after it (then the hold starts again when they are up).
/// </summary>
public static class Fights
{
    /// <summary>About 10 game seconds (the simulation runs 30 ticks a game second): paused, the hold waits too.</summary>
    public const long HoldTicks = 300;

    /// <summary>Fighting this tick: hand to hand (the fight flag), or shooting or manning a turret (combat mode).</summary>
    public static bool Fighting(bool inCombat, bool combatMode) => inCombat || combatMode;

    /// <summary>
    /// One person's step at <paramref name="tick"/>, from the tick they were last held in a fight (<paramref name="last"/>, null: never or forgotten):
    /// whether the look counts them in a fight, and the tick to remember (null: forget them). A tick before <paramref name="last"/> is another world
    /// (an older save loaded): forgotten.
    /// </summary>
    public static (bool InFight, long? Last) Step(bool fighting, bool knockedOut, long tick, long? last)
    {
        if (fighting) return (true, tick);
        if (last is not { } l || tick < l) return (false, null);
        if (knockedOut) return (true, tick);
        return tick - l <= HoldTicks ? (true, l) : (false, null);
    }
}
