// The two game layouts this source builds for (MeitouMods/_dual/README.md): Classic = the eleven-assembly game (0.16.1 nightlies, 0.17.0, 0.17.1),
// Modern = the four-assembly game from 0.17.2-nightly.20261109, where Meitou.Engine, Meitou.Ui... moved into MeitouClient.dll under new namespaces
// and some Meitou.Simulation types into sub-namespaces. The names that differ are settled here, so the rest of the source reads the same in both.
#if MEITOU_MODERN
global using Meitou.Game.Ui;                                    // classic: Meitou.Ui (Meitou.Ui.dll)
global using Meitou.Simulation.Population;                      // classic: PopulationData, IAppearanceSource in Meitou.Simulation
global using GameKey = Meitou.Game.Host.Input.Key;              // classic: Meitou.Engine.Input.Key (Meitou.Engine.dll)
#else
global using Meitou.Ui;
global using GameKey = Meitou.Engine.Input.Key;
#endif

namespace HideHeadgear;

/// <summary>Names of game members found by reflection, per layout (the build, for log lines).</summary>
static class Layout
{
#if MEITOU_MODERN
    internal const string Name = "Modern";
#else
    internal const string Name = "Classic";
#endif

    /// <summary>
    /// Kenshi's AttachSlot numbers (fcs_enums.def; Meitou.Data.Characters.AttachSlot): an ARMOUR's <c>slot</c>. Kept as numbers so the code does not
    /// depend on the enum's member names.
    /// </summary>
    internal const int HatSlot = 3, EyesSlot = 4, BodySlot = 5;
}
