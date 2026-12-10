using System.Numerics;

namespace HideHeadgear;

/// <summary>
/// The note: a short line at the top of the screen for a few seconds after a key or an inventory box showed or hid gear ("Headgear shown: Mu"),
/// when "Say what changed" is on. (The boxes themselves are drawn by the inventory window, <see cref="Boxes"/>; nothing is put on the HUD.)
/// Sizes follow the screen height (styles are registered per size step: a style's text scale is fixed).
/// </summary>
sealed class HideHeadgearUi : IUiExtension
{
    public string Id => "HideHeadgear";

    internal static readonly Vector4 Bone = new(0.871f, 0.845f, 0.810f, 1);
    internal const long NoteMs = 3000;

    public void Register(UiRegistration r) => new Parts(r).Install();

    sealed class Parts(UiRegistration r)
    {
        readonly Dictionary<int, string> styles = [];

        public void Install() => r.Contribute(UiSlots.Overlay, Note, order: 100);

        string StyleFor(float scale)
        {
            int step = Math.Clamp((int)MathF.Round(scale * 4), 2, 12);
            if (styles.TryGetValue(step, out var s)) return s;
            s = r.RegisterStyle($"note{step}", new UiStyle { Text = Bone, TextAlign = "Center VCenter", FontName = "Kenshi_StandardFont_Medium",
                TextScale = step / 4f, Background = new Vector4(0.06f, 0.05f, 0.04f, 0.72f) });
            styles[step] = s;
            return s;
        }

        UiNode Note(UiFrameContext ctx)
        {
            string? line = Options.Current.Notes ? Switch.Note : null;
            bool shown = line is not null && Environment.TickCount64 - Interlocked.Read(ref Switch.NoteAt) < NoteMs;
            var root = new UiNode(r.Key("note-root")) { Visible = shown, Pickable = false };
            if (!shown) return root;
            float k = ctx.Viewport.Height / 1080f;
            float width = MathF.Min(ctx.Viewport.Width * 0.6f, MathF.Round((line!.Length * 11 + 40) * k));
            root.Children.Add(new UiNode(r.Key("note"), UiNodeKind.Label)
            {
                Style = StyleFor(k), Text = line, Pickable = false,
                Placement = new UiPlacement(width, MathF.Round(34 * k), new UiLength(-width / 2, 0.5f), new UiLength(0, 0.13f)),
            });
            return root;
        }
    }
}
