using HarmonyLib;
using Meitou.Modding;
using Meitou.Simulation;

namespace HideHeadgear;

/// <summary>
/// Hide Headgear: hats, helmets and (if you want) backpacks are not drawn on the people you choose: all your people, your current squad, everyone,
/// everyone but yours, or only the ones you switch by hand (the boxes in their inventory windows, Ctrl+H / Ctrl+B), person by person or by kind of
/// item. Visual only: the items stay worn with their armour and stats, and the hair under a hidden hat comes back. See README.txt.
/// </summary>
public sealed class HideHeadgearMod : IMod
{
    internal static ModContext? Context;
    internal const string SettingsFile = "HideHeadgear.settings.json";

    public void Initialize(ModContext c)
    {
        Context = c;
        Looks.Log = c.Log;
        Looks.LogError = c.LogError;
        if (Looks.Missing is { } missing)
        {
            c.LogError($"this game lacks {missing}: Hide Headgear is off (it needs a rebuild for this version)");
            return;
        }

        bool native = false;
        if (SettingsPage.Register(c, c.LogError) is { } page)
        {
            native = true;
            Options.Current = page;
        }
        else Options.Current = Options.Load(Path.Combine(c.Folder, SettingsFile), c.LogError);
        Kinds.LogError = c.LogError;
        int kinds = Kinds.Load();

        // Each world (new game, load) gets its look builder and its own people's choices, which go into the save.
        c.AddSystem("hide headgear choices", build =>
        {
            Looks.Source = build.Data.Appearances;
            return new ChoicesSystem(c);
        }, SystemAnchor.End);

        var parts = new List<string>();
        if (Draw.Find() is { } held)
        {
            Draw.Target = held;
            c.Harmony.Patch(held, prefix: new HarmonyMethod(typeof(Draw), nameof(Draw.Prefix)), postfix: new HarmonyMethod(typeof(Draw), nameof(Draw.Postfix)));
            parts.Add($"drawing through {held.DeclaringType?.Name}.{held.Name}");
        }
        else parts.Add("NOT drawing: this game has no held-tool look method (HeldToolLooks/GameHost.HeldLook), or no window (a headless run)");
        if (Keys.Target() is { } uiKey)
        {
            c.Harmony.Patch(uiKey, postfix: new HarmonyMethod(typeof(Keys), nameof(Keys.Postfix)));
            parts.Add("keys ready");
        }
        else parts.Add("no keys (PlayerInterface.UiKey not found)");
        if (Boxes.Find() is { } missing2) parts.Add($"no inventory boxes ({missing2} not found)");
        else
        {
            Boxes.Install(c.Harmony);
            parts.Add($"inventory boxes through {Boxes.AddContent!.DeclaringType?.Name}.{Boxes.AddContent.Name}");
        }
        parts.Add($"{kinds} kinds of gear switched ({Kinds.File ?? "not kept"})");

        c.AddUi(new HideHeadgearUi());
        c.AddDebugCommand("Hide Headgear: status", _ => Status());
        c.AddDebugCommand("Hide Headgear: show/hide the selected people's headgear", d => Debug(d, Switch.Gear.Headgear));
        c.AddDebugCommand("Hide Headgear: show/hide the selected people's backpacks", d => Debug(d, Switch.Gear.Backpack));
        c.Log($"ready ({Layout.Name} build): {Options.Current.Describe()}; settings {(native ? "on the Mod settings page" : "from " + SettingsFile)}; " +
            string.Join(", ", parts));
    }

    /// <summary>The F10 status row.</summary>
    internal static string Status()
    {
        var o = Options.Current;
        var index = Host.Current?.LastIndex;
        int people = 0, hiding = 0;
        if (index is not null)
            foreach (var c in index.Snapshot.Characters)
                if (c.Appearance is { Animal: null } look && index.TryGet(look, out var p))
                {
                    people++;
                    if (Rules.MaskFor(o, p.Facts, p.Own, Kinds.Of(p.Worn, o)) != Hide.None) hiding++;
                }
        return $"Hide Headgear: {(o.Enabled ? "on" : "OFF")}, drawing {Host.Status}; {people} people drawn, {hiding} with gear to hide; " +
            $"looks made {Looks.Made}, failed {Looks.Failed}, waiting {Looks.Waiting}; {Draw.Swapped} draws swapped; {Choices.Count} own choices, " +
            $"{Kinds.Count} kinds; {FightMemory.Count} held in a fight; {Interlocked.Read(ref Boxes.Clicks)} box clicks";
    }

    /// <summary>An F10 switch row: the people selected (F10's selection, else the last drawn one's).</summary>
    static string Debug(DebugCommandContext d, Switch.Gear gear)
    {
        var index = Host.Current?.LastIndex;
        if (index is null) return "Hide Headgear: nothing drawn yet";
        var people = d.Selected.Select(index.ById).OfType<Person>().Where(p => p.ChoiceKey is not null).ToList();
        return Switch.Apply(gear, people.Count > 0 ? people : Switch.Selected(), backToRule: false);
    }
}
