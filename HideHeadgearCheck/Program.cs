using Stopwatch = System.Diagnostics.Stopwatch;
using System.Reflection;
using HarmonyLib;
using HideHeadgear;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Simulation;
#if MEITOU_MODERN
using Meitou.Simulation.Population;
#endif

// The game folder: MEITOU_GAME_DIR, else the one this check was built against, else the newest version the launcher installed.
string meitou = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meitou");
string? builtFor = typeof(Program).Assembly.GetCustomAttributes(typeof(AssemblyMetadataAttribute), false)
    .Cast<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "GameDir")?.Value;
string gameDir = Environment.GetEnvironmentVariable("MEITOU_GAME_DIR") is { Length: > 0 } fromEnv ? fromEnv
    : builtFor is { Length: > 0 } && Directory.Exists(builtFor) ? builtFor
    : Directory.GetDirectories(Path.Combine(meitou, "versions")).Order(StringComparer.OrdinalIgnoreCase).Last();
Console.WriteLine($"game: {gameDir} (Hide Headgear {Layout.Name} build)");
AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
{
    string f = Path.Combine(gameDir, new AssemblyName(e.Name).Name + ".dll");
    return File.Exists(f) ? Assembly.LoadFrom(f) : null;
};
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) failures++; }
string command = args.FirstOrDefault() ?? "hooks";

