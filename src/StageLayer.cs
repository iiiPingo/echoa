using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Echoa
{
    // One frame as lists: what a layer of the stage shows, in pixels of the stage. Glass first, then drawings, then lenses.

    struct StagePane { public RectangleF At; public float Radius, Alpha, Calm; }        // Calm: how much of its bright edge it gives up

    // Fill 0 is clear glass, 1 is solid in the shade (0 black, 1 white). Words: it lies over text and leaves the letters whole.
    // Light: the accent light instead of a lens; Fill and Shade are then the mouse's place
    struct StageDrop { public RectangleF At; public float Radius, Alpha, Fill, Shade, Zoom, Bend, Calm; public bool Light, Words; }

    // Of: a picture, or none for a plain shape in the tint. Line: only an edge this wide. Under: it lies below the layer's glass
    struct StageSprite { public StagePicture Of; public Color Tint; public RectangleF At, Clip; public float Alpha, ClipRadius, Line; public bool Under; }

    // drawn once by the processor, then only copied, moved and tinted by the graphics card
    sealed class StagePicture : IDisposable
    {
        Bitmap canvas;
        GlassTex tex;
        GlassGpu on;
        bool old;
        public Size Size => canvas?.Size ?? Size.Empty;

        public void Paint(Size size, Action<Graphics> paint)
        {
            var b = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height), PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                paint(g);
            }
            Show(b);
        }
        /// <summary>This picture from now on; it is disposed here.</summary>
        public void Show(Bitmap b) { canvas?.Dispose(); canvas = b; old = true; }

        internal GlassTex For(GlassGpu g)
        {
            if (canvas == null) return null;
            bool fits = tex != null && on == g && new Size(tex.W, tex.H) == canvas.Size;
            if (fits && !old) return tex;
            if (!fits)
            {
                tex?.Dispose(); tex = null;
                tex = g.Make(canvas.Width, canvas.Height, false); on = g;
            }
            old = true;             // until it is really there
            g.Upload(tex, Point.Empty, canvas);
            old = false;
            return tex;
        }
        public void Dispose() { tex?.Dispose(); tex = null; canvas?.Dispose(); canvas = null; }
    }

    sealed class StageLayer
    {
        public readonly List<StagePane> Panes = new List<StagePane>();
        public readonly List<StageSprite> Sprites = new List<StageSprite>();
        public readonly List<StageDrop> Drops = new List<StageDrop>();
        public readonly int Z;
        public float Scale, Clarity, Solid;
        public bool Plain;                                  // drawn without glass, in one solid colour
        // its ends, for a page that scrolls: gone above FadeFrom, whole from FadeTo to FootFrom, gone below FootTo
        public float FadeFrom, FadeTo, FootFrom, FootTo;
        /// <summary>Its panels are black glass with a thin edge (OLED).</summary>
        public bool Black;
        internal long Turn;
        internal Rectangle Area;

        public StageLayer(int z) { Z = z; }

        internal void Begin(long turn, float scale)
        {
            Turn = turn; Scale = scale;
            Panes.Clear(); Sprites.Clear(); Drops.Clear();
            FadeFrom = FadeTo = FootFrom = FootTo = 0; Black = false;
            Clarity = Glass.Clarity; Plain = !Glass.Active;
            Solid = Plain ? 1 : Glass.Solid ? .6f : 0;
        }

        static bool Seen(RectangleF r, float alpha) => alpha > .01f && r.Width > 1 && r.Height > 1;

        public void Pane(RectangleF r, float radius, float alpha = 1, float calm = GlassKind.PanelCalm)
        {
            if (Seen(r, alpha)) Panes.Add(new StagePane { At = r, Radius = radius, Alpha = alpha, Calm = calm });
        }

        /// <summary>under: a knob on the same row lies on it and stays whole.</summary>
        public void Lens(RectangleF r, float radius, float alpha, float fill = 0, float shade = 1, float zoom = 1, float bend = 1, float calm = 0, bool words = false, bool under = false)
        {
            Put(new StageDrop { At = r, Radius = radius, Alpha = alpha, Words = words, Calm = calm, Bend = bend, Zoom = zoom, Shade = shade, Fill = fill }, under);
        }

        void Put(StageDrop d, bool first) { if (Seen(d.At, d.Alpha)) Drops.Insert(first ? 0 : Drops.Count, d); }

        /// <summary>The accent light on the thing at r, below every lens of the layer.</summary>
        public void Light(RectangleF r, float radius, PointF mouse, float alpha)
        {
            Put(new StageDrop { Light = true, At = r, Radius = radius, Alpha = alpha, Fill = mouse.X, Shade = mouse.Y }, true);
        }
    }
}
