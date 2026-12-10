using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Ui;
using Meitou.Simulation;

namespace HideHeadgear;

/// <summary>
/// The boxes in the player's inventory windows ("Boxes in the inventory"), as in the original Hide your helmet: a small button beside the head slot
/// and one beside the backpack slot, with an X while that gear is hidden; a click switches it (<see cref="Switch.Apply"/>) for the window's person,
/// or for the kind of item they wear. Only in the windows of the player's own people (the inventory and the pinned ones), never on the HUD.
/// A postfix on the game's <c>AddFaithfulContent(string, List&lt;UiControl&gt;)</c> adds the two controls after the window's own content (so the
/// slots are where they are drawn); a press on one raises the screen host's <c>Activated</c> event with its name, read here. Up to 0.17.1 both
/// members are PlayerInterface's own; from 0.17.2 the content is ScreenRouter's and the window's person InventoryWindows' (parts that hold
/// PlayerInterface back), so every member is found by its type and name, and a missing one turns the boxes off with a log line.
/// </summary>
static class Boxes
{
    internal const string HeadgearName = "HideHeadgear.headgear", BackpackName = "HideHeadgear.backpack";
    const string PinnedPrefix = "inventory-pin-";

    internal static MethodInfo? AddContent;
    static Type? ui;
    static FieldInfo? screensField, uiOfPart;
    static MethodInfo? windowCharacter;
    static Func<object, object?>? windowsOf;
    /// <summary>The screen hosts listened to (the interface makes a new one when its UI reloads).</summary>
    static readonly ConditionalWeakTable<MyGuiScreenHost, object> subscribed = new();
    static int errors;
    internal static long Clicks;

    /// <summary>
    /// Finds the members; null when every one is there, else the first missing one named. Shared with the offline check.
    /// </summary>
    internal static string? Find()
    {
        ui = AccessTools.TypeByName("Meitou.Game.PlayerInterface");
        if (ui is null) return "PlayerInterface";
        var host = typeof(MyGuiScreenHost);
        screensField = AccessTools.GetDeclaredFields(ui).FirstOrDefault(f => f.FieldType == host);
        if (screensField is null) return "PlayerInterface's MyGuiScreenHost field";

        // The content: ScreenRouter's (0.17.2 on) or PlayerInterface's own (to 0.17.1).
        var router = AccessTools.TypeByName("Meitou.Game.Ui.ScreenRouter");
        AddContent = (router is null ? null : AccessTools.Method(router, "AddFaithfulContent", [typeof(string), typeof(List<UiControl>)]))
            ?? AccessTools.Method(ui, "AddFaithfulContent", [typeof(string), typeof(List<UiControl>)]);
        if (AddContent is null) return "AddFaithfulContent(string, List<UiControl>)";
        uiOfPart = AddContent.DeclaringType == ui ? null
            : AccessTools.GetDeclaredFields(AddContent.DeclaringType!).FirstOrDefault(f => f.FieldType == ui);
        if (AddContent.DeclaringType != ui && uiOfPart is null) return $"{AddContent.DeclaringType!.Name}'s PlayerInterface field";

        // The window's person: InventoryWindows.WindowCharacter (0.17.2 on, a part PlayerInterface holds) or PlayerInterface's own.
        var windows = AccessTools.TypeByName("Meitou.Game.Ui.InventoryWindows");
        windowCharacter = (windows is null ? null : AccessTools.Method(windows, "WindowCharacter", [typeof(string)]))
            ?? AccessTools.Method(ui, "WindowCharacter", [typeof(string)]);
        if (windowCharacter is null || windowCharacter.ReturnType != typeof(CharacterSnapshot)) return "WindowCharacter(string)";
        if (windowCharacter.DeclaringType != ui)
        {
            var part = windowCharacter.DeclaringType!;
            if (AccessTools.GetDeclaredProperties(ui).FirstOrDefault(p => p.PropertyType == part && p.GetMethod is not null) is { } prop) windowsOf = prop.GetValue;
            else if (AccessTools.GetDeclaredFields(ui).FirstOrDefault(f => f.FieldType == part) is { } field) windowsOf = field.GetValue;
            else return $"PlayerInterface's {part.Name}";
        }
        return null;
    }

    internal static void Install(Harmony h) => h.Patch(AddContent, postfix: new HarmonyMethod(typeof(Boxes), nameof(After)));

    /// <summary>The player interface behind the patched method's instance.</summary>
    static object? UiOf(object instance) => uiOfPart is null ? instance : uiOfPart.GetValue(instance);