if (command == "hooks")
{
    // Every member Hide Headgear needs, found in the real DLLs the way the mod finds them, and every Harmony patch applied for real (Harmony refuses
    // a patch whose parameters don't match), then removed: what would otherwise only show in game as an error line.
    Assembly.LoadFrom(Path.Combine(gameDir, "MeitouClient.dll"));
    Check(Looks.Missing is null, $"loadout copy: {Looks.Missing ?? "MemberwiseClone + Loadout.<Clothing>k__BackingField found"}");
    Console.WriteLine($"     Create(string, Loadout, bool?) {(Looks.CreateShaved is null ? "absent (older game: Create(string, Loadout))" : "found")}, " +
        $"CharacterAppearance.Shaved {(Looks.ShavedProperty is null ? "absent" : "found")}");
    var held = Draw.Find();
    Check(held is not null, $"held-tool look method: {(held is null ? "none" : $"{held.DeclaringType?.FullName}.{held.Name}({string.Join(", ", held.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name))})")}");
    if (held is not null)
    {
        var chain = HostChain.For(held.DeclaringType!, out string problem);
        Check(chain is not null, $"host chain: {problem}");
    }
    var key = Keys.Target();
    Check(key is not null, "PlayerInterface.UiKey(Key, bool, bool) found");
    string? boxProblem = Boxes.Find();
    Check(boxProblem is null, $"inventory boxes: {boxProblem ?? $"{Boxes.AddContent!.DeclaringType!.Name}.AddFaithfulContent, WindowCharacter, the screen host"}");
    var harmony = new Harmony("hideheadgear.check");
    if (held is not null)
        try { harmony.Patch(held, prefix: new HarmonyMethod(typeof(Draw), nameof(Draw.Prefix)), postfix: new HarmonyMethod(typeof(Draw), nameof(Draw.Postfix))); Check(true, "drawing prefix + postfix applied"); }
        catch (Exception e) { Check(false, $"drawing patch: {e.GetBaseException().Message}"); }
    if (key is not null)
        try { harmony.Patch(key, postfix: new HarmonyMethod(typeof(Keys), nameof(Keys.Postfix))); Check(true, "key postfix applied"); }
        catch (Exception e) { Check(false, $"key patch: {e.GetBaseException().Message}"); }
    if (boxProblem is null)
        try { Boxes.Install(harmony); Check(true, "inventory box postfix applied"); }
        catch (Exception e) { Check(false, $"inventory box patch: {e.GetBaseException().Message}"); }
    Console.WriteLine($"     patched: {string.Join(", ", harmony.GetPatchedMethods().Select(m => $"{m.DeclaringType?.Name}.{m.Name}"))}");
    harmony.UnpatchAll("hideheadgear.check");
    // The settings page takes every setting (the game refuses the whole mod for one bad one).
    try
    {
        var group = (Meitou.Modding.ModSettingsGroup)Activator.CreateInstance(typeof(Meitou.Modding.ModSettingsGroup),
            BindingFlags.Instance | BindingFlags.NonPublic, null, ["HideHeadgear", "Hide Headgear", new SettingsPage()], null)!;
        Check(group.Settings.Count == 11, $"settings page: {group.Settings.Count} settings: {string.Join(" | ", group.Settings.Select(s => $"{s.Label} [{s.Kind}{(s.Kind == Meitou.Modding.ModSettingKind.List ? ": " + string.Join("/", s.Options) : "")}]"))}");
    }
    catch (Exception e) { Check(false, $"settings page refused: {e.GetBaseException().Message}"); }
    // The keys the settings offer exist in this game's key enum.
    foreach (var k in SettingsPage.HeadgearKeys.Concat(SettingsPage.BackpackKeys).Where(k => k != "Off"))
        Check(SettingsPage.KeyOf(k).Key is not null, $"key '{k}' is a key of this game");
}
else if (command == "looks")
{
    // Real looks of the game's own characters, rolled as the game rolls them, then made again without their hats (and backpacks) by the mod.
    bool mods = args.Contains("--mods");
    int per = args.SkipWhile(a => a != "--count").Skip(1).Select(int.Parse).FirstOrDefault(400);
    var clock = Stopwatch.StartNew();
    var install = GameInstall.Open(Environment.GetEnvironmentVariable("KENSHI_DIR") ?? @"E:\SteamLibrary\steamapps\common\Kenshi");
    var db = GameCalls.LoadDatabase(mods ? LoadOrder.FromInstall(install) : LoadOrder.BaseGame(install));
    var source = new GeneratedAppearances(db, install.Root);
    Console.WriteLine($"data: {(mods ? "the install's mods.cfg" : "the base game")}, {db.Files.Count} files ({clock.ElapsedMilliseconds} ms)");
#if MEITOU_MODERN
    var characterType = FcsRecordType.Character;
#else
    var characterType = FcsRecordType.CHARACTER;
#endif
    int hats = 0, packs = 0, eyes = 0, hairBack = 0, hairStays = 0, overlap = 0, kept = 0, keptHidden = 0, untouched = 0, deterministic = 0;
    double hatMs = 0, packMs = 0;
    var problems = new List<string>();
    void Problem(string s) { if (problems.Count < 25) problems.Add(s); }
    static int Slot(GameRecord r) => r.GetInt("slot", Layout.BodySlot);
    static string Sig(CharacterAppearance a) => string.Join(";", a.Parts.Select(p => $"{p.Record.StringId}:{p.Mesh}"));

    foreach (var rec in db.OfType(characterType))
    {
        if (hats >= per && packs >= per) break;
        for (int seed = 1; seed <= 3; seed++)
        {
            CharacterAppearance? look;
            try { look = source.Create(rec.StringId, null, seed); }
            catch (Exception) { continue; }
            if (look is not { Animal: null, Loadout: { } loadout }) continue;
            string before = Sig(look);
            int clothingBefore = loadout.Clothing.Count;
            var packBefore = loadout.Backpack;

            if (hats < per && loadout.Clothing.Any(c => Slot(c.Record) == Layout.HatSlot))
            {
                var mask = Looks.Applicable(look, Hide.Headgear | Hide.Eyewear);
                if (!mask.HasFlag(Hide.Headgear)) Problem($"{rec.Name}: wears a hat but Applicable gave {mask}");
                var t = Stopwatch.StartNew();
                var v = Looks.Make(source, look, rec.StringId, mask, out string? why);
                hatMs += t.Elapsed.TotalMilliseconds;
                if (v is null) { Problem($"{rec.Name} seed {seed}: no variant: {why}"); continue; }
                hats++;
                var removed = loadout.Clothing.Where(c => Slot(c.Record) is Layout.HatSlot or Layout.EyesSlot).Select(c => c.Record).ToHashSet();
                eyes += removed.Count(r => Slot(r) == Layout.EyesSlot);
                if (v.Parts.Any(p => removed.Contains(p.Record))) Problem($"{rec.Name}: hidden item still drawn ({string.Join(", ", removed.Select(r => r.Name))})");
                // Everything else is drawn as before: same records, same meshes (an item's overlap mesh may go back to its own).
                foreach (var p in look.Parts.Where(p => !removed.Contains(p.Record) && !ReferenceEquals(p.Record, look.Hair) && !ReferenceEquals(p.Record, look.Beard)))
                {
                    var same = v.Parts.FirstOrDefault(q => ReferenceEquals(q.Record, p.Record) && q.Field == p.Field && q.Mode == p.Mode && q.Point == p.Point);
                    if (same is null)
                    {
                        if (v.Parts.Any(q => ReferenceEquals(q.Record, p.Record))) overlap++;
                        else Problem($"{rec.Name}: part {p.Record.Name} ({p.Mesh}) lost");
                    }
                    else if (same.Mesh != p.Mesh || same.Colour != p.Colour || same.Material != p.Material) Problem($"{rec.Name}: part {p.Record.Name} changed");
                }
                if (look.Hair is null && v.Hair is not null)
                {
                    hairBack++;
                    if (!v.Parts.Any(p => ReferenceEquals(p.Record, v.Hair)) && v.Hair.GetPath(look.Female ? "mesh female" : "mesh").Length > 0)
                        Problem($"{rec.Name}: hair {v.Hair.Name} is back but has no part");
                }
                else if (look.Hair is null) hairStays++;
                if ((v.HiddenParts & ~look.HiddenParts) != 0) Problem($"{rec.Name}: the variant hides body parts the look did not ({v.HiddenParts:X} vs {look.HiddenParts:X})");
                if (!v.Lights.SequenceEqual(look.Lights)) Problem($"{rec.Name}: lights differ");
                if (v.BodyMesh != look.BodyMesh || !ReferenceEquals(v.Head, look.Head) || !ReferenceEquals(v.Race, look.Race) || v.Female != look.Female)
                    Problem($"{rec.Name}: body, head, race or sex differ");
                kept++;
                // The hair stays off when asked.
                var still = Looks.Make(source, look, rec.StringId, mask | Hide.KeepHairHidden, out _);
                if (still is not null && look.Hair is null && still.Parts.Any(p => ReferenceEquals(p.Record, still.Hair))) Problem($"{rec.Name}: hair drawn with KeepHairHidden");
                else keptHidden++;
                // Made twice: the same look.
                if (Looks.Make(source, look, rec.StringId, mask, out _) is { } again && Sig(again) == Sig(v)) deterministic++;
                else Problem($"{rec.Name}: a second variant differs");
            }
            if (packs < per && packBefore is not null)
            {
                var t = Stopwatch.StartNew();
                var v = Looks.Make(source, look, rec.StringId, Hide.Backpack, out string? why);
                packMs += t.Elapsed.TotalMilliseconds;
                if (v is null) { Problem($"{rec.Name} seed {seed}: no backpack variant: {why}"); continue; }
                packs++;
                if (v.Parts.Any(p => ReferenceEquals(p.Record, packBefore.Record))) Problem($"{rec.Name}: backpack {packBefore.Record.Name} still drawn");
                if (!v.Lights.SequenceEqual(look.Lights)) Problem($"{rec.Name}: backpack variant lost the lights");
                if (v.Parts.Count != look.Parts.Count(p => !ReferenceEquals(p.Record, packBefore.Record))) Problem($"{rec.Name}: backpack variant has other parts changed");
            }
            // The person's own look and loadout are never touched.
            if (Sig(look) == before && loadout.Clothing.Count == clothingBefore && ReferenceEquals(loadout.Backpack, packBefore)) untouched++;
            else Problem($"{rec.Name}: the original look or loadout changed");
            // Nothing to hide: the look itself.
            if (!loadout.Clothing.Any(c => Slot(c.Record) is Layout.HatSlot or Layout.EyesSlot) && Looks.Applicable(look, Hide.Headgear | Hide.Eyewear) != Hide.None)
                Problem($"{rec.Name}: no hat, yet something to hide");
        }
    }
    Check(hats > 0, $"{hats} looks made without their headgear ({(hats > 0 ? hatMs / hats : 0):F2} ms each; {eyes} eyewear items too); " +
        $"hair back on {hairBack}, no hair to bring back on {hairStays}; {overlap} overlap meshes went back to their own");
    Check(packs > 0, $"{packs} looks made without their backpack ({(packs > 0 ? packMs / packs : 0):F2} ms each), lights kept");
    Check(kept == hats && deterministic == hats && keptHidden == hats, $"every headgear variant kept the rest ({kept}), is made the same twice ({deterministic}), keeps the hair off when asked ({keptHidden})");
    Check(untouched > 0, $"{untouched} looks and loadouts left untouched");
    Check(problems.Count == 0, problems.Count == 0 ? "no problems" : "problems:\n  " + string.Join("\n  ", problems));
    Console.WriteLine($"({clock.ElapsedMilliseconds} ms)");
}
else if (command == "switch")
{
    // The rules, the keys' switching of single people and the save data, offline (what the keys do in game ends in Switch.Apply).
    var o = new Options();
    Options.Current = o;
    Choices.Replace([]);
    var mu = new Person(new CharacterId(0, 0), "Mu", "rec", new Facts(true, true, false), Choices.KeyOf("Mu", "rec"), true);
    var ruka = new Person(new CharacterId(1, 0), "Ruka", "rec", new Facts(true, false, false), Choices.KeyOf("Ruka", "rec"), true);
    var npc = new Facts(false, false, false);
    Kinds.File = null;      // the check never writes the player's kinds file
    Kinds.Clear();
    Hide MaskOf(Person p) => Rules.MaskFor(Options.Current, p.Facts, Choices.Of(p.ChoiceKey!), Kinds.Of(p.Worn, Options.Current));
    Check(MaskOf(mu) == (Hide.Headgear | Hide.Eyewear) && Rules.MaskFor(o, npc, default) == Hide.None, "default: your people's headgear (and eyewear) hidden, strangers' shown, backpacks shown");
    Console.WriteLine("     " + Switch.Apply(Switch.Gear.Headgear, [mu], backToRule: false));
    Check(MaskOf(mu) == Hide.None && MaskOf(ruka).HasFlag(Hide.Headgear) && Choices.Count == 1, "the key shows Mu's headgear only (one choice kept)");
    Console.WriteLine("     " + Switch.Apply(Switch.Gear.Headgear, [mu], backToRule: false));
    Check(MaskOf(mu).HasFlag(Hide.Headgear) && Choices.Count == 0, "pressed again: hidden, the same as the rule, so no choice is kept");
    Console.WriteLine("     " + Switch.Apply(Switch.Gear.Headgear, [mu, ruka], backToRule: false));
    Check(MaskOf(mu) == Hide.None && MaskOf(ruka) == Hide.None, "two selected, both hidden: both shown");
    Console.WriteLine("     " + Switch.Apply(Switch.Gear.Backpack, [mu, ruka], backToRule: false));
    Check(MaskOf(mu) == Hide.Backpack && MaskOf(ruka) == Hide.Backpack, "the backpack key hides both backpacks (rule: only the people you pick)");
    Console.WriteLine("     " + Switch.Apply(Switch.Gear.Headgear, [mu], backToRule: true));
    Check(MaskOf(mu) == (Hide.Headgear | Hide.Eyewear | Hide.Backpack) && Choices.Of(mu.ChoiceKey!) == new Choice(null, true), "Ctrl+Shift: Mu's headgear follows the rule again, the backpack choice stays");
    Check(Switch.Apply(Switch.Gear.Headgear, [], false).Contains("select"), "nobody selected: nothing changes, it says so");
    // Saved and read back.
    var ms = new MemoryStream();
    Choices.Write(ms, Choices.Snapshot());
    ms.Position = 0;
    var back = Choices.Read(ms, out string? problem);
    Check(back is not null && problem is null && back.OrderBy(p => p.Key).SequenceEqual(Choices.Snapshot().OrderBy(p => p.Key)), $"choices saved and read back ({back?.Count} people)");
    var bad = new MemoryStream(BitConverter.GetBytes(99));
    Check(Choices.Read(bad, out problem) is null && problem!.Contains("newer"), "a newer save format is refused with a line, not a crash");
    // The rules.
    var everyone = o with { HeadgearOn = Who.Everyone, BackpacksOn = Who.Squad, ShowInFights = true, ShowHair = false, Eyewear = false };
    Check(Rules.MaskFor(everyone, npc, default) == (Hide.Headgear | Hide.KeepHairHidden), "Everyone: a stranger's headgear hidden, hair kept off when 'Hair comes back' is off, no eyewear");
    Check(Rules.MaskFor(everyone, new Facts(true, true, true), default) == Hide.Backpack, "in a fight with 'show in a fight': headgear shows; current squad's backpack hidden");
    Check(Rules.MaskFor(everyone, new Facts(true, false, false), default) == (Hide.Headgear | Hide.KeepHairHidden), "not in the current squad: backpack shown");
    Check(Rules.MaskFor(o with { HeadgearOn = Who.Others }, npc, default).HasFlag(Hide.Headgear) && !Rules.MaskFor(o with { HeadgearOn = Who.Others }, mu.Facts, default).HasFlag(Hide.Headgear), "Everyone but your people");
    Check(Rules.MaskFor(o with { Enabled = false }, mu.Facts, new Choice(true, true)) == Hide.None, "switched off: nothing hidden, own choices included");
    Check(Rules.MaskFor(o with { HeadgearOn = Who.Picked }, mu.Facts, new Choice(true, null)).HasFlag(Hide.Headgear), "Only the people you pick: a picked one is hidden");
    // The settings page's texts to the options.
    var page = new SettingsPage();
    for (int i = 0; i < SettingsPage.WhoChoices.Length; i++)
    {
        page.HeadgearOn = SettingsPage.WhoChoices[i];
        Check(page.ToOptions().HeadgearOn == (Who)i, $"'{SettingsPage.WhoChoices[i]}' reads as {(Who)i}");
    }
    page.HeadgearKey = "Off";
    Check(page.ToOptions().HeadgearKey.Key is null, "key Off: no key");
    page.SwitchBy = SettingsPage.SwitchChoices[1];
    Check(page.ToOptions().SwitchBy == SwitchBy.Kind && new SettingsPage().ToOptions() is { SwitchBy: SwitchBy.Person, InventoryBoxes: true },
        "'This kind of gear' reads as Kind; the defaults: this person, boxes on");

    // Fights: held between foes and while knocked out, then let go.
    long? last = null;
    bool At(bool fighting, bool down, long tick) { var (f, l) = Fights.Step(fighting, down, tick, last); last = l; return f; }
    Check(!At(false, false, 0) && last is null, "never fought: not in a fight, nothing remembered");
    Check(At(true, false, 100) && At(false, false, 101) && At(false, false, 100 + Fights.HoldTicks), "the fight is held for the hold after the last tick seen fighting");
    Check(!At(false, false, 101 + Fights.HoldTicks) && last is null, "after the hold: out of the fight, forgotten");
    At(true, false, 1000);
    Check(At(false, true, 1000 + 5 * Fights.HoldTicks) && At(false, false, 1000 + 6 * Fights.HoldTicks) && !At(false, false, 1001 + 7 * Fights.HoldTicks),
        "knocked out after a fight: held while down, then the hold again once up");
    At(true, false, 5000);
    Check(!At(false, false, 10) && last is null, "an earlier tick (an older save loaded): forgotten");
    Check(!At(false, true, 20), "knocked out without a fight: not in a fight");
    Check(Fights.Fighting(false, true) && Fights.Fighting(true, false) && !Fights.Fighting(false, false), "shooting or a turret (combat mode) counts as fighting");
    FightMemory.NewWorld();
    var someone = new CharacterId(7, 1);
    Check(FightMemory.Step(someone, true, false, 50) && FightMemory.Step(someone, false, false, 60) && FightMemory.Count == 1, "the memory holds a fighter");
    FightMemory.NewWorld();
    Check(!FightMemory.Step(someone, false, false, 61) && FightMemory.Count == 0, "a new world forgets every fighter");

    // Kinds: a kind switched through a person goes for everyone who wears it; a person's own choice comes first.
    var install = GameInstall.Open(Environment.GetEnvironmentVariable("KENSHI_DIR") ?? @"E:\SteamLibrary\steamapps\common\Kenshi");
    var db = GameCalls.LoadDatabase(LoadOrder.BaseGame(install));
    var source = new GeneratedAppearances(db, install.Root);
#if MEITOU_MODERN
    var characterType = FcsRecordType.Character;
#else
    var characterType = FcsRecordType.CHARACTER;
#endif
    // Two looks wearing the same hat, one wearing another, rolled from the game's own characters.
    var hatted = new List<(GameRecord Rec, CharacterAppearance Look, GameRecord Hat)>();
    foreach (var rec in db.OfType(characterType))
    {
        if (hatted.Count > 400) break;
        for (int seed = 1; seed <= 2; seed++)
        {
            try
            {
                if (source.Create(rec.StringId, null, seed) is { Animal: null, Loadout: not null } look && Worn.Of(look).Hat is { } hat) hatted.Add((rec, look, hat));
            }
            catch (Exception) { }
        }
    }
    var pair = hatted.GroupBy(h => h.Hat.StringId).FirstOrDefault(g => g.Select(x => x.Look).Distinct().Count() >= 2)?.Take(2).ToList();
    var other = pair is null ? default : hatted.FirstOrDefault(h => h.Hat.StringId != pair[0].Hat.StringId);
    Check(pair is not null && other.Look is not null, $"{hatted.Count} hatted looks; two wearing {pair?[0].Hat.Name}, one wearing {other.Hat?.Name}");
    if (pair is not null && other.Look is not null)
    {
        Options.Current = o = new Options { SwitchBy = SwitchBy.Kind };
        Choices.Replace([]);
        Person P(string name, CharacterAppearance look, bool player = true, bool selected = true) =>
            new(new CharacterId(name.GetHashCode() & 0xffff, 0), name, "rec", new Facts(player, true, false), player ? Choices.KeyOf(name, "rec") : null, selected, look);
        var a = P("A", pair[0].Look); var b2 = P("B", pair[1].Look, selected: false); var c = P("C", other.Look);
        var stranger = P("S", pair[1].Look, player: false, selected: false);
        Check(MaskOf(a).HasFlag(Hide.Headgear) && MaskOf(c).HasFlag(Hide.Headgear), "kind mode, nothing switched yet: the rule hides your people's hats");
        Console.WriteLine("     " + Switch.Apply(Switch.Gear.Headgear, [a], backToRule: false));
        Check(!MaskOf(a).HasFlag(Hide.Headgear) && !MaskOf(b2).HasFlag(Hide.Headgear) && MaskOf(c).HasFlag(Hide.Headgear),
            $"A's box: every {pair[0].Hat.Name} shown (A and B), C's {other.Hat.Name} still hidden");
        Check(Kinds.Count == 1 && Choices.Count == 0, "one kind kept, no person's own choice");
        Console.WriteLine("     " + Switch.Apply(Switch.Gear.Headgear, [c], backToRule: false));
        Check(!MaskOf(c).HasFlag(Hide.Headgear) && Kinds.Count == 2, $"C's box: {other.Hat.Name} shown too");
        Console.WriteLine("     " + Switch.Apply(Switch.Gear.Headgear, [a], backToRule: false));
        Check(MaskOf(a).HasFlag(Hide.Headgear) && MaskOf(b2).HasFlag(Hide.Headgear) && Rules.MaskFor(o, stranger.Facts, default, Kinds.Of(stranger.Worn, o)).HasFlag(Hide.Headgear),
            $"A's box again: {pair[0].Hat.Name} hidden on everyone, a stranger's included");
        Options.Current = o = o with { SwitchBy = SwitchBy.Person };
        Console.WriteLine("     " + Switch.Apply(Switch.Gear.Headgear, [b2], backToRule: false));
        Check(!MaskOf(b2).HasFlag(Hide.Headgear) && MaskOf(a).HasFlag(Hide.Headgear) && Choices.Count == 1, "person mode: B's own choice shows B's hat over its kind; A keeps the kind's");
        Console.WriteLine("     " + Switch.Apply(Switch.Gear.Headgear, [b2], backToRule: false));
        Check(MaskOf(b2).HasFlag(Hide.Headgear) && Choices.Count == 0, "B switched back: equal to its kind, so no own choice kept");
        Options.Current = o = o with { SwitchBy = SwitchBy.Kind };
        Console.WriteLine("     " + Switch.Apply(Switch.Gear.Headgear, [a, c], backToRule: true));
        Check(Kinds.Count == 0 && MaskOf(c).HasFlag(Hide.Headgear), "Shift in kind mode: both kinds back on the rule");
        var nohat = hatted.Select(h => h.Look).FirstOrDefault(l => l.Loadout!.Backpack is null);
        Check(Switch.Apply(Switch.Gear.Backpack, [P("N", nohat ?? pair[0].Look)], false).Contains("no backpack") || nohat is null, "kind mode, nobody wearing one: says so, changes nothing");
        Check(Kinds.Count == 0, "still no kinds");
        // The kinds file: written, read back, an unreadable one refused with a line.
        string file = Path.Combine(Path.GetTempPath(), $"hideheadgear-kinds-{Environment.ProcessId}.json");
        Kinds.File = file;
        var errors = new List<string>();
        Kinds.LogError = errors.Add;
        Kinds.Set(Switch.Gear.Headgear, [pair[0].Hat], true);
        Kinds.Set(Switch.Gear.Backpack, [other.Hat], false);
        Kinds.Clear();
        Check(Kinds.Load() == 2 && Kinds.Of(Worn.Of(pair[1].Look), o).Headgear == true && errors.Count == 0, $"kinds saved and read back ({File.ReadAllText(file).Length} bytes)");
        File.WriteAllText(file, "{ not json");
        Kinds.Clear();
        Check(Kinds.Load() == 0 && errors.Count == 1, $"an unreadable kinds file: no kinds, one line ({errors.FirstOrDefault()?[..Math.Min(60, errors[0].Length)]})");
        File.Delete(file);
        Kinds.File = null;
        Kinds.Clear();
    }
}
else if (command == "boxes")
{
    // Where the boxes go in the real character window (the install's layout, arranged as the game does, its slots sized in cells as the game sizes
    // them), at screen sizes from 4:3 to 32:9: each box free of every control but the window's containers.
    var install = GameInstall.Open(Environment.GetEnvironmentVariable("KENSHI_DIR") ?? @"E:\SteamLibrary\steamapps\common\Kenshi");
    string gui = Path.Combine(install.DataDirectory, "gui");
    var files = Directory.EnumerateFiles(gui, "*", SearchOption.AllDirectories).GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key!, g => g.First(), StringComparer.OrdinalIgnoreCase);
    string? Resolve(string name) => files.GetValueOrDefault(Path.GetFileName(name));
    var resources = Meitou.Data.Ui.MyGuiResources.Load("kenshi_init.xml", Resolve, "kenshi_fonts.xml");
    var layout = Meitou.Data.Ui.MyGuiTemplates.Expand(Meitou.Data.Ui.MyGuiReader.ReadLayout(Resolve("Kenshi_InventoryCharacterWindow.layout")!), resources);
    var sizes = new (string Section, int W, int H)[] { ("main", 8, 10), ("backpack_attach", 5, 4), ("back", 10, 2), ("hip", 7, 1), ("shirt", 4, 2),
        ("head", 4, 3), ("legs", 4, 5), ("boots", 4, 2), ("armour", 4, 6), ("belt", 2, 2) };
    var dump = new List<object>();
    foreach (var (w, h) in new[] { (1920, 1080), (1600, 900), (1280, 720), (2560, 1440), (3840, 2160), (1440, 1080), (1280, 1024), (2560, 1080), (3440, 1440), (5120, 1440) })
    {
        float scale = h / 1080f, cell = 25 * scale;
        var b = new Meitou.Data.Ui.UiBindings { TemplateScale = scale };
        var controls = Meitou.Data.Ui.MyGuiPresentation.Arrange(layout, w, h, b, resources.Layers).ToList();
        foreach (var (section, cw, ch) in sizes)
        {
            int i = controls.FindIndex(c => c.Name == section);
            if (i >= 0) controls[i] = controls[i] with { Bounds = controls[i].Bounds with { Width = cw * cell, Height = ch * cell } };
        }
        var head = Boxes.Place(controls, head: true);
        var bag = Boxes.Place(controls, head: false);
        string R(Meitou.Data.Ui.UiRect? r) => r is { } x ? $"{x.X:0},{x.Y:0} {x.Width:0}x{x.Height:0}" : "none";
        Check(head is not null && bag is not null, $"{w}x{h}: head box {R(head)}, backpack box {R(bag)}");
        dump.Add(new { width = w, height = h, head = R(head), bag = R(bag), controls = controls.Select(c => new { c.Name, c.Type, c.Caption, x = c.Bounds.X, y = c.Bounds.Y, w = c.Bounds.Width, h = c.Bounds.Height }) });
    }
    File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "boxes-dump.json"), System.Text.Json.JsonSerializer.Serialize(dump));
    Console.WriteLine($"wrote {Path.Combine(AppContext.BaseDirectory, "boxes-dump.json")}");
}
else
{
    Console.WriteLine("usage: HideHeadgearCheck hooks | looks [--mods] [--count n] | switch | boxes");
    return 2;
}

Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;
