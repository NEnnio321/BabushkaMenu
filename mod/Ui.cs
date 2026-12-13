using System;
using System.Collections.Generic;
using UnityEngine;

namespace BabushkaMenu
{
    // Immediate-mode widget kit in a "liquid glass" style: clear tinted panels, top sheen,
    // bright thin rims, capsule controls, a knob that stretches like liquid while it moves.
    public static class Ui
    {
        public static float Alpha = 1f;          // global fade for whatever is being drawn
        public static bool Interactive = true;   // false = draw dimmed, ignore clicks
        public static Color Accent = new Color(0.04f, 0.52f, 1f);
        public static float Clarity = 0.5f;      // 0 = frosted/dark, 1 = very clear glass

        static GUIStyle text;
        static Texture2D sheenTop, sheenBottom;
        static readonly Dictionary<string, float> anim = new Dictionary<string, float>();
        static string activeSlider;
        public static string FocusedField;
        static float dt;

        public static void Begin()
        {
            if (text == null)
            {
                text = new GUIStyle(GUI.skin.label);
                text.richText = false;
                text.wordWrap = false;
                text.clipping = TextClipping.Clip;
                try { var f = Font.CreateDynamicFontFromOSFont("Segoe UI", 14); if (f != null) text.font = f; } catch { }
            }
            if (sheenTop == null) sheenTop = Gradient(true);
            if (sheenBottom == null) sheenBottom = Gradient(false);
            if (Event.current.type == EventType.Repaint) dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            if (Event.current.type == EventType.MouseUp) activeSlider = null;
        }

        static Texture2D Gradient(bool top)
        {
            var t = new Texture2D(1, 64, TextureFormat.RGBA32, false);
            for (int y = 0; y < 64; y++)
            {
                float v = y / 63f;                     // 0 = bottom row, 1 = top row
                float a = top ? Mathf.Pow(v, 2.2f) : Mathf.Pow(1f - v, 3f);
                t.SetPixel(0, y, new Color(1, 1, 1, a));
            }
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Bilinear;
            t.hideFlags = HideFlags.HideAndDontSave;
            t.Apply();
            return t;
        }

        public static Color C(float r, float g, float b, float a = 1f) => new Color(r, g, b, a * Alpha);
        public static Color WithA(Color c, float a) => new Color(c.r, c.g, c.b, a * Alpha);

        // ---------- primitives ----------
        public static void Rect(Rect r, Color c, float radius)
        {
            if (Event.current.type != EventType.Repaint || c.a <= 0.001f) return;
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, c, 0f, Mathf.Min(radius, Mathf.Min(r.width, r.height) / 2f));
        }

