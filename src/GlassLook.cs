using System;

namespace Echoa
{
    enum GlassLight { Lens, Accent }

    // How the glass looks: the choices in Settings > Glass, the same as Refill's. Off draws the same shapes and motion in solid
    // colours.
    static class Glass
    {
        static float clear = .62f;
        static bool windowsSolid;
        public static bool Active { get; private set; } = true;
        public static bool Reduce { get; private set; }            // "Reduce transparency"
        public static bool KeepAccent { get; private set; } = true;    // off: buttons, switches and sliders are off-white
        public static bool Calm { get; private set; }              // things slide into place without bouncing
        public static GlassLight Light { get; private set; }       // what follows the mouse
        public static bool Solid => Reduce || windowsSolid;
        public static float Clarity => Solid ? Math.Min(.12f, clear) : clear;       // 0 frosted .. 1 clear
        public static bool Mono => Active && !KeepAccent;

        /// <summary>All of it at once. True when the colours of the controls are other ones now.</summary>
        public static bool Set(bool on, float clarity, bool reduce, bool accent, GlassLight light, bool calm)
        {
            clarity = Math.Max(0, Math.Min(1, clarity));
            if (on == Active && clarity == clear && reduce == Reduce && accent == KeepAccent && light == Light && calm == Calm) return false;
            bool mono = Mono;
            Active = on; clear = clarity; Reduce = reduce; KeepAccent = accent; Light = light; Calm = calm;
            if (mono != Mono) Theme.FreshAccent();
            Changed?.Invoke();
            return mono != Mono;
        }
        public static GlassLight ParseLight(string s) => s == "accent" ? GlassLight.Accent : GlassLight.Lens;

        /// <summary>The colour of the light under the mouse and how strong it is: the picked accent at its brightest, so even a
        /// very dark one shows. A bright colour gets a little less.</summary>
        internal static (float R, float G, float B) LightColor(out float strength)
        {
            strength = 1;
            var c = Theme.Picked; float top = Math.Max(c.R, Math.Max(c.G, c.B));
            if (Light != GlassLight.Accent || top < 1) return (1, 1, 1);
            float x = c.R / top, y = c.G / top, z = c.B / top;
            strength = 2.1f - 1.25f * (x * .299f + y * .587f + z * .114f);
            return (x, y, z);
        }
        public static event Action Changed;

        /// <summary>Windows' "Transparency effects" switched off, now or later. Asked when Windows says a setting changed.</summary>
        public static void FollowWindows(Action<Action> onWindowThread)
        {
            SetSolid(WindowsIsSolid());
            try { Microsoft.Win32.SystemEvents.UserPreferenceChanged += (o, e) => onWindowThread(() => SetSolid(WindowsIsSolid())); } catch (Exception ex) { Log.Crash(ex); }
        }
        static bool WindowsIsSolid()
        {
            try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) return IsOff(k?.GetValue("EnableTransparency")); }
            catch { return false; }
        }
        internal static bool IsOff(object value) => value is int v && v == 0;

        public static void SetSolid(bool on)
        {
            if (on == windowsSolid) return;
            windowsSolid = on;
            Changed?.Invoke();
        }
    }
}
