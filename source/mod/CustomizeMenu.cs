// The "customize" menu on the gun shop page. The core adds it once with AddComponent<CustomizeMenu>().
// Everything is drawn from inside the shop's own page code, so it always knows where the page has room and what lies on top.
// Sizes are in the game's units: 1080 to the height of the window, multiplied by u to get pixels.
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HuntGuns
{
    public class CustomizeMenu : MonoBehaviour
    {
        const string Id = "local.birdshunting.rifles.customize";
        const float RowGap = 5f, Top = 30f, Hint = 26f, Foot = 13f, Side = 20f, Between = 26f, Tab = 26f;
        const int ZoneOpen = 1, ZoneDone = 2, ZoneUp = 3, ZoneDown = 4, ZoneRows = 10; // each row: +0 its name, +1 previous, +2 next, +3 the part's name

        static readonly ManualLogSource log = BepInEx.Logging.Logger.CreateLogSource("Customize menu");
        static readonly List<PartSlot> rows = new List<PartSlot>(); // the slots worth showing
        static readonly object[] zoneKeys = new object[ZoneRows + 4 * 32]; // for the game's hover sound
        static bool installed, off = true;

        static CustomGun gun;
        static float visit = -1f;  // when the shop page was opened; a new visit starts with the panel closed
        static bool open, live;    // live: the page takes clicks (no question in front of it)
        static bool settle;        // the gun is turning side-on
        static float openedAt, lift, wantedLift;
        static int selected, first;

        static Rect button, panel, done, track;
        static float unit, columnWide, nameWide, arrowWide, rowStep;
        static int columns, lines;

        void Awake()
        {
            if (installed) return;
            installed = true;
            Harmony h = new Harmony(Id);
            try
            {
                for (int i = 0; i < zoneKeys.Length; i++) zoneKeys[i] = new object();
                Patch(h, typeof(GunShop), "Update", "BeforeUpdate", null);
                Patch(h, typeof(GunShop), "DrawStage", "BeforeStage", "AfterStage");
                Patch(h, typeof(GunShop), "GunMiddle", null, "AfterGunMiddle");
                Patch(h, typeof(GunStage), "Pose", "BeforePose", null);
                off = false;
            }
            catch (Exception e)
            {
                log.LogError("Not available, the shop stays as it was: " + e);
                try { h.UnpatchSelf(); } catch (Exception) { }
            }
        }

        static void Patch(Harmony h, Type type, string method, string before, string after)
        {
            MethodInfo target = AccessTools.DeclaredMethod(type, method);
            if (target == null) throw new MissingMethodException(type.Name, method);
            h.Patch(target, Mine(before), Mine(after));
        }

        static HarmonyMethod Mine(string name)
        {
            return name == null ? null : new HarmonyMethod(typeof(CustomizeMenu).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));
        }

        static void Fail(string where, Exception e)
        {
            if (off) return;
            off = true;
            open = false;
            lift = 0f;
            log.LogError("Switched off after a problem (" + where + "), the shop works on without it: " + e);
        }

        // ---- what the shop page calls

        // Keys. While the panel is open the shop is told that it was opened this very frame: it then ignores the keyboard but does the rest of its work.
        static void BeforeUpdate(ref int ___openedFrame, int ___chosen, float ___openedAt)
        {
            if (off) return;
            try
            {
                if (!GunShop.IsOpen) { open = false; lift = 0f; return; }
                Look(___chosen, ___openedAt);
                lift = Mathf.Lerp(lift, open ? wantedLift : 0f, 1f - Mathf.Exp(-12f * Mathf.Min(Time.unscaledDeltaTime, 0.05f)));
                if (!live || rows.Count == 0 || ___openedFrame == Time.frameCount) return;
                bool block = open;
                Keyboard k = Keyboard.current;
                if (k != null) Keys(k);
                if (block) ___openedFrame = Time.frameCount;
            }
            catch (Exception e) { Fail("keys", e); }
        }

        // Clicks on the panel are taken before the shop sees them.
        static void BeforeStage(Rect r, float u, bool live, int ___chosen, float ___openedAt, ref Vector2 ___noteFoot)
        {
            if (off) return;
            try
            {
                CustomizeMenu.live = live;
                Look(___chosen, ___openedAt);
                if (r.width < 300f * u || EaglePieces.Carrying) { open = false; rows.Clear(); } // a window about as high as wide: no room
                if (rows.Count == 0) return;
                Layout(r, u);
                if (live) Clicks(Event.current);
                if (open) ___noteFoot.y = panel.y - (Tab + 6f) * u; // the shop's messages go above the panel
            }
            catch (Exception e) { Fail("clicks", e); }
        }

        static void AfterStage(bool live)
        {
            if (off || rows.Count == 0 || Event.current.type != EventType.Repaint) return;
            Matrix4x4 matrix = GUI.matrix;
            Color colour = GUI.color;
            try
            {
                int over = live ? ZoneAt(Event.current.mousePosition) : 0;
                if (open) PaintPanel(over); else PaintButton(over);
            }
            catch (Exception e) { GUI.matrix = matrix; GUI.color = colour; Fail("drawing", e); }
        }

        // The gun and the light behind it move up to make room for the panel.
        static void AfterGunMiddle(float u, ref Vector2 __result)
        {
            if (!off) __result.y -= lift * u;
        }

        // While choosing parts the gun is shown from the side and does not turn on its own; dragging it still works.
        static void BeforePose(ref float ___yaw, ref float ___pitch, ref float ___turnedAt)
        {
            if (off || !open) return;
            ___turnedAt = Time.unscaledTime;
            if (!settle) return;
            float keep = Mathf.Exp(-9f * Mathf.Min(Time.unscaledDeltaTime, 0.05f));
            ___yaw *= keep;
            ___pitch *= keep;
            if (Mathf.Abs(___yaw) + Mathf.Abs(___pitch) < 0.2f) settle = false;
        }

        // ---- state

        static void Look(int kind, float opened)
        {
            if (opened != visit) { visit = opened; open = false; }
            CustomGun shown = GunCatalog.ForKind(kind);
            rows.Clear();
            if (shown != null && shown.Slots != null)
                for (int i = 0; i < shown.Slots.Count && rows.Count < 32; i++)
                {
                    PartSlot s = shown.Slots[i];
                    if (s != null && s.Options != null && s.Options.Count >= 2) rows.Add(s);
                }
            if (shown != gun) { gun = shown; selected = first = 0; }
            if (rows.Count == 0) open = false;
            selected = Mathf.Clamp(selected, 0, Mathf.Max(0, rows.Count - 1));
        }

        static void Open()
        {
            UiSound.Click();
            open = settle = true;
            openedAt = Time.unscaledTime;
            selected = first = 0;
        }

        static void Close()
        {
            UiSound.Click();
            open = false;
        }

        static void Select(int row)
        {
            selected = (row + rows.Count) % rows.Count;
            int shown = lines * columns;
            if (shown > 0) first = Mathf.Clamp(first, selected - shown + 1, selected);
        }

        static void Change(int row, int by)
        {
            PartSlot s = rows[row];
            Sounds.Menu();
            GunCatalog.Choose(gun, s, (Chosen(s) + by + s.Options.Count) % s.Options.Count);
        }

        static int Chosen(PartSlot s) { return Mathf.Clamp(s.Chosen, 0, s.Options.Count - 1); }

        static void Keys(Keyboard k)
        {
            if (!open)
            {
                if (k.cKey.wasPressedThisFrame) Open();
                return;
            }
            if (k.escapeKey.wasPressedThisFrame || k.eKey.wasPressedThisFrame || k.cKey.wasPressedThisFrame) Close();
            else if (k.downArrowKey.wasPressedThisFrame) { UiSound.Click(); Select(selected + 1); }
            else if (k.upArrowKey.wasPressedThisFrame) { UiSound.Click(); Select(selected - 1); }
            else if (k.rightArrowKey.wasPressedThisFrame) Change(selected, 1);
            else if (k.leftArrowKey.wasPressedThisFrame) Change(selected, -1);
        }

        static void Clicks(Event e)
        {
            if (e.type == EventType.ScrollWheel)
            {
                if (!open || !panel.Contains(e.mousePosition)) return;
                Scroll(e.delta.y > 0f ? 1 : -1);
                e.Use();
                return;
            }
            if (e.type != EventType.MouseDown) return;
            int zone = ZoneAt(e.mousePosition);
            if (zone == 0)
            {
                if (open && panel.Contains(e.mousePosition)) e.Use();
                else settle = false; // the player takes hold of the gun
                return;
            }
            e.Use();
            if (e.button != 0) return;
            if (zone == ZoneOpen) Open();
            else if (zone == ZoneDone) Close();
            else if (zone == ZoneUp) Scroll(-lines * columns);
            else if (zone == ZoneDown) Scroll(lines * columns);
            else
            {
                selected = first + (zone - ZoneRows) / 4;
                int part = (zone - ZoneRows) % 4;
                if (part == 0) UiSound.Click(); else Change(selected, part == 1 ? -1 : 1);
            }
        }

        static void Scroll(int by) { first = Mathf.Clamp(first + by, 0, Mathf.Max(0, rows.Count - lines * columns)); }

        // ---- where things are

        // r: the middle of the page, between the gun cards and the facts. Nothing is placed outside it, except the panel's label on its top edge.
        static void Layout(Rect r, float u)
        {
            unit = u;
            float wide = r.width / u, high = r.height / u;

            // closed: a button in the bottom left corner; above the "drag the gun" line where the window is too narrow for both
            float hint = HudStyle.TextWidth(Loc.T("Drag the gun to turn it"), 20f) / u, bw = Mathf.Min(248f, wide);
            float up = (wide - hint) * 0.5f - 14f >= bw ? 6f : 42f;
            button = new Rect(r.x, r.yMax - (up + 54f) * u, bw * u, 54f * u);

            // open: a panel along the bottom, as high as the gun above it allows
            columns = wide >= 760f && rows.Count > 1 ? 2 : 1;
            float chrome = Top + Hint + Foot + 6f, gunHigh = 0.31f * (wide + 40f);
            float room = Mathf.Max(141f, high - 170f - gunHigh - chrome);
            lines = (rows.Count + columns - 1) / columns;
            rowStep = Mathf.Clamp(room / lines, 41f, 47f);
            lines = Mathf.Min(lines, Mathf.FloorToInt(room / rowStep + 0.01f));
            first = Mathf.Clamp(first, 0, Mathf.Max(0, rows.Count - lines * columns));
            float pw = Mathf.Min(wide, columns == 1 ? 640f : 1000f), ph = chrome + lines * rowStep;
            float come = 1f - Mathf.Clamp01((Time.unscaledTime - openedAt) / 0.22f);
            panel = new Rect(r.center.x - pw * 0.5f * u, r.yMax - (ph - 50f * come * come * come) * u, pw * u, ph * u);
            done = new Rect(panel.xMax - 150f * u, panel.y - Tab * u, 116f * u, 42f * u);

            bool scrolls = rows.Count > lines * columns;
            track = scrolls ? new Rect(panel.xMax - 34f * u, panel.y + Top * u, 14f * u, (lines * rowStep - RowGap) * u) : new Rect(0f, 0f, 0f, 0f);
            columnWide = (pw - 2f * Side - (scrolls ? 24f : 0f) - (columns - 1) * Between) / columns;
            nameWide = Mathf.Clamp(columnWide * 0.3f, 60f, 140f);
            arrowWide = Mathf.Clamp(columnWide * 0.11f, 28f, 46f);

            // the gun goes to the middle of the room left between its description and the panel
            float free = high - ph - Tab;
            wantedLift = Mathf.Max(0f, 0.57f * high - (160f + (free - 160f) * 0.55f));
        }

        static int Shown { get { return Mathf.Min(rows.Count - first, lines * columns); } }

        static Rect RowAt(int i)
        {
            return new Rect(panel.x + (Side + (i / lines) * (columnWide + Between)) * unit, panel.y + (Top + (i % lines) * rowStep) * unit, columnWide * unit, (rowStep - RowGap) * unit);
        }

        static Rect PartOf(Rect row, int part)
        {
            float n = nameWide * unit, a = arrowWide * unit, in1 = 4f * unit;
            float y = row.y + in1, h = row.height - 2f * in1;
            if (part == 0) return new Rect(row.x + 10f * unit, row.y, n - 14f * unit, row.height);
            if (part == 1) return new Rect(row.x + n, y, a, h);
            if (part == 2) return new Rect(row.xMax - a - in1, y, a, h);
            return new Rect(row.x + n + a + 5f * unit, y, row.width - n - 2f * a - in1 - 10f * unit, h);
        }

        static Rect Thumb()
        {
            float part = (float)(lines * columns) / rows.Count, room = track.height * (1f - part);
            return new Rect(track.x, track.y + room * first / Mathf.Max(1, rows.Count - lines * columns), track.width, track.height * part);
        }

        static int ZoneAt(Vector2 p)
        {
            if (!open) return button.Contains(p) ? ZoneOpen : 0;
            if (done.Contains(p)) return ZoneDone;
            if (track.Contains(p))
            {
                Rect thumb = Thumb();
                return p.y < thumb.y ? ZoneUp : p.y > thumb.yMax ? ZoneDown : 0;
            }
            for (int i = 0; i < Shown; i++)
            {
                Rect row = RowAt(i);
                if (!row.Contains(p)) continue;
                for (int part = 1; part < 4; part++) if (PartOf(row, part).Contains(p)) return ZoneRows + 4 * i + part;
                return ZoneRows + 4 * i;
            }
            return 0;
        }

        // ---- drawing, all with the game's own wood

        static float Hover(int zone, int over)
        {
            UiSound.Over(zoneKeys[zone], zone == over);
            return zone == over ? 1f : 0f;
        }

        static void PaintButton(int over)
        {
            float u = unit;
            WoodUi.Button(button, WoodUi.Kind.Second, Hover(ZoneOpen, over));
            HudStyle.KeyCap(button.x + 14f * u, button.center.y - 15f * u, "C", 30f);
            WoodUi.FitLabel(new Rect(button.x + 54f * u, button.y, button.width - 66f * u, button.height), Loc.T("CUSTOMIZE"), 29f, WoodUi.Kind.Second, true, TextAnchor.MiddleCenter);
        }

        static void PaintPanel(int over)
        {
            float u = unit;
            WoodUi.Panel(panel);

            // the label sits on the top edge like the shop's own YOUR GUNS
            string title = Loc.T("CUSTOMIZE");
            float tw = HudStyle.TextWidth(title, 21f) + 44f * u;
            Rect tab = new Rect(Mathf.Min(panel.center.x - tw * 0.5f, done.x - tw - 10f * u), panel.y - Tab * u, tw, 36f * u);
            WoodUi.Button(tab, WoodUi.Kind.Second, 0f, true, 9f);
            WoodUi.FitLabel(new Rect(tab.x + 10f * u, tab.y, tab.width - 20f * u, tab.height), title, 21f, WoodUi.Kind.Second, true, TextAnchor.MiddleCenter);

            WoodUi.Button(done, WoodUi.Kind.Primary, Hover(ZoneDone, over), true, 10f);
            WoodUi.FitLabel(new Rect(done.x + 10f * u, done.y, done.width - 20f * u, done.height), Loc.T("DONE"), 24f, WoodUi.Kind.Primary, true, TextAnchor.MiddleCenter);

            for (int i = 0; i < Shown; i++)
            {
                PartSlot s = rows[first + i];
                Rect row = RowAt(i);
                int zone = ZoneRows + 4 * i;
                bool mine = first + i == selected;
                Hover(zone, over);
                WoodUi.RowBox(row, mine, over >= zone && over < zone + 4 ? 1f : 0f);
                if (mine) HudStyle.Box(row, Color.clear, 2.5f, 6f, WoodUi.Gold);
                Words(PartOf(row, 0), Loc.T(s.Name), 22f, WoodUi.PanelInk, TextAnchor.MiddleLeft);
                Arrow(PartOf(row, 1), "<", Hover(zone + 1, over));
                Rect field = PartOf(row, 3);
                Hover(zone + 3, over);
                WoodUi.Field(field);
                PartOption o = s.Options[Chosen(s)];
                Words(new Rect(field.x + 8f * u, field.y, field.width - 16f * u, field.height), Loc.T(o != null ? o.Name : null), 22f, WoodUi.Gold, TextAnchor.MiddleCenter);
                Arrow(PartOf(row, 2), ">", Hover(zone + 2, over));
            }
            if (track.width > 0f)
            {
                HudStyle.Box(track, new Color(0f, 0f, 0f, 0.45f), 0f, 7f);
                HudStyle.Box(Thumb(), WoodUi.Brass, 0f, 7f);
            }
            Words(new Rect(panel.x + 38f * u, panel.yMax - (Hint + Foot) * u, panel.width - 76f * u, Hint * u), Loc.T("Up/Down: pick a row     Left/Right: change the part     Esc: done"), 18f, WoodUi.PanelDim, TextAnchor.MiddleCenter, false);
        }

        static void Arrow(Rect r, string sign, float hover)
        {
            WoodUi.Button(r, WoodUi.Kind.Off, hover, true, 8f);
            WoodUi.Label(r, sign, 26f, WoodUi.Kind.Off);
        }

        // One line, made smaller when it is long; very long ones may go on two lines.
        static void Words(Rect at, string text, float size, Color colour, TextAnchor anchor, bool mayWrap = true)
        {
            float wide = HudStyle.TextWidth(text, size);
            if (wide > at.width)
            {
                float fits = 0.97f * size * at.width / wide;
                for (float s = 17f; mayWrap && fits < 16f && s >= 10f; s -= 1.5f)
                {
                    List<string> two = HudStyle.WrapLines(text, s, at.width);
                    if (two.Count != 2 || HudStyle.TextWidth(two[0], s) > at.width || HudStyle.TextWidth(two[1], s) > at.width) continue;
                    float step = s * 1.05f * unit;
                    HudStyle.Text(new Rect(at.x, at.y - step * 0.5f, at.width, at.height), two[0], s, colour, anchor, WoodUi.Frame, HudStyle.Shadow.Drop);
                    HudStyle.Text(new Rect(at.x, at.y + step * 0.5f, at.width, at.height), two[1], s, colour, anchor, WoodUi.Frame, HudStyle.Shadow.Drop);
                    return;
                }
                size = fits;
            }
            HudStyle.Text(at, text, size, colour, anchor, WoodUi.Frame, HudStyle.Shadow.Drop);
        }
    }
}
