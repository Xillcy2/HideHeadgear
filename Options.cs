using System.Runtime.CompilerServices;
using System.Text.Json;
using Meitou.Modding;

namespace HideHeadgear;

/// <summary>Whose gear a rule covers.</summary>
public enum Who
{
    /// <summary>Nobody, except the people switched by hand (the keys).</summary>
    Picked,
    /// <summary>The player's people in the squad shown on the squad bar (the squad tab picked).</summary>
    Squad,
    /// <summary>Every player character.</summary>
    Yours,
    /// <summary>Everyone who is not a player character.</summary>
    Others,
    /// <summary>Every person.</summary>
    Everyone,
}

/// <summary>What the inventory boxes and the keys switch.</summary>
public enum SwitchBy
{
    /// <summary>The person's own gear (kept in the save).</summary>
    Person,
    /// <summary>The kind of item the person wears (every Iron Hat, on everyone), kept for all games (<see cref="Kinds"/>).</summary>
    Kind,
}

/// <summary>A key combination that switches gear: Ctrl and a letter, or none.</summary>
public readonly record struct KeyChoice(GameKey? Key)
{
    public static KeyChoice Off => new(null);
}

/// <summary>
/// The settings as the mod reads them: one immutable object, replaced as a whole when a setting changes (<see cref="SettingsPage"/>, the game's
/// Settings &gt; Mod settings page; on a game without that page, <c>HideHeadgear.settings.json</c>). Read anywhere through <see cref="Current"/>.
/// </summary>
public sealed record Options
{
    public static volatile Options Current = new();

    public bool Enabled { get; init; } = true;
    public Who HeadgearOn { get; init; } = Who.Yours;
    /// <summary>Hidden headgear shows while its wearer fights (<see cref="Fights"/>: held a while after, and while knocked out).</summary>
    public bool ShowInFights { get; init; }
    /// <summary>The hair and beard a hidden hat covered show.</summary>
    public bool ShowHair { get; init; } = true;
    /// <summary>Items worn in the eyes slot go with the headgear.</summary>
    public bool Eyewear { get; init; } = true;
    public Who BackpacksOn { get; init; } = Who.Picked;
    /// <summary>The boxes beside the head and backpack slots of the player's inventory windows (<see cref="Boxes"/>).</summary>
    public bool InventoryBoxes { get; init; } = true;
    public SwitchBy SwitchBy { get; init; } = SwitchBy.Person;
    public KeyChoice HeadgearKey { get; init; } = new(GameKey.H);
    public KeyChoice BackpackKey { get; init; } = new(GameKey.B);
    /// <summary>A short line when a box or a key switches gear.</summary>
    public bool Notes { get; init; } = true;

    /// <summary>One line for the log.</summary>
    public string Describe() => !Enabled ? "off" : string.Join(", ", new[]
    {
        $"headgear hidden on {Text(HeadgearOn)}" + (ShowInFights ? " (shown in fights)" : ""),
        ShowHair ? "hair comes back" : "hair stays hidden",
        Eyewear ? "eyewear too" : "eyewear stays",
        $"backpacks hidden on {Text(BackpacksOn)}",
        InventoryBoxes ? "inventory boxes" : "no inventory boxes",
        SwitchBy == SwitchBy.Kind ? "switching kinds of gear" : "switching people",
        $"keys {KeyText(HeadgearKey)} / {KeyText(BackpackKey)}",
    });

    internal static string Text(Who who) => who switch
    {
        Who.Squad => "your current squad",
        Who.Yours => "all your people",
        Who.Others => "everyone but your people",
        Who.Everyone => "everyone",
        _ => "only the people you pick",
    };

    internal static string KeyText(KeyChoice k) => k.Key is { } key ? $"Ctrl+{key}" : "off";

    // ------------------------------------------------------------------ the settings file (games without the Mod settings page)

