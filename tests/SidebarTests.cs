using System;
using System.IO;
using System.Linq;

namespace Echoa
{
    // 1.9.0: Tonic's collapsible sidebar
    static partial class Tests
    {
        static void RunSidebar()
        {
            T("sidebar: width eases out over 180 ms and never overshoots", SidebarEasing);
            T("sidebar: folded state is saved and read back", SidebarSetting);
            UI("sidebar: starts folded when saved folded, with no slide", SidebarStartsFolded);
            UI("sidebar: the logo folds it, the page follows, the state is saved", SidebarToggle);
            T("sidebar: names never spill past the sidebar while it slides", SidebarLabelsClipped);
        }

        static void SidebarEasing()
        {
            Check(MainWindow.ComputeSidebarWidth(168, 52, 0) == 168, "start");
            Check(MainWindow.ComputeSidebarWidth(168, 52, 180) == 52, "end");
            Check(MainWindow.ComputeSidebarWidth(168, 52, 1000) == 52, "after the end");
            Check(MainWindow.ComputeSidebarWidth(168, 52, -5) == 168, "before the start");
            Check(MainWindow.ComputeSidebarWidth(52, 168, 90) == 52 + (int)Math.Round(116 * (1 - Math.Pow(0.5, 3))), "half way is 7/8 there (ease-out cubic)");
            int last = 52;
            for (int t = 0; t <= 200; t += 8)
            {
                int w = MainWindow.ComputeSidebarWidth(52, 168, t);
                Check(w >= last && w >= 52 && w <= 168, "monotonic and inside at " + t);
                last = w;
            }
            Check(MainWindow.ComputeSidebarWidth(52, 168, 10, 0) == 168, "zero duration jumps");
        }

        static void SidebarSetting()
        {
            Check(!Settings.Parse(new[] { "volumememory=1" }).SidebarCollapsed, "open by default");
            Check(Settings.Parse(new[] { "sidebarcollapsed=1" }).SidebarCollapsed, "read");
            Check(new Settings { SidebarCollapsed = true }.Serialize().Contains("sidebarcollapsed=1"), "written");
            string f = TempFile();
            try
            {
                var s = new Settings { SidebarCollapsed = true };
                s.SaveTo(f);
                Check(Settings.LoadFile(f, out _).SidebarCollapsed, "save and load");
                s.SidebarCollapsed = false;
                s.SaveTo(f);
                Check(!Settings.LoadFile(f, out _).SidebarCollapsed, "save and load open");
            }
            finally { Clean(f); }
        }

        static void SidebarStartsFolded()
        {
            var h = Host();
            h.S.SidebarCollapsed = true;
            var w = Window(h, "Inputs", null);
            try
            {
                Check(w.SidebarCollapsed && !w.SidebarAnimating, "folded, not sliding");
                float s; using (var dg = w.CreateGraphics()) s = dg.DpiX / 96f;
                Check(Math.Abs(w.NavWidthForTest - 52 * s) <= 1, "52 px nav, got " + w.NavWidthForTest);
                Check(w.PageBoundsForTest(0).X == w.NavWidthForTest + (int)Math.Round(28 * s), "page starts next to the folded nav");
            }
            finally { w.Dispose(); }
        }

        static void SidebarLabelsClipped()
        {
            var h = Host();
            var w = Window(h, "Inputs", null);
            try
            {
                float s; using (var dg = w.CreateGraphics()) s = dg.DpiX / 96f;
                foreach (int navW in new[] { 70, 90, 110, 140 })
                {
                    int nw = (int)Math.Round(navW * s);
                    w.SetNavWidthForTest(nw);
                    using (var b = new System.Drawing.Bitmap(w.ClientSize.Width, w.ClientSize.Height))
                    {
                        using (var g = System.Drawing.Graphics.FromImage(b))
                            C(w, "OnPaint", new System.Windows.Forms.PaintEventArgs(g, new System.Drawing.Rectangle(0, 0, b.Width, b.Height)));
                        // 2.0: past the sidebar there must be nothing but the page's own gradient
                        using (var bare = new System.Drawing.Bitmap(b.Width, b.Height))
                        {
                            using (var g = System.Drawing.Graphics.FromImage(bare))
                                Theme.DrawCanvas(g, bare.Size, new System.Drawing.Rectangle(0, 0, bare.Width, bare.Height), System.Drawing.Point.Empty);
                            for (int x = nw + 1; x < nw + (int)(20 * s); x++)
                                for (int y = (int)(60 * s); y < (int)(300 * s); y++)
                                    Check(b.GetPixel(x, y).ToArgb() == bare.GetPixel(x, y).ToArgb(), "text past a " + navW + " px sidebar at " + x + "," + y);
                        }
                    }
                }
            }
            finally { w.Dispose(); }
        }

        static void SidebarToggle()
        {
            var h = Host();
            var w = Window(h, "Inputs", null);
            try
            {
                int open = w.NavWidthForTest, x0 = w.PageBoundsForTest(0).X;
                w.ToggleSidebarForTest();
                Check(h.S.SidebarCollapsed && h.Saves > 0, "folded state saved");
                Check(w.SidebarAnimating, "slides");
                System.Threading.Thread.Sleep(90);
                w.StepSidebarForTest();
                int mid = w.NavWidthForTest;
                Check(mid < open && mid > 0, "moving: " + mid);
                Check(w.PageBoundsForTest(0).X < x0, "the page moves with it");
                System.Threading.Thread.Sleep(120);
                w.StepSidebarForTest();
                Check(!w.SidebarAnimating && w.NavWidthForTest < mid, "finished");
                int folded = w.NavWidthForTest;
                for (int i = 1; i < 5; i++) Check(w.PageBoundsForTest(i).X == w.PageBoundsForTest(0).X, "every page laid out again at the end");
                w.ToggleSidebarForTest();
                System.Threading.Thread.Sleep(200);
                w.StepSidebarForTest();
                Check(!h.S.SidebarCollapsed && w.NavWidthForTest == open && w.PageBoundsForTest(0).X == x0, "opens back to where it was");
            }
            finally { w.Dispose(); }
        }
    }
}
