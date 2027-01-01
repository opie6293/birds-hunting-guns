using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace BHTest
{
    // Finding things, reading and calling code by name, and pictures.
    public partial class Steps
    {
        // ---- objects by name: "Name", "Na*me", "Parent/Name", "Name#2" (the second nearest), "held" (the gun in hand), "friend" (the other hunter)

        static List<Transform> All(string name)
        {
            List<Transform> found = new List<Transform>();
            if (name == "held") { found.Add(Rig(Gun).transform); return found; }
            if (name == "friend") { found.Add(Other.Avatar.transform); return found; }
            foreach (Transform t in Resources.FindObjectsOfTypeAll<Transform>())
                if (t.gameObject.scene.IsValid() && (t.hideFlags & HideFlags.HideAndDontSave) == 0 && Like(name.IndexOf('/') >= 0 ? PathOf(t) : t.name, name)) found.Add(t);
            HunterMovement me = Body;
            Vector3 at = me != null ? me.transform.position : Vector3.zero;
            found.Sort(delegate(Transform x, Transform y)
            {
                int c = y.gameObject.activeInHierarchy.CompareTo(x.gameObject.activeInHierarchy);
                return c != 0 ? c : (x.position - at).sqrMagnitude.CompareTo((y.position - at).sqrMagnitude);
            });
            return found;
        }

        static bool Like(string text, string pattern)
        {
            if (pattern.IndexOf('/') >= 0) pattern = "*" + pattern;
            if (pattern.IndexOf('*') < 0) return string.Equals(text, pattern, StringComparison.OrdinalIgnoreCase);
            return System.Text.RegularExpressions.Regex.IsMatch(text, "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*") + "$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        static Transform One(string name)
        {
            int n = 1, cut = name.LastIndexOf('#');
            if (cut > 0) { n = int.Parse(name.Substring(cut + 1)); name = name.Substring(0, cut); }
            List<Transform> l = All(name);
            if (l.Count < n) throw Fail(l.Count == 0 ? "nothing here is called " + name : "only " + l.Count + " things are called " + name);
            return l[n - 1];
        }

        static string PathOf(Transform t) { string s = t.name; while ((t = t.parent) != null) s = t.name + "/" + s; return s; }

        static Bounds Box(Transform t)
        {
            Bounds b = new Bounds(t.position, Vector3.zero);
            bool any = false;
            foreach (Renderer r in t.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            if (!any) foreach (Collider c in t.GetComponentsInChildren<Collider>()) if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
            return b;
        }

        void FindAll()
        {
            List<Transform> l = All(a[1]);
            List<string> s = new List<string>();
            foreach (Transform t in l) { if (s.Count == 20) { s.Add("..."); break; } Bounds b = Box(t); s.Add(PathOf(t) + (t.gameObject.activeInHierarchy ? "" : " (off)") + " at " + Report.Show(t.position) + " size " + Report.Show(b.size)); }
            h.Out.Value("find " + a[1], s);
            Note = l.Count + ": " + string.Join(" | ", s.ToArray());
            if (l.Count == 0) throw Fail("nothing here is called " + a[1]);
        }

        // ---- code by name

        static Type Kind(string name)
        {
            foreach (Assembly x in AppDomain.CurrentDomain.GetAssemblies())
            {
                string n = x.GetName().Name;
                if (x.GetType("HuntGuns.Plugin", false) == null && n != "Assembly-CSharp" && !n.StartsWith("UnityEngine") && n != "BHTestHarness") continue;
                Type t = x.GetType(name, false) ?? x.GetType("HuntGuns." + name, false) ?? (n.StartsWith("UnityEngine") ? x.GetType("UnityEngine." + name, false) : null);
                if (t != null) return t;
            }
            throw Fail("no class called " + name);
        }

        const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // "rounds", "money", "pouch:5" ... or Class.Member.Member
        static object Read(string what)
        {
            switch (what)
            {
                case "rounds": return Gun.Rounds;
                case "capacity": return Gun.Capacity;
                case "reserve": return Gun.Reserve;
                case "reloading": return Gun.IsReloading;
                case "gun": return Gun.EquippedSlot;
                case "gunname": return Rig(Gun).NameInText;
                case "money": return Me.Money;
                case "hunted": return Me.DucksHunted;
                case "pos": return Body.transform.position;
                case "yaw": return Get(Look, "yaw");
                case "pitch": return Get(Look, "pitch");
                case "birds": return Duck.Active.Count;
                case "volume": return AudioListener.volume;
            }
            if (what.StartsWith("pouch:")) return Me.Pouch((ShellType)int.Parse(what.Substring(6)));
            if (what.StartsWith("owns:")) return Me.Owns(int.Parse(what.Substring(5)));
            string[] p = what.Split('.');
            Type t = null; int i = 1;
            for (; i <= p.Length; i++) { try { t = Kind(string.Join(".", p, 0, i)); break; } catch (StepFailed) { if (i == p.Length) throw; } }
            object o = null;
            for (; i < p.Length; i++) { o = Member(t, o, p[i]); if (o == null) return null; t = o.GetType(); }
            return o;
        }

        // like Harmony's, but silent when there is none
        static FieldInfo Field(Type t, string name) { for (; t != null; t = t.BaseType) { FieldInfo f = t.GetField(name, Any | BindingFlags.DeclaredOnly); if (f != null) return f; } return null; }
        static PropertyInfo Property(Type t, string name) { for (; t != null; t = t.BaseType) { PropertyInfo q = t.GetProperty(name, Any | BindingFlags.DeclaredOnly); if (q != null) return q; } return null; }

        static object Member(Type t, object o, string name)
        {
            FieldInfo f = Field(t, name);
            PropertyInfo q = f == null ? Property(t, name) : null;
            if (f == null && q == null) throw Fail("no " + name + " in " + t.Name);
            bool still = f != null ? f.IsStatic : q.GetGetMethod(true).IsStatic;
            if (!still && o == null)
            {
                if (!typeof(UnityEngine.Object).IsAssignableFrom(t)) throw Fail(t.Name + "." + name + " belongs to an object, not to the class");
                o = UnityEngine.Object.FindFirstObjectByType(t, FindObjectsInactive.Include);
                if (o == null) throw Fail("no " + t.Name + " on this map");
            }
            return f != null ? f.GetValue(still ? null : o) : q.GetValue(still ? null : o, null);
        }

        static void Write(string what, string value)
        {
            int cut = what.LastIndexOf('.');
            string owner = what.Substring(0, cut), name = what.Substring(cut + 1);
            Type t; object o = null;
            try { t = Kind(owner); } catch (StepFailed) { o = Read(owner); if (o == null) throw Fail(owner + " is null"); t = o.GetType(); }
            FieldInfo f = Field(t, name);
            PropertyInfo q = f == null ? Property(t, name) : null;
            if (f == null && q == null) throw Fail("no " + name + " in " + t.Name);
            bool still = f != null ? f.IsStatic : q.GetSetMethod(true).IsStatic;
            if (!still && o == null) o = UnityEngine.Object.FindFirstObjectByType(t, FindObjectsInactive.Include);
            if (!still && o == null) throw Fail("no " + t.Name + " on this map");
            object v = Turn(value, f != null ? f.FieldType : q.PropertyType);
            if (f != null) f.SetValue(still ? null : o, v); else q.SetValue(still ? null : o, v, null);
        }

        static object Turn(string s, Type t)
        {
            if (t == typeof(string)) return s == "null" ? null : s;
            if (t == typeof(int)) return int.Parse(s, CultureInfo.InvariantCulture);
            if (t == typeof(float)) return F(s);
            if (t == typeof(double)) return double.Parse(s, CultureInfo.InvariantCulture);
            if (t == typeof(bool)) return s == "true" || s == "on" || s == "1";
            if (t.IsEnum) { int n; return int.TryParse(s, out n) ? Enum.ToObject(t, n) : Enum.Parse(t, s, true); }
            if (t == typeof(Vector3)) return Place(s);
            if (t == typeof(Vector2)) { string[] p = s.Split(','); return new Vector2(F(p[0]), F(p[1])); }
            if (t == typeof(Quaternion)) { string[] p = s.Split(','); return Quaternion.Euler(F(p[0]), F(p[1]), F(p[2])); }
            if (t == typeof(HunterProfile)) return Me;
            if (s == "null") return null;
            if (t == typeof(GameObject)) return One(s).gameObject;
            if (typeof(Component).IsAssignableFrom(t))
            {
                if (s == "first") return UnityEngine.Object.FindFirstObjectByType(t, FindObjectsInactive.Include);
                return t == typeof(Transform) ? One(s) : One(s).GetComponentInChildren(t, true);
            }
            throw Fail("cannot make a " + t.Name + " from " + s);
        }

        // "1,2,3", "me", "front:10" (10 m ahead, on the ground), "air:10" (10 m ahead of the eye), "of:Name" (the middle of a thing)
        static Vector3 Place(string s)
        {
            if (s == "me") return Body.transform.position;
            Transform eye = Look.WorldCamera.transform;
            if (s.StartsWith("air:")) return eye.position + eye.forward * F(s.Substring(4));
            if (s.StartsWith("of:")) return Box(One(s.Substring(3))).center;
            if (s.StartsWith("front:"))
            {
                Vector3 p = Body.transform.position + Flat(eye.forward) * F(s.Substring(6));
                RaycastHit hit;
                return Physics.Raycast(p + Vector3.up * 30f, Vector3.down, out hit, 80f, ~(1 << Body.gameObject.layer), QueryTriggerInteraction.Ignore) ? hit.point : p;
            }
            string[] q = s.Split(',');
            return new Vector3(F(q[0]), F(q[1]), F(q[2]));
        }

        IEnumerator Call()
        {
            int cut = a[1].LastIndexOf('.');
            if (cut < 0) throw Fail("write Class.Method");
            Type t = Kind(a[1].Substring(0, cut));
            string name = a[1].Substring(cut + 1);
            MethodInfo m = null;
            foreach (MethodInfo x in t.GetMethods(Any)) if (x.Name == name && x.GetParameters().Length == a.Length - 2 && (m == null || x.IsStatic)) m = x;
            if (m == null) foreach (MethodInfo x in t.GetMethods(Any))
                {
                    ParameterInfo[] q = x.GetParameters();
                    if (x.Name == name && q.Length > a.Length - 2 && q[a.Length - 2].IsOptional) m = x;
                }
            if (m == null) throw Fail("no " + a[1] + " with " + (a.Length - 2) + " values");
            ParameterInfo[] p = m.GetParameters();
            object[] v = new object[p.Length];
            for (int i = 0; i < p.Length; i++) v[i] = i + 2 < a.Length ? Turn(a[i + 2], p[i].ParameterType) : p[i].DefaultValue;
            object o = null;
            if (!m.IsStatic)
            {
                if (!typeof(UnityEngine.Object).IsAssignableFrom(t)) throw Fail(a[1] + " is not static");
                o = UnityEngine.Object.FindFirstObjectByType(t, FindObjectsInactive.Include);
                if (o == null) throw Fail("no " + t.Name + " on this map");
            }
            object r = m.Invoke(o, v);
            IEnumerator run = r as IEnumerator;
            if (run != null) { while (run.MoveNext()) yield return run.Current; }
            else if (m.ReturnType != typeof(void)) { Note = Report.Show(r); h.Out.Value(string.Join(" ", a, 1, a.Length - 1), r); }
            yield return null;
        }

        void Expect()
        {
            object v = Read(a[1]);
            string now = Report.Show(v), want = a[3];
            double x, y;
            bool numbers = double.TryParse(now, NumberStyles.Float, CultureInfo.InvariantCulture, out x) & double.TryParse(want, NumberStyles.Float, CultureInfo.InvariantCulture, out y);
            bool ok;
            switch (a[2])
            {
                case "==": ok = numbers ? Math.Abs(x - y) < 1e-4 : string.Equals(now, want, StringComparison.OrdinalIgnoreCase); break;
                case "!=": ok = numbers ? Math.Abs(x - y) >= 1e-4 : !string.Equals(now, want, StringComparison.OrdinalIgnoreCase); break;
                case ">": ok = numbers && x > y; break;
                case "<": ok = numbers && x < y; break;
                case ">=": ok = numbers && x >= y; break;
                case "<=": ok = numbers && x <= y; break;
                default: throw Fail("use == != > < >= <=");
            }
            Note = a[1] + " is " + now;
            if (!ok) throw Fail(Note + ", expected " + a[2] + " " + want);
        }

        // ---- pictures: pic <name> [screen | view | free x,y,z x,y,z [fov] | around <thing> [turn] [tilt] [distance] | studio <thing> [turn] [tilt] [distance]]

        RenderTexture rt;

        IEnumerator Pic(string name)
        {
            string how = Arg(2, "screen");
            string file = Path.Combine(h.Dir, name + ".png");
            Texture2D t = null;
            h.Skip = 4;
            if (how == "screen")
            {
                if (Application.isBatchMode) throw Fail("there is no screen in batch mode");
                yield return new WaitForEndOfFrame();
                t = ScreenCapture.CaptureScreenshotAsTexture();
            }
            else if (how == "view")
            {
                Camera c = Look.WorldCamera;
                rt = NewTarget();
                c.targetTexture = rt;
                yield return null;
                t = Grab(rt);
                c.targetTexture = null;
                UnityEngine.Object.Destroy(rt); rt = null;
            }
            else
            {
                GameObject go = new GameObject("Test Camera");
                Camera c = go.AddComponent<Camera>();
                Camera like = Look.WorldCamera;
                c.CopyFrom(like);
                c.targetTexture = null;
                c.depth = like.depth - 20;
                UniversalAdditionalCameraData d = c.GetUniversalAdditionalCameraData(), e = like.GetUniversalAdditionalCameraData();
                d.renderPostProcessing = e.renderPostProcessing; d.antialiasing = e.antialiasing; d.antialiasingQuality = e.antialiasingQuality; d.volumeLayerMask = e.volumeLayerMask; d.volumeTrigger = c.transform; d.renderShadows = e.renderShadows;
                List<KeyValuePair<GameObject, int>> moved = new List<KeyValuePair<GameObject, int>>();
                if (how == "free")
                {
                    c.transform.position = Place(a[3]);
                    c.transform.LookAt(Place(a[4]));
                    c.fieldOfView = Num(5, 60f);
                }
                else if (how == "around" || how == "studio")
                {
                    Transform thing = One(a[3]);
                    Bounds b = Box(thing);
                    c.fieldOfView = 40f;
                    float far = a.Length > 6 ? F(a[6]) : Mathf.Max(0.15f, b.extents.magnitude / Mathf.Sin(20f * Mathf.Deg2Rad) * 0.95f);
                    // turn 0 looks at the thing's own front, 90 at its right side
                    Quaternion q = (how == "studio" ? thing.rotation : Quaternion.LookRotation(Flat(thing.forward))) * Quaternion.Euler(0f, 180f + Num(4, 0f), 0f) * Quaternion.Euler(Num(5, 10f), 0f, 0f);
                    c.transform.SetPositionAndRotation(b.center - q * Vector3.forward * far, q);
                    c.nearClipPlane = 0.02f;
                    if (how == "studio")
                    {
                        foreach (Renderer r in thing.GetComponentsInChildren<Renderer>()) { moved.Add(new KeyValuePair<GameObject, int>(r.gameObject, r.gameObject.layer)); r.gameObject.layer = 31; }
                        c.cullingMask = 1 << 31;
                        c.clearFlags = CameraClearFlags.SolidColor;
                        c.backgroundColor = new Color(0.42f, 0.44f, 0.46f, 1f);
                        d.renderPostProcessing = false;
                        Light lamp = new GameObject("Test Lamp").AddComponent<Light>();
                        lamp.transform.SetParent(go.transform, false);
                        lamp.transform.localPosition = new Vector3(far * 0.5f, far * 0.7f, -far * 0.1f);
                        lamp.type = LightType.Point;
                        lamp.range = far * 6f;
                        lamp.intensity = far * far * 3f;
                    }
                    else c.cullingMask = like.cullingMask | (1 << thing.gameObject.layer);
                }
                else { UnityEngine.Object.Destroy(go); throw Fail("no such kind of picture: " + how); }
                RenderTexture r2 = NewTarget();
                c.targetTexture = r2;
                yield return null; yield return null;
                t = Grab(r2);
                foreach (KeyValuePair<GameObject, int> k in moved) if (k.Key != null) k.Key.layer = k.Value;
                c.targetTexture = null;
                UnityEngine.Object.Destroy(go); UnityEngine.Object.Destroy(r2);
            }
            File.WriteAllBytes(file, t.EncodeToPNG());
            Color32[] px = t.GetPixels32();
            int dark = 0;
            long sum = 0;
            for (int i = 0; i < px.Length; i += 7) { int l = px[i].r + px[i].g + px[i].b; sum += l; if (l < 6) dark++; }
            Note = t.width + "x" + t.height + ", brightness " + Report.Show((float)(sum / (px.Length / 7) / 3));
            UnityEngine.Object.Destroy(t);
            h.Out.Picture(name + ".png");
            h.Skip = 4;
            if (dark * 7L > px.Length * 0.98) throw Fail("the picture is black");
        }

        static RenderTexture NewTarget()
        {
            RenderTexture r = new RenderTexture(Mathf.Max(640, Screen.width), Mathf.Max(360, Screen.height), 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            r.Create();
            return r;
        }

        static Texture2D Grab(RenderTexture r)
        {
            RenderTexture was = RenderTexture.active;
            RenderTexture.active = r;
            Texture2D t = new Texture2D(r.width, r.height, TextureFormat.RGB24, false);
            t.ReadPixels(new Rect(0, 0, r.width, r.height), 0, 0);
            t.Apply(false);
            RenderTexture.active = was;
            return t;
        }
    }
}