    sealed class FileShape
    {
        public bool Enabled { get; set; } = true;
        public string HeadgearOn { get; set; } = SettingsPage.WhoChoices[(int)Who.Yours];
        public bool ShowInFights { get; set; }
        public bool ShowHair { get; set; } = true;
        public bool Eyewear { get; set; } = true;
        public string BackpacksOn { get; set; } = SettingsPage.WhoChoices[(int)Who.Picked];
        public bool InventoryBoxes { get; set; } = true;
        public string SwitchBy { get; set; } = SettingsPage.SwitchChoices[(int)HideHeadgear.SwitchBy.Person];
        public string HeadgearKey { get; set; } = "Ctrl+H";
        public string BackpackKey { get; set; } = "Ctrl+B";
        public bool Notes { get; set; } = true;
    }

    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>The settings in a settings file, or the defaults when it is missing; an unreadable file gives the defaults and an error line.</summary>
    public static Options Load(string path, Action<string> error)
    {
        try
        {
            if (!File.Exists(path)) return new();
            var f = JsonSerializer.Deserialize<FileShape>(File.ReadAllText(path), Json) ?? new();
            return new SettingsPage
            {
                Enabled = f.Enabled, HeadgearOn = f.HeadgearOn, ShowInFights = f.ShowInFights, ShowHair = f.ShowHair, Eyewear = f.Eyewear,
                BackpacksOn = f.BackpacksOn, InventoryBoxes = f.InventoryBoxes, SwitchBy = f.SwitchBy, HeadgearKey = f.HeadgearKey,
                BackpackKey = f.BackpackKey, Notes = f.Notes,
            }.ToOptions();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            error($"settings file unreadable, using defaults: {e.Message}");
            return new();
        }
    }
}

/// <summary>
/// Hide Headgear's group on the game's Settings &gt; Mod settings page (<c>ModContext.AddSettings</c>). The game sets these properties on the window
/// thread (also while paused) and keeps the player's values in meitou.user.json; each change replaces <see cref="Options.Current"/> at once, and the
/// next frame draws with it. The property names are the saved keys: renaming one loses the player's value.
/// </summary>
public sealed class SettingsPage
{
    internal static readonly string[] WhoChoices =
        ["Only the people you pick", "Your current squad", "All your people", "Everyone but your people", "Everyone"];
    internal static readonly string[] SwitchChoices = ["This person", "This kind of gear"];
    internal static readonly string[] HeadgearKeys = ["Ctrl+H", "Ctrl+G", "Ctrl+J", "Off"];
    internal static readonly string[] BackpackKeys = ["Ctrl+B", "Ctrl+N", "Ctrl+K", "Off"];

    [Setting("Hide Headgear", Hint = "Off: everyone's headgear and backpacks show as in the game. Nothing is taken off: the items stay worn and keep their armour and stats.")]
    public bool Enabled { get; set; } = true;

    [Setting("Hide headgear on", Options = ["Only the people you pick", "Your current squad", "All your people", "Everyone but your people", "Everyone"],
        Hint = "Whose hats and helmets are not drawn. Your current squad: the squad picked on the squad bar. The headgear key switches single people either way.")]
    public string HeadgearOn { get; set; } = WhoChoices[(int)Who.Yours];

    [Setting("Show headgear in a fight", Hint = "Hidden headgear comes back while its wearer fights (hand to hand, shooting or on a turret), stays on while they are knocked out, and goes again about 10 seconds after the fight.")]
    public bool ShowInFights { get; set; }

    [Setting("Hair comes back", Hint = "The hair and beard a hat covered show while the hat is hidden. Off: the head stays as under the hat.")]
    public bool ShowHair { get; set; } = true;

    [Setting("Hide eyewear too", Hint = "Items worn in the eyes slot (goggles and masks some mods add) are hidden with the headgear.")]
    public bool Eyewear { get; set; } = true;

    [Setting("Hide backpacks on", Options = ["Only the people you pick", "Your current squad", "All your people", "Everyone but your people", "Everyone"],
        Hint = "Whose backpacks are not drawn. A lantern on a hidden backpack still gives its light.")]
    public string BackpacksOn { get; set; } = WhoChoices[(int)Who.Picked];

