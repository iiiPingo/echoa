using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Echoa
{
    // Critically-damped 1D spring (exact analytical step: unconditionally stable, preserves velocity on retarget).
    struct SpringFloat
    {
        public float Value;
        public float Velocity;
        public float Target;
        public float Omega;

        public SpringFloat(float initial, float omega = 30f)
        {
            Value = initial;
            Target = initial;
            Velocity = 0f;
            Omega = omega > 1f ? omega : 30f;
        }

        public bool IsSettled =>
            Math.Abs(Target - Value) <= 0.001f && Math.Abs(Velocity) <= 0.015f;

        public void Retarget(float target, float omega = 0f)
        {
            if (omega > 1f) Omega = omega;
            Target = target;
        }

        public void Snap(float value)
        {
            Value = value;
            Target = value;
            Velocity = 0f;
        }

        // Advances by dt seconds (clamped for frame-hitch safety). Returns true while still moving.
        public bool Step(float dt)
        {
            if (dt <= 0f) return !IsSettled;
            if (dt > 0.05f) dt = 0.05f;
            float w = Omega > 1f ? Omega : 30f;
            float x0 = Value - Target;
            float v0 = Velocity;
            float exp = (float)Math.Exp(-w * dt);
            float c1 = v0 + w * x0;
            Value = Target + (x0 + c1 * dt) * exp;
            Velocity = (v0 - w * c1 * dt) * exp;
            if (IsSettled)
            {
                Value = Target;
                Velocity = 0f;
                return false;
            }
            return true;
        }
    }

    // Central animation coordinator, one step for each picture of the screen. Strictly 0% CPU and 0 active timers when idle or hidden.
    static class Motion
    {
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint uPeriod);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint uPeriod);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref bool pvParam, uint fWinIni);
        const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

        sealed class Slot
        {
            public WeakReference Owner;
            public string Key;
            public bool IsSpring;
            public SpringFloat Spring;
            public float From, Value, Target, Elapsed, Duration;
            public bool Active;

            public Control Control => Owner?.Target as Control;
        }

        static readonly Dictionary<string, Slot> slots = new Dictionary<string, Slot>(StringComparer.Ordinal);
        static readonly List<Slot> active = new List<Slot>();
        static readonly HashSet<Control> dirty = new HashSet<Control>();
        static readonly FrameTimer timer;
        static readonly Stopwatch clock = new Stopwatch();
        static long lastTicks;
        static bool smoothUi = true;
        static bool sysAnimCached = true;
        static int sysAnimTick;
        static bool highRes;
        static int externalHighRes;

        internal static bool? SystemAnimationsOverrideForTest { get; set; }
        internal static int BeginPeriodCountForTest { get; private set; }
        internal static int EndPeriodCountForTest { get; private set; }
        internal static int ActiveCountForTest => active.Count + externalHighRes;
        internal static bool TimerRunningForTest => timer.Enabled;
        internal static bool HighResActiveForTest => highRes;

        static Motion()
        {
            RefreshSystemAnimationFlag();
            timer = new FrameTimer();
            timer.Tick += (o, e) => Tick();
            try
            {
                SystemEvents.UserPreferenceChanged += (o, e) => RefreshSystemAnimationFlag();
                Application.ApplicationExit += (o, e) => Shutdown();
            }
            catch { }
        }

        public static bool SmoothUi => smoothUi;

        public static bool SystemAnimationsEnabled
        {
            get
            {
                if (SystemAnimationsOverrideForTest.HasValue) return SystemAnimationsOverrideForTest.Value;
                int now = Environment.TickCount;
                if (unchecked(now - sysAnimTick) > 2500) RefreshSystemAnimationFlag();
                return sysAnimCached;
            }
        }

        public static bool Enabled => smoothUi && SystemAnimationsEnabled;

        public static void RefreshSystemAnimationFlag()
        {
            sysAnimTick = Environment.TickCount;
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) { sysAnimCached = true; return; }
            try
            {
                bool on = true;
                if (SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, ref on, 0)) sysAnimCached = on;
            }
            catch { sysAnimCached = true; }
            if (!Enabled && (active.Count > 0 || timer.Enabled || highRes)) FlushAll();
        }

        public static void SetSmoothUi(bool enabled)
        {
            smoothUi = enabled;
            if (!Enabled) FlushAll();
        }

        // Quintic ease-out: 1 - (1 - t)^5
        public static float QuintOut(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            float u = 1f - t;
            return 1f - u * u * u * u * u;
        }

        public static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

        static string KeyOf(Control owner, string key) =>
            (owner == null ? "0" : owner.GetHashCode().ToString("X")) + ":" + key;

        static bool CanAnimate(Control owner)
        {
            if (!Enabled || owner == null || owner.IsDisposed || !owner.IsHandleCreated || !owner.Visible)
                return false;
            var f = owner as Form ?? owner.FindForm();
            if (f != null && (f.IsDisposed || !f.Visible || f.WindowState == FormWindowState.Minimized))
                return false;
            return true;
        }

        // Safe to call from OnPaint: initializes to target on first read; retargets smoothly without resetting identical targets.
        public static float Spring(Control owner, string key, float target, float omega = 30f)
        {
            float dummy;
            return Spring(owner, key, target, omega, out dummy);
        }

        public static float Spring(Control owner, string key, float target, float omega, out float velocity)
        {
            if (Glaze.On) { float at = Glaze.Spring(owner, key, target, omega); velocity = Glaze.Vel(owner, key); return at; }
            string fullKey = KeyOf(owner, key);
            if (!slots.TryGetValue(fullKey, out var s) || s.Control != owner)
            {
                if (slots.Count > 1024) PruneDeadSlots();
                s = new Slot
                {
                    Owner = owner != null ? new WeakReference(owner) : null,
                    Key = fullKey,
                    IsSpring = true,
                    Spring = new SpringFloat(target, omega),
                    Value = target,
                    Target = target
                };
                slots[fullKey] = s;
                velocity = 0f;
                return target;
            }
            s.IsSpring = true;
            if (!CanAnimate(owner))
            {
                s.Spring.Snap(target);
                s.Value = s.Target = target;
                if (s.Active) Deactivate(s);
                velocity = 0f;
                return target;
            }
            if (Math.Abs(s.Spring.Target - target) > 0.0002f)
            {
                s.Spring.Retarget(target, omega);
                s.Target = target;
                Activate(s);
            }
            else if (omega > 1f) s.Spring.Omega = omega;
            velocity = s.Spring.Velocity;
            return s.Spring.Value;
        }

        // Quintic ease-out tween, safe to call from OnPaint.
        public static float Tween(Control owner, string key, float target, float durationMs)
        {
            if (Glaze.On) return Glaze.Tween(owner, key, target, durationMs);
            string fullKey = KeyOf(owner, key);
            float dur = Math.Max(0.015f, durationMs / 1000f);
            if (!slots.TryGetValue(fullKey, out var s) || s.Control != owner)
            {
                if (slots.Count > 1024) PruneDeadSlots();
                s = new Slot
                {
                    Owner = owner != null ? new WeakReference(owner) : null,
                    Key = fullKey,
                    IsSpring = false,
                    From = target,
                    Value = target,
                    Target = target,
                    Duration = dur,
                    Elapsed = dur
                };
                slots[fullKey] = s;
                return target;
            }
            s.IsSpring = false;
            if (!CanAnimate(owner) || durationMs <= 0.5f)
            {
                s.From = s.Value = s.Target = target;
                s.Duration = dur;
                s.Elapsed = dur;
                if (s.Active) Deactivate(s);
                return target;
            }
            if (Math.Abs(s.Target - target) > 0.0002f)
            {
                s.From = s.Value;
                s.Target = target;
                s.Duration = dur;
                s.Elapsed = 0f;
                Activate(s);
            }
            return s.Value;
        }

        // Resets a named one-shot entrance tween from `from` -> `to` over `durationMs` and returns its initial value.
        public static float StartTween(Control owner, string key, float from, float to, float durationMs)
        {
            string fullKey = KeyOf(owner, key);
            float dur = Math.Max(0.015f, durationMs / 1000f);
            if (!slots.TryGetValue(fullKey, out var s) || s.Control != owner)
            {
                s = new Slot { Owner = owner != null ? new WeakReference(owner) : null, Key = fullKey };
                slots[fullKey] = s;
            }
            s.IsSpring = false;
            if (!CanAnimate(owner) || durationMs <= 0.5f || Math.Abs(to - from) <= 0.0002f)
            {
                s.From = s.Value = s.Target = to;
                s.Duration = dur;
                s.Elapsed = dur;
                if (s.Active) Deactivate(s);
                return to;
            }
            s.From = from;
            s.Value = from;
            s.Target = to;
            s.Duration = dur;
            s.Elapsed = 0f;
            Activate(s);
            return from;
        }

        public static bool IsSlotActive(Control owner, string key) =>
            slots.TryGetValue(KeyOf(owner, key), out var s) && s.Active;

        // Paired external high-res lease for custom form-level animations (e.g. flyout slide/fold/sidebar).
        public static void BeginExternalAnimation()
        {
            if (!Enabled) return;
            externalHighRes++;
            SyncHighRes();
        }

        public static void EndExternalAnimation()
        {
            if (externalHighRes > 0) externalHighRes--;
            SyncHighRes();
        }

        static void Activate(Slot s)
        {
            if (!s.Active)
            {
                s.Active = true;
                active.Add(s);
            }
            EnsureTimerRunning();
        }

        static void Deactivate(Slot s)
        {
            if (!s.Active) return;
            s.Active = false;
            active.Remove(s);
            if (active.Count == 0 && timer.Enabled) timer.Stop();
            SyncHighRes();
        }

        static void EnsureTimerRunning()
        {
            if (active.Count == 0 || !Enabled) return;
            SyncHighRes();
            if (!clock.IsRunning) clock.Start();
            if (!timer.Enabled)
            {
                lastTicks = clock.ElapsedTicks;
                timer.Start();
            }
        }

        static void SyncHighRes()
        {
            bool want = Enabled && (active.Count > 0 || externalHighRes > 0);
            if (want && !highRes)
            {
                highRes = true;
                BeginPeriodCountForTest++;
                try { if (Environment.OSVersion.Platform == PlatformID.Win32NT) timeBeginPeriod(1); } catch { }
            }
            else if (!want && highRes)
            {
                highRes = false;
                EndPeriodCountForTest++;
                try { if (Environment.OSVersion.Platform == PlatformID.Win32NT) timeEndPeriod(1); } catch { }
            }
        }

        static void Tick()
        {
            try
            {
                if (!Enabled || active.Count == 0)
                {
                    FlushAll();
                    return;
                }
                long now = clock.ElapsedTicks;
                float dt = (float)((now - lastTicks) / (double)Stopwatch.Frequency);
                lastTicks = now;
                if (dt <= 0f) dt = 0.008f;
                if (dt > 0.05f) dt = 0.05f;
                StepActive(dt);
            }
            catch (Exception ex)
            {
                FlushAll();
                Log.Crash(ex);
            }
        }

        internal static void StepForTest(float dt) => StepActive(dt);

        static void StepActive(float dt)
        {
            dirty.Clear();
            for (int i = active.Count - 1; i >= 0; i--)
            {
                var s = active[i];
                var c = s.Control;
                if (c == null || !CanAnimate(c))
                {
                    SnapSlot(s);
                    s.Active = false;
                    active.RemoveAt(i);
                    continue;
                }
                bool keep;
                if (s.IsSpring)
                {
                    keep = s.Spring.Step(dt);
                    s.Value = s.Spring.Value;
                }
                else
                {
                    s.Elapsed += dt;
                    float t = s.Duration <= 0.0001f ? 1f : Clamp01(s.Elapsed / s.Duration);
                    float e = QuintOut(t);
                    s.Value = s.From + (s.Target - s.From) * e;
                    keep = t < 1f;
                    if (!keep) s.Value = s.Target;
                }
                dirty.Add(c);
                if (!keep)
                {
                    s.Active = false;
                    active.RemoveAt(i);
                }
            }
            foreach (var c in dirty)
            {
                try { if (!c.IsDisposed && c.Visible) c.Invalidate(); } catch { }
            }
            dirty.Clear();
            if (active.Count == 0 && timer.Enabled) timer.Stop();
            SyncHighRes();
        }

        static void SnapSlot(Slot s)
        {
            if (s.IsSpring)
            {
                s.Spring.Snap(s.Target);
                s.Value = s.Target;
            }
            else
            {
                s.From = s.Value = s.Target;
                s.Elapsed = s.Duration;
            }
        }

        // Snaps and stops all animations belonging to `window` or any control inside it.
        public static void StopForWindow(Control window)
        {
            if (window == null) return;
            for (int i = active.Count - 1; i >= 0; i--)
            {
                var s = active[i];
                var c = s.Control;
                if (c == null || c == window || c.FindForm() == window || window.Contains(c))
                {
                    SnapSlot(s);
                    s.Active = false;
                    active.RemoveAt(i);
                }
            }
            if (active.Count == 0 && timer.Enabled) timer.Stop();
            SyncHighRes();
        }

        public static void FlushAll()
        {
            for (int i = active.Count - 1; i >= 0; i--)
            {
                var s = active[i];
                SnapSlot(s);
                s.Active = false;
                var c = s.Control;
                if (c != null && !c.IsDisposed && c.Visible)
                {
                    try { c.Invalidate(); } catch { }
                }
            }
            active.Clear();
            externalHighRes = 0;
            if (timer.Enabled) timer.Stop();
            SyncHighRes();
        }

        public static void Shutdown()
        {
            FlushAll();
            slots.Clear();
        }

        static void PruneDeadSlots()
        {
            var dead = new List<string>();
            foreach (var kv in slots)
                if (kv.Value.Control == null && !kv.Value.Active)
                    dead.Add(kv.Key);
            foreach (var k in dead) slots.Remove(k);
        }
    }
}