    /// <summary>The person a character window shows (the lead selected one, or a pinned window's own).</summary>
    static CharacterSnapshot? PersonOf(object player, string screen)
    {
        object? owner = windowsOf is null ? player : windowsOf(player);
        return owner is null ? null : windowCharacter!.Invoke(owner, [screen]) as CharacterSnapshot;
    }

    static bool IsCharacterWindow(string screen) => screen == "inventory" || screen.StartsWith(PinnedPrefix, StringComparison.Ordinal);

    public static void After(object __instance, string id, List<UiControl> controls)
    {
        try
        {
            var o = Options.Current;
            if (!o.Enabled || !o.InventoryBoxes || !IsCharacterWindow(id) || UiOf(__instance) is not { } player) return;
            Listen(player);
            if (PersonOf(player, id) is not { IsPlayer: true, Appearance: { Animal: null } } shown) return;
            var person = Host.Current?.LastIndex?.ById(shown.Id)
                ?? new Person(shown.Id, shown.Name, shown.RecordId, new Facts(true, false, false), Choices.KeyOf(shown.Name, shown.RecordId), false,
                    shown.Appearance);
            Add(controls, o, person, Switch.Gear.Headgear);
            Add(controls, o, person, Switch.Gear.Backpack);
        }
        catch (Exception e)
        {
            if (Interlocked.Increment(ref errors) <= 3) HideHeadgearMod.Context?.LogError($"inventory box: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>The screen host's clicks reach <see cref="OnEvent"/>, once per host, with the interface it belongs to.</summary>
    static void Listen(object player)
    {
        if (screensField!.GetValue(player) is not MyGuiScreenHost host || subscribed.TryGetValue(host, out _)) return;
        subscribed.AddOrUpdate(host, player);
        var weak = new WeakReference(player);
        host.Activated += e => { if (weak.Target is { } p) OnEvent(p, e); };
    }

    static void OnEvent(object player, MyGuiEvent e)
    {
        Switch.Gear gear;
        if (e.Widget == HeadgearName) gear = Switch.Gear.Headgear;
        else if (e.Widget == BackpackName) gear = Switch.Gear.Backpack;
        else return;
        try
        {
            if (!IsCharacterWindow(e.Screen) || Host.Current?.LastIndex is not { } index) return;
            if (PersonOf(player, e.Screen) is not { } shown || index.ById(shown.Id) is not { } person) return;
            Interlocked.Increment(ref Clicks);
            Switch.Apply(gear, [person], backToRule: false);
        }
        catch (Exception ex)
        {
            if (Interlocked.Increment(ref errors) <= 3) HideHeadgearMod.Context?.LogError($"inventory box click: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>One box beside the slot of <paramref name="gear"/>, where it fits; none when the slot is not there or no place is free.</summary>
    static void Add(List<UiControl> controls, Options o, Person person, Switch.Gear gear)
    {
        bool head = gear == Switch.Gear.Headgear;
        if (controls.Any(c => c.Name == (head ? HeadgearName : BackpackName)) || Place(controls, head) is not { } at) return;
        bool hidden = Switch.Hidden(o, gear, person);
        var kind = person.Worn.Kind(gear, o);
        string what = head ? "headgear" : "backpack";
        string tip = o.SwitchBy == SwitchBy.Kind
            ? kind is null ? $"{person.Name} wears no {what}: put one on to show or hide that kind on everyone"
                : $"{kind.Name}: {(hidden ? "hidden" : "shown")}. Click to {(hidden ? "show" : "hide")} it on everyone who wears it"
            : $"{person.Name}'s {what}: {(hidden ? "hidden" : "shown")}. Click to {(hidden ? "show" : "hide")} it";
        var template = controls.FirstOrDefault(c => c.Type == "Button" && c.Name == "ArrangeButton")
            ?? controls.FirstOrDefault(c => c.Type == "Button" && c.Skin.Length > 0);
        var properties = new Dictionary<string, string>(template?.Properties ?? new Dictionary<string, string>())
        {
            ["Checked"] = hidden ? "true" : "false",
            [UiTooltips.Text] = tip,
            // The window's button font does not fit a box this small (nothing showed in a live 0.18.0 run): the X is Meitou's own text, sized to it.
            ["FontPixels"] = ((int)MathF.Round(at.Height * 0.8f)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["TextAlign"] = "Center",
        };
        string name = head ? HeadgearName : BackpackName;
        controls.Add(template is null
            ? new UiControl(name, "Button", at, hidden ? "X" : "", name, "Kenshi_Button1", true, properties, default, Pickable: true)
            : template with { Name = name, Bounds = at, Caption = hidden ? "X" : "", Action = name, Enabled = true, Properties = properties, Pickable = true,
                Argument = "", TextColour = HideHeadgearUi.Bone, TextScale = null });
    }

    /// <summary>
    /// Where the box of the head slot (<paramref name="head"/>) or of the backpack slot goes in a character window's arranged controls: the first free
    /// of a few places around the slot. Head: left of it, top-aligned, as the original. Backpack: right of it, else above its right end (beside the
    /// centred BACKPACK title), else under its right end. Where the window is too narrow for any of those (4:3 and 5:4 screens, where the game's own
    /// slots run into each other), inside the slot along its left or right edge, from the top down (the item's picture is centred in it). Null
    /// when the slot is not there or closed (a person who cannot wear one), or no place is free.
    /// </summary>
    internal static UiRect? Place(List<UiControl> controls, bool head)
    {
        if (controls.FirstOrDefault(c => c.Name == (head ? "head" : "backpack_attach")) is not { Enabled: true } slot) return null;
        float size = MathF.Round(Math.Clamp(Size(controls, slot), 12f, 40f));
        float gap = MathF.Max(2, MathF.Round(size / 6));
        var b = slot.Bounds;
        UiRect left = new(b.X - gap - size, b.Y, size, size), right = new(b.X + b.Width + gap, b.Y, size, size);
        UiRect underLeft = new(b.X, b.Y + b.Height + gap, size, size), underRight = new(b.X + b.Width - size, b.Y + b.Height + gap, size, size);
        UiRect aboveRight = new(b.X + b.Width - size, b.Y - gap - size, size, size);
        UiRect[] places = head ? [left, right, underLeft] : [right, aboveRight, underRight, left];
        foreach (var r in places) if (Free(r, slot.Bounds, controls)) return r;
        float[] edges = head ? [b.X + gap, b.X + b.Width - gap - size] : [b.X + b.Width - gap - size, b.X + gap];
        for (float y = b.Y + gap; y + size <= b.Y + b.Height - gap; y += MathF.Max(2, size / 2))
            foreach (float x in edges)
                if (new UiRect(x, y, size, size) is var inside && Free(inside, slot.Bounds, controls)) return inside;
        return null;
    }

    /// <summary>The box's side: about a quarter of the head slot's height (18 px at 1080p, the original's), the same for both boxes.</summary>
    static float Size(List<UiControl> controls, UiControl slot) =>
        (controls.FirstOrDefault(c => c.Name == "head")?.Bounds.Height ?? slot.Bounds.Height) * 0.23f;

    /// <summary>
    /// Whether nothing else of the window is there: no control may overlap the box (by more than a pixel) unless it holds both the box and the slot
    /// (the window and its panels), or is the slot or lies in it (the item worn there). A text box takes only the room of its caption, aligned as
    /// it says (the BACKPACK title is centred over the slot, WEAPON I starts at the left): an estimate on the safe side, 0.6 of its height a letter.
    /// </summary>
    internal static bool Free(UiRect box, UiRect slot, List<UiControl> controls)
    {
        var r = new UiRect(box.X + 1, box.Y + 1, box.Width - 2, box.Height - 2);
        foreach (var c in controls)
        {
            if (Taken(c) is not { } b || b.Width <= 0 || b.Height <= 0 || !Overlaps(r, b) || Holds(slot, c.Bounds)) continue;
            if (!(Holds(c.Bounds, r) && Holds(c.Bounds, slot))) return false;
        }
        return true;
    }

    /// <summary>The room a control takes: a text box its caption (none without one), any other its whole rectangle.</summary>
    static UiRect? Taken(UiControl c)
    {
        if (c.Type != "TextBox") return c.Bounds;
        if (c.Caption.Length == 0) return null;
        var b = c.Bounds;
        float width = MathF.Min(b.Width, c.Caption.Length * b.Height * 0.6f + 4);
        string align = c.Properties.GetValueOrDefault("TextAlign") ?? "";
        float x = align.Contains("Right", StringComparison.Ordinal) ? b.X + b.Width - width
            : align.Contains("Left", StringComparison.Ordinal) ? b.X
            : b.X + (b.Width - width) / 2;
        return new UiRect(x, b.Y, width, b.Height);
    }

    static bool Overlaps(UiRect a, UiRect b) => a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    static bool Holds(UiRect outer, UiRect inner) =>
        outer.X <= inner.X && outer.Y <= inner.Y && outer.X + outer.Width >= inner.X + inner.Width && outer.Y + outer.Height >= inner.Y + inner.Height;
}
