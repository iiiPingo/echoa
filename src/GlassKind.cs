using System;
using System.Drawing;

namespace Echoa
{
    // The one place where the numbers of the glass live, at 100 %. There are three kinds and nothing else:
    //   Panel    what floats: bars, side panel, menus, hints    -> Glaze.Panel
    //   Control  what is pressed: buttons, fields, tracks       -> Glaze.Control, Glaze.Button
    //   Lens     what is under the mouse, travels or is held    -> Glaze.Hot, Glaze.Chosen, Glaze.Segments, Glaze.Slider
    // A page never has a rim, a fill or a bend of its own. The rim itself is rim() in Stage.cs, the same one for panel and lens.
    static class GlassKind
    {
        // ------------------------------------------------------------ panel
        public const float PanelCalm = .62f;            // how much quieter its rim is than a lens'
        const float PanelClear = .46f, PanelSolid = .08f;
        /// <summary>over: it opens over anything (menus, hints). The clearer the glass, the more of the page's own colour lies in
        /// it, so nothing shines through its words.</summary>
        public static void Panel(StageLayer l, bool over = false)
        {
            l.Black = !over && Theme.Black;     // what opens over something stays grey, or it could not be told from the page
            if (l.Plain) return;
            if (over) l.Solid = Math.Max(l.Solid, MenuShade(l.Clarity));
            l.Clarity = Math.Min(l.Clarity, PanelClear);
            l.Solid = Math.Max(l.Solid, Theme.IsLight ? .3f : PanelSolid);
        }
        public static float MenuShade(float clarity) => .82f * Math.Max(0, Math.Min(1, clarity));      // Refill's

        /// <summary>What a held knob loses of its white; nothing when glass is off.</summary>
        public static float Clears => Glass.Active ? .94f : 0;

        // ------------------------------------------------------------ control: one flat fill, never an edge. It doesn't follow the clarity
        public static float Rest => Theme.IsLight ? .07f : .085f;
        public static float Chosen => Theme.IsLight ? .10f : .13f;
        public const float Hover = .03f;                // more of it under the mouse
        public static Color Wash(float a) => Color.FromArgb((int)(255 * Math.Max(0, Math.Min(1, a)) + .5f), Theme.Wash);
        public static Color Card => Theme.IsLight ? Color.FromArgb(178, 255, 255, 255) : Wash(Theme.Bg.R < 5 ? .075f : .06f);     // what controls lie on
        public static Color Edge => Wash(.085f);                                                                                 // round a card that is as black as the page
        public static Color Hairline => Wash(Theme.IsLight ? .12f : .133f);                                                      // between groups of a menu

        // ------------------------------------------------------------ lens
        public const float Bend = .45f;                 // over words: none skipped, none twice
        public const float Settled = .10f;              // the chosen one at rest: a little fuller than on its way, and it keeps its rim
        public const float LensFill = .03f;             // a breath of white, so it is seen over an empty page too
        public const float Room = 2;                    // round the thing it lies on, the same on every side
        public static float Zoom(float width, float u) => 1 + Math.Min(.04f, 4 * u / Math.Max(1, width));

        // ------------------------------------------------------------ sliders: at rest, under the mouse, in the hand
        public static readonly SizeF[] Knob = { new SizeF(15, 15), new SizeF(27, 20), new SizeF(39, 26) };
        public static readonly SizeF[] SmallKnob = { new SizeF(12, 12), new SizeF(22, 16), new SizeF(32, 22) };
        public static readonly float[] Track = { 4, 6, 8 }, SmallTrack = { 4, 5, 7 };
        public const float Milky = .2f;                 // how much of the way to clear the knob is under the mouse
    }
}