    [Setting("Boxes in the inventory", Hint = "Two small boxes in each of your people's inventory windows, beside the head slot and the backpack slot: an X while that gear is hidden. Click one to show or hide it; what a click changes is the next setting.")]
    public bool InventoryBoxes { get; set; } = true;

    [Setting("The boxes and keys switch", Options = ["This person", "This kind of gear"],
        Hint = "This person: that one person's gear, kept in the save. This kind of gear: every item of that kind (all Iron Hats, all Large Backpacks) on everyone who wears it, kept for all your games. A person you switched by hand keeps that choice.")]
    public string SwitchBy { get; set; } = SwitchChoices[(int)HideHeadgear.SwitchBy.Person];

    [Setting("Headgear key", Options = ["Ctrl+H", "Ctrl+G", "Ctrl+J", "Off"],
        Hint = "Shows or hides the headgear of the selected people (or its kind, see above). With Shift as well: back to the rule above.")]
    public string HeadgearKey { get; set; } = HeadgearKeys[0];

    [Setting("Backpack key", Options = ["Ctrl+B", "Ctrl+N", "Ctrl+K", "Off"],
        Hint = "Shows or hides the backpacks of the selected people (or their kind). With Shift as well: back to the rule above.")]
    public string BackpackKey { get; set; } = BackpackKeys[0];

    [Setting("Say what changed", Hint = "A short line at the top of the screen when a box or a key shows or hides gear.")]
    public bool Notes { get; set; } = true;

    /// <summary>The settings as the mod reads them.</summary>
    public Options ToOptions() => new()
    {
        Enabled = Enabled,
        HeadgearOn = WhoOf(HeadgearOn, Who.Yours),
        ShowInFights = ShowInFights,
        ShowHair = ShowHair,
        Eyewear = Eyewear,
        BackpacksOn = WhoOf(BackpacksOn, Who.Picked),
        InventoryBoxes = InventoryBoxes,
        SwitchBy = Array.IndexOf(SwitchChoices, SwitchBy) == (int)HideHeadgear.SwitchBy.Kind ? HideHeadgear.SwitchBy.Kind : HideHeadgear.SwitchBy.Person,
        HeadgearKey = KeyOf(HeadgearKey),
        BackpackKey = KeyOf(BackpackKey),
        Notes = Notes,
    };

    internal static Who WhoOf(string text, Who fallback) => Array.IndexOf(WhoChoices, text) is var i and >= 0 ? (Who)i : fallback;

    /// <summary>"Ctrl+H" to the key H; "Off" (or anything else) to none.</summary>
    internal static KeyChoice KeyOf(string text) =>
        text.StartsWith("Ctrl+", StringComparison.OrdinalIgnoreCase) && Enum.TryParse<GameKey>(text[5..], ignoreCase: true, out var key)
            ? new KeyChoice(key)
            : KeyChoice.Off;

    /// <summary>
    /// Registers the page and returns its values (the player's saved ones are set before AddSettings returns); every change is published again.
    /// Null on a game without the page: AddSettings would throw when this method is compiled, so it is kept apart.
    /// </summary>
    public static Options? Register(ModContext c, Action<string> logError)
    {
        try { return RegisterNative(c); }
        catch (Exception e) when (e is MissingMethodException or TypeLoadException or MissingFieldException)
        {
            logError($"this game has no Mod settings page ({e.GetType().Name}): using {HideHeadgearMod.SettingsFile}");
            return null;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            logError($"Mod settings page refused Hide Headgear's settings ({e.Message}): using {HideHeadgearMod.SettingsFile}");
            return null;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Options RegisterNative(ModContext c)
    {
        var page = new SettingsPage();
        var group = c.AddSettings(page);
        group.Changed += _ => Options.Current = page.ToOptions();
        return page.ToOptions();
    }
}