        public static void Outline(Rect r, Color c, float width, float radius)
        {
            if (Event.current.type != EventType.Repaint || c.a <= 0.001f) return;
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, c, width, Mathf.Min(radius, Mathf.Min(r.width, r.height) / 2f));
        }

        static void Tex(Rect r, Texture2D tex, Color c, float radius)
        {
            if (Event.current.type != EventType.Repaint || tex == null || c.a <= 0.001f) return;
            GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, true, 0f, c, 0f, Mathf.Min(radius, Mathf.Min(r.width, r.height) / 2f));
        }

        // The core look: clear tint + top sheen + faint bottom glow + bright rim.
        public static void Glass(Rect r, float radius, Color tint, float tintA, float sheen = 0.16f, float rim = 0.26f)
        {
            if (Event.current.type != EventType.Repaint) return;
            Rect(r, WithA(tint, tintA), radius);
            Tex(r, sheenTop, C(1, 1, 1, sheen), radius);
            Tex(r, sheenBottom, C(1, 1, 1, sheen * 0.35f), radius);
            Outline(r, C(1, 1, 1, rim), 1f, radius);
            var inner = new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2);
            Outline(inner, C(1, 1, 1, rim * 0.25f), 1f, Mathf.Max(0f, radius - 1f));
        }

        // Big panels (window, cards, HUDs) use the user's clarity setting.
        public static void Panel(Rect r, float radius, float extraDark = 0f)
        {
            float a = Mathf.Lerp(0.78f, 0.28f, Clarity) + extraDark;
            // soft drop shadow
            for (int i = 3; i >= 1; i--) Rect(new Rect(r.x - i * 3, r.y - i * 3 + 5, r.width + i * 6, r.height + i * 6), C(0, 0, 0, 0.06f), radius + i * 3);
            Glass(r, radius, new Color(0.09f, 0.10f, 0.13f), Mathf.Clamp01(a), 0.13f, 0.30f);
        }

        public static void Text(Rect r, string s, int size, Color c, TextAnchor anchor = TextAnchor.MiddleLeft, bool bold = false)
        {
            if (Event.current.type != EventType.Repaint || c.a <= 0.001f) return;
            text.fontSize = size;
            text.alignment = anchor;
            text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            // soft shadow keeps text readable on clear glass
            text.normal.textColor = new Color(0, 0, 0, c.a * 0.45f);
            GUI.Label(new Rect(r.x, r.y + 1, r.width, r.height), s, text);
            text.normal.textColor = c;
            GUI.Label(r, s, text);
        }

        public static bool Hover(Rect r) => r.Contains(Event.current.mousePosition);

        static float Anim(string id, float target, float speed = 14f)
        {
            float v; if (!anim.TryGetValue(id, out v)) v = target;
            v = Mathf.Lerp(v, target, 1f - Mathf.Exp(-speed * dt));
            if (Mathf.Abs(v - target) < 0.001f) v = target;
            anim[id] = v;
            return v;
        }

        public static void ResetAnim(string id, float v) { anim[id] = v; }
        public static float Ease(float t) { t = Mathf.Clamp01(t); return 1f - Mathf.Pow(1f - t, 3f); }
        public static float AnimValue(string id, float target, float speed = 14f) => Anim(id, target, speed);

        static bool Clicked(Rect r)
        {
            var e = Event.current;
            if (!Interactive) return false;
            if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition)) { e.Use(); return true; }
            return false;
        }

        // ---------- widgets ----------
        public static bool Button(string id, Rect r, string label, bool accent = false, bool danger = false)
        {
            float h = Anim("btn" + id, Interactive && Hover(r) ? 1f : 0f);
            float dim = Interactive ? 1f : 0.45f;
            float rad = r.height / 2f;
            if (accent || danger)
            {
                Color baseC = danger ? new Color(0.92f, 0.28f, 0.3f) : Accent;
                Glass(r, rad, baseC, (0.72f + 0.18f * h) * dim, 0.30f, 0.38f * dim);
            }
            else Glass(r, rad, Color.white, (0.07f + 0.07f * h) * dim, 0.14f + 0.06f * h, (0.20f + 0.12f * h) * dim);
            Text(r, label, 13, C(1, 1, 1, 0.96f * dim), TextAnchor.MiddleCenter, accent || danger);
            if (Clicked(r)) { Sfx.Play(Sfx.Kind.Click); return true; }
            return false;
        }

        // Row with label (and optional hint) on the left and a liquid switch on the right.
        public static bool Toggle(string id, Rect r, string label, ref bool value, string hint = null)
        {
            float h = Anim("tgh" + id, Interactive && Hover(r) ? 1f : 0f);
            float dim = Interactive ? 1f : 0.45f;
            Glass(r, 14f, Color.white, 0.035f + 0.035f * h, 0.07f, 0.10f + 0.08f * h);
            if (hint == null) Text(new Rect(r.x + 14, r.y, r.width - 84, r.height), label, 14, C(1, 1, 1, 0.94f * dim));
            else
            {
                Text(new Rect(r.x + 14, r.y + 5, r.width - 84, 20), label, 14, C(1, 1, 1, 0.94f * dim));
                Text(new Rect(r.x + 14, r.y + 23, r.width - 84, 16), hint, 11, C(1, 1, 1, 0.5f * dim));
            }

            float k = Anim("tgk" + id, value ? 1f : 0f, 13f);
            var sw = new Rect(r.xMax - 64, r.y + (r.height - 28) / 2f, 50, 28);
            // track: clear glass when off, accent glass when on
            Glass(sw, 14f, Color.white, 0.12f * (1f - k) * dim, 0.10f, 0.22f * dim);
            if (k > 0.01f) Glass(sw, 14f, Accent, 0.88f * k * dim, 0.28f * k, 0.32f * k * dim);
            // knob stretches mid-travel (liquid feel)
            float stretch = Mathf.Sin(Mathf.PI * Mathf.Clamp01(k)) * 9f;
            float kw = 22f + stretch;
            float center = Mathf.Lerp(sw.x + 3f + 11f, sw.xMax - 3f - 11f, k);
            float kx = Mathf.Clamp(center - kw / 2f, sw.x + 3f, sw.xMax - 3f - kw);
            var knob = new Rect(kx, sw.y + 3, kw, 22);
            Rect(new Rect(knob.x, knob.y + 1.5f, knob.width, knob.height), C(0, 0, 0, 0.22f * dim), 11f);
            Glass(knob, 11f, Color.white, 0.96f * dim, 0.0f, 0.55f * dim);
            Tex(new Rect(knob.x + 2, knob.y + 1, knob.width - 4, knob.height * 0.5f), sheenTop, C(1, 1, 1, 0.5f * dim), 9f);

            if (Clicked(r)) { value = !value; Sfx.Play(value ? Sfx.Kind.On : Sfx.Kind.Off); return true; }
            return false;
        }

        // Slider: label + value on top, glass track, knob that swells into a clear lens while dragged.
        public static bool Slider(string id, Rect r, string label, ref float value, float min, float max, string valueText)
        {
            var e = Event.current;
            float dim = Interactive ? 1f : 0.45f;
            Text(new Rect(r.x, r.y, r.width - 80, 20), label, 13, C(1, 1, 1, 0.86f * dim));
            Text(new Rect(r.xMax - 100, r.y, 100, 20), valueText, 13, WithA(Color.Lerp(Accent, Color.white, 0.35f), dim), TextAnchor.MiddleRight, true);
            var track = new Rect(r.x, r.y + 28, r.width, 6);
            var hit = new Rect(r.x - 8, r.y + 16, r.width + 16, 30);
            bool changed = false;
            if (Interactive && e.type == EventType.MouseDown && e.button == 0 && hit.Contains(e.mousePosition)) { activeSlider = id; e.Use(); }
            if (Interactive && activeSlider == id && (e.type == EventType.MouseDrag || e.type == EventType.MouseDown))
            {
                float t = Mathf.Clamp01((e.mousePosition.x - track.x) / track.width);
                float nv = min + t * (max - min);
                if (Math.Abs(nv - value) > 1e-5f) { value = nv; changed = true; }
                if (e.type == EventType.MouseDrag) e.Use();
            }
            float tv = Mathf.Clamp01((value - min) / (max - min));
            float sm = Anim("sl" + id, tv, 22f);
            float act = Anim("sla" + id, activeSlider == id ? 1f : 0f, 16f);
            float hv = Anim("slh" + id, Interactive && Hover(hit) ? 1f : 0f);
            Glass(track, 3f, Color.white, 0.10f * dim, 0.0f, 0.16f * dim);
            Rect(new Rect(track.x, track.y, Mathf.Max(6f, track.width * sm), track.height), WithA(Accent, 0.95f * dim), 3f);
            float kw = 26f + 12f * act + 2f * hv, kh = 18f + 6f * act;
            var knob = new Rect(track.x + track.width * sm - kw / 2f, track.y + 3 - kh / 2f, kw, kh);
            Rect(new Rect(knob.x, knob.y + 1.5f, knob.width, knob.height), C(0, 0, 0, 0.22f * dim * (1f - act * 0.6f)), kh / 2f);
            // solid white knob at rest, clear lens while dragging
            Glass(knob, kh / 2f, Color.white, Mathf.Lerp(0.96f, 0.22f, act) * dim, 0.25f * act, Mathf.Lerp(0.5f, 0.85f, act) * dim);
            return changed;
        }

        public static bool SliderActive(string id) => activeSlider == id;

        // Text box. Click to focus, type, Ctrl+V pastes, Ctrl+A clears, Enter/Escape leaves.
        public static void Field(string id, Rect r, ref string value, string placeholder, string allowed, int maxLen)
        {
            var e = Event.current;
            bool focused = FocusedField == id;
            if (Interactive && e.type == EventType.MouseDown && e.button == 0)
            {
                if (r.Contains(e.mousePosition)) { if (!focused) Sfx.Play(Sfx.Kind.Click); FocusedField = id; e.Use(); }
                else if (focused) FocusedField = null;
            }
            if (focused && e.type == EventType.KeyDown)
            {
                if (e.control && e.keyCode == KeyCode.V)
                {
                    string clip = ""; try { clip = GUIUtility.systemCopyBuffer ?? ""; } catch { }
                    foreach (char ch in clip) if (allowed.IndexOf(ch) >= 0 && value.Length < maxLen) value += ch;
                    e.Use();
                }
                else if (e.control && e.keyCode == KeyCode.A) { value = ""; e.Use(); }
                else if (e.keyCode == KeyCode.Backspace) { if (value.Length > 0) value = value.Substring(0, value.Length - 1); e.Use(); }
                else if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter || e.keyCode == KeyCode.Escape) { FocusedField = null; e.Use(); }
                else if (e.character != 0 && allowed.IndexOf(e.character) >= 0 && value.Length < maxLen) { value += e.character; e.Use(); }
            }
            float f = Anim("nf" + id, focused ? 1f : 0f);
            float rad = r.height / 2f;
            Glass(r, rad, Color.white, 0.06f + 0.04f * f, 0.08f, 0.18f + 0.1f * f);
            if (f > 0.01f) Outline(r, WithA(Accent, f), 1.5f, rad);
            bool empty = string.IsNullOrEmpty(value);
            string shown = empty && !focused ? placeholder : value + (focused && (Time.unscaledTime % 1f) < 0.55f ? "|" : "");
            Text(new Rect(r.x + 16, r.y, r.width - 32, r.height), shown, 14, C(1, 1, 1, empty && !focused ? 0.38f : 0.96f));
        }

        public static void NumberField(string id, Rect r, ref string value, string placeholder) => Field(id, r, ref value, placeholder, "0123456789", 9);

        public static void Section(Rect r, string title)
        {
            Text(r, title.ToUpperInvariant(), 11, C(1, 1, 1, 0.5f), TextAnchor.MiddleLeft, true);
        }

        public static void Card(Rect r) { Glass(r, 16f, Color.white, 0.05f, 0.10f, 0.16f); }

        // Sidebar tab (the sliding glass highlight is drawn by the caller).
        public static bool Tab(string id, Rect r, string label, bool selected)
        {
            float h = Anim("tab" + id, Hover(r) ? 1f : 0f);
            if (!selected && h > 0.01f) Glass(r, r.height / 2f, Color.white, 0.05f * h, 0.06f * h, 0.10f * h);
            Text(new Rect(r.x + 16, r.y, r.width - 16, r.height), label, 14, C(1, 1, 1, selected ? 1f : 0.62f + 0.3f * h), TextAnchor.MiddleLeft, selected);
            var e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition)) { e.Use(); return true; }
            return false;
        }

        // Pill used for HUD bits, toasts and ESP labels.
        public static void Pill(Rect r, float extraDark = 0f)
        {
            Glass(r, r.height / 2f, new Color(0.08f, 0.09f, 0.11f), Mathf.Clamp01(Mathf.Lerp(0.72f, 0.38f, Clarity) + extraDark), 0.14f, 0.28f);
        }
    }
}
