using System.Drawing;
using System.Linq;

namespace Echoa
{
    static partial class Tests
    {
        // Windows keeps a silent session on every output an app ever played on
        static void OneRowPerApp()
        {
            Snapshot Make(params (string dev, bool active, string routed)[] on)
            {
                var s = new Snapshot { DefaultId = "head" };
                foreach (var id in new[] { "screen", "head", "spk" })
                {
                    var d = new DevSnap { Id = id };
                    d.Apps.Add(new AppSnap { Key = "system", System = true });
                    foreach (var o in on) if (o.dev == id) d.Apps.Add(new AppSnap { Key = "web", Active = o.active, OutputId = o.routed });
                    s.Devices.Add(d);
                }
                return s;
            }
            string On(Snapshot s, string heading = null)
            {
                AppRows.OneEach(s, k => heading);
                Check(s.Devices.All(d => d.Apps.Count(a => a.System) == 1), "system sounds stay on every output");
                return string.Join(",", s.Devices.Where(d => d.Apps.Any(a => a.Key == "web")).Select(d => d.Id));
            }
            void Is(string got, string want, string what) => Check(got == want, what + ": " + got);
            Is(On(Make(("screen", false, null), ("head", true, null))), "head", "moved back, the old one is silent");
            Is(On(Make(("screen", true, null), ("head", true, null))), "screen,head", "plays on both");
            Is(On(Make(("screen", false, "screen"), ("head", false, "screen"))), "screen", "paused, was moved to the screen");
            Is(On(Make(("screen", false, null), ("head", false, null))), "head", "paused, follows the current output");
            Is(On(Make(("screen", false, null), ("spk", false, null))), "screen", "paused, never on the current one");
            Is(On(Make(("head", true, null)), "spk"), "spk", "just dropped on the speakers");
            Is(On(Make(("head", true, null)), "gone"), "head", "the target was unplugged");
            var t = Make(("head", true, null)); On(t, "spk");
            Check(t.Devices[2].Apps.Single(a => a.Key == "web").Active, "it still counts as playing on its way");
        }

        static void ChipEasyToHit()
        {
            foreach (int dpi in new[] { 96, 144 })
                AtDpi(dpi, (p, h) =>
                {
                    var r = RowOf(p, "d|g50");
                    var hit = RectOf(r, "ChipHit"); var row = RectOf(r, "R"); var mute = RectOf(r, "Mute");
                    float k = dpi / 96f;
                    Check(hit.Width >= (int)(90 * k) - 1 && hit.Height == row.Height, "too small " + hit);
                    var at = new object[] { new Point(hit.Right - 2, hit.Bottom - 2), null };
                    Check((string)C(p, "HitKey", at) == "d|g50#chip", "the corner is part of it");
                    at = new object[] { new Point((int)(56 * k), row.Y + (int)(14 * k)), null };
                    Check((string)C(p, "HitKey", at) == "d|g50#row", "the name still switches");
                    at = new object[] { new Point(mute.X + mute.Width / 2 - (int)(14 * k), mute.Y + mute.Height / 2 - (int)(14 * k)), null };
                    Check((string)C(p, "HitKey", at) == "d|g50#mute", "mute is 32 wide");
                });
        }
    }
}
