using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace BabushkaMenu
{
    // Tiny UI sounds, synthesized at startup (no files): soft glassy taps and airy swells.
    // Build with your own SfxData.cs to use custom samples instead (see BUILDING.md).
    public static class Sfx
    {
        public enum Kind { Tab, On, Off, Click, Open, Close }
        public static bool Enabled = true;
        public static float Volume = 0.55f;

        const int Rate = 48000;
        static AudioSource src;
        static AudioClip[] clips;
        static GameObject host;

#if CUSTOM_SOUNDS
        // Your own samples (SfxData.cs, not in the repo): pitch nudges so on/off and open/close differ.
        //                                    Tab    On     Off    Click  Open   Close
        static readonly float[] Pitch = {      1.00f, 1.07f, 0.93f, 0.97f, 1.00f, 0.94f };
        static readonly float[] Gain =  {      0.75f, 0.70f, 0.70f, 0.60f, 1.00f, 0.90f };
#else
        static readonly float[] Pitch = {      1f, 1f, 1f, 1f, 1f, 1f };
        static readonly float[] Gain =  {      1f, 1f, 1f, 1f, 1f, 1f };
#endif

        public static void Play(Kind k)
        {
            if (!Enabled || Volume <= 0.001f) return;
            try
            {
                Ensure();
                if (src == null || clips == null) return;
                float pitchJitter = 1f + ((Time.frameCount * 7919) % 100 - 50) / 5000f;   // ±1% so repeats feel natural
                src.pitch = Pitch[(int)k] * pitchJitter;
                src.PlayOneShot(clips[(int)k], Volume * Gain[(int)k]);
            }
            catch { }
        }

        static void Ensure()
        {
            if (src != null && host != null) return;
            host = new GameObject("BabushkaSfx");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.hideFlags = HideFlags.HideAndDontSave;
            src = host.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.ignoreListenerPause = true;
            src.ignoreListenerVolume = true;
            src.bypassEffects = true;
            src.bypassListenerEffects = true;
            src.bypassReverbZones = true;
            src.volume = 1f;
            if (clips == null)
            {
                clips = new AudioClip[6];
#if CUSTOM_SOUNDS
                // Optional: drop a SfxData.cs with your own 48 kHz mono 16-bit PCM (base64) to use your own sounds.
                var click = Make("click", Pcm(SfxData.Click));
                var swosch = Make("swosch", Pcm(SfxData.Swosch));
                clips[(int)Kind.Tab] = click; clips[(int)Kind.On] = click; clips[(int)Kind.Off] = click; clips[(int)Kind.Click] = click;
                clips[(int)Kind.Open] = swosch; clips[(int)Kind.Close] = swosch;
#else
                // Built-in sounds, synthesized here (no audio files needed)
                clips[(int)Kind.Tab] = Make("tab", Tap(1.0f, 0.085f, 1.0f));
                clips[(int)Kind.On] = Make("on", Two(Tap(1.18f, 0.06f, 0.75f), Tap(1.42f, 0.07f, 0.55f), 0.034f));
                clips[(int)Kind.Off] = Make("off", Two(Tap(1.30f, 0.06f, 0.7f), Tap(1.05f, 0.07f, 0.5f), 0.034f));
                clips[(int)Kind.Click] = Make("click", Tap(0.82f, 0.055f, 0.7f));
                clips[(int)Kind.Open] = Make("open", Swell(true));
                clips[(int)Kind.Close] = Make("close", Swell(false));
#endif
            }
        }

        static float[] Pcm(string b64)
        {
            byte[] b = Convert.FromBase64String(b64);
            var d = new float[b.Length / 2];
            for (int i = 0; i < d.Length; i++) d[i] = (short)(b[i * 2] | (b[i * 2 + 1] << 8)) / 32768f;
            return d;
        }

        static AudioClip Make(string name, float[] data)
        {
            var c = AudioClip.Create("babushka_" + name, data.Length, 1, Rate, false);
            Il2CppStructArray<float> arr = data;
            c.SetData(arr, 0);
            c.hideFlags = HideFlags.HideAndDontSave;
            return c;
        }

        // Soft glass tap: a few quickly-decaying partials over a warm body, plus a tiny filtered transient.
        static float[] Tap(float pitch, float length, float gain)
        {
            int n = (int)(Rate * length);
            var d = new float[n];
            var rng = new System.Random(1234);
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float attack = Mathf.Clamp01(t / 0.0015f);
                float body = 0.34f * Mathf.Sin(2f * Mathf.PI * 520f * pitch * t) * Mathf.Exp(-t / 0.026f);
                float p1 = 0.50f * Mathf.Sin(2f * Mathf.PI * 1650f * pitch * t) * Mathf.Exp(-t / 0.017f);
                float p2 = 0.22f * Mathf.Sin(2f * Mathf.PI * 2470f * pitch * t + 0.3f) * Mathf.Exp(-t / 0.011f);
                float p3 = 0.10f * Mathf.Sin(2f * Mathf.PI * 3930f * pitch * t + 1.1f) * Mathf.Exp(-t / 0.006f);
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += (noise - lp) * 0.18f;                                   // soften the noise
                float tick = lp * 0.22f * Mathf.Exp(-t / 0.0018f);
                d[i] = (body + p1 + p2 + p3 + tick) * attack;
            }
            return Normalize(d, 0.42f * gain);
        }

        static float[] Two(float[] a, float[] b, float gap)
        {
            int off = (int)(Rate * gap);
            var d = new float[Math.Max(a.Length, off + b.Length)];
            for (int i = 0; i < a.Length; i++) d[i] += a[i];
            for (int i = 0; i < b.Length; i++) d[off + i] += b[i];
            return Normalize(d, 0.4f);
        }

        // Airy whoosh with a faint rising (open) or falling (close) glassy tone.
        static float[] Swell(bool open)
        {
            float len = 0.26f;
            int n = (int)(Rate * len);
            var d = new float[n];
            var rng = new System.Random(open ? 77 : 78);
            float lp1 = 0f, lp2 = 0f, phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float x = t / len;
                float env = open ? Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Pow(x, 0.7f)), 2f) : Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Pow(x, 1.4f)), 2f);
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                float cut = 0.04f + 0.10f * (open ? x : 1f - x);
                lp1 += (noise - lp1) * cut; lp2 += (lp1 - lp2) * cut;
                float f = open ? Mathf.Lerp(700f, 1200f, x) : Mathf.Lerp(1100f, 650f, x);
                phase += 2f * Mathf.PI * f / Rate;
                float tone = 0.18f * Mathf.Sin(phase) * env;
                d[i] = (lp2 * 1.6f * env) + tone;
            }
            return Normalize(d, 0.28f);
        }

        static float[] Normalize(float[] d, float peak)
        {
            float m = 0.0001f;
            foreach (var v in d) m = Mathf.Max(m, Mathf.Abs(v));
            float g = peak / m;
            int fade = Math.Min(d.Length, Rate / 200);                       // 5 ms fade-out, no clicks
            for (int i = 0; i < d.Length; i++)
            {
                d[i] *= g;
                int left = d.Length - 1 - i;
                if (left < fade) d[i] *= left / (float)fade;
            }
            return d;
        }
    }
}
