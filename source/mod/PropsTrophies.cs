using System;
using System.Collections.Generic;
using UnityEngine;

namespace HuntGuns
{
    // props/trophy/prop.json. Places in the shop's own space: +Z to the customer, +X to his left.
    [Serializable]
    public class TrophySettings
    {
        public float height = 0.36f;            // of a cup
        public float x = -5.33f, z = 1.79f;     // the free end beside the upgrade board; ammunition shelves grow on the other side
        public float turn = 18f;                // turned to the middle like the boards
    }

    // Two cups on a small shelf of the shop's own planks: the most birds with one shell and the longest shot, as the game's achievements count them.
    public class PropsTrophies
    {
        const float Wide = 1.16f;
        TextMesh multi, far;
        float shownMulti = -1f, shownFar = -1f;
        bool listening;

        public static PropsTrophies Build(PropsScene on)
        {
            if (PropModel.Load("trophy") == null) return null;
            HunterCamp camp = HunterCamp.ByIndex(0);
            MeshRenderer wood = Props.WoodOf(camp, "Power Plank");
            if (wood == null) { Plugin.Log.LogWarning("Another kind of shop, no trophy shelf"); return null; }
            Transform board = wood.transform.parent;
            Transform name = board.Find("Price Red");
            if (name == null) { Plugin.Log.LogWarning("Another kind of shell board, no trophy shelf"); return null; }
            TrophySettings s = Props.Settings<TrophySettings>("trophy");
            Vector3 at;
            float yaw;
            if (!Place(on.Ground, camp.Shop, s, out at, out yaw)) { Plugin.Log.LogInfo("No free place for the trophy shelf"); return null; }
            GameObject go = new GameObject("Trophy shelf");
            go.transform.SetParent(on.transform, false);
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.position = at;

            for (int i = 0; i < 4; i++) Props.Wood(go.transform, wood, new Vector3(0f, 0.715f + 0.305f * i, 0f), new Vector3(Wide, 0.3f, 0.05f));
            for (int i = -1; i <= 1; i += 2) Props.Wood(go.transform, wood, new Vector3(i * (Wide * 0.5f + 0.03f), 0.8f, -0.005f), new Vector3(0.09f, 2.1f, 0.09f));
            Props.Wood(go.transform, wood, new Vector3(0f, 1.06f, 0.16f), new Vector3(Wide, 0.035f, 0.3f));
            BoxCollider c = go.AddComponent<BoxCollider>();
            c.center = new Vector3(0f, 0.92f, 0.05f);
            c.size = new Vector3(Wide + 0.16f, 1.84f, 0.2f);

            PropsTrophies t = new PropsTrophies();
            t.Cup(go.transform, s.height, -0.28f);
            t.Cup(go.transform, s.height, 0.28f);
            // read from the front: his left is +X
            Color dark = new Color(0.17f, 0.09f, 0.05f), red = new Color(0.72f, 0.06f, 0.05f);
            Sign(go.transform, name, "YOUR BEST", new Vector3(0f, 1.67f, 0.032f), 1.5f, dark);
            Sign(go.transform, name, "ONE SHELL", new Vector3(0.28f, 0.90f, 0.032f), 0.78f, dark);
            Sign(go.transform, name, "LONGEST SHOT", new Vector3(-0.28f, 0.90f, 0.032f), 0.78f, dark);
            t.multi = Sign(go.transform, name, "-", new Vector3(0.28f, 0.79f, 0.032f), 1.25f, red);
            t.far = Sign(go.transform, name, "-", new Vector3(-0.28f, 0.79f, 0.032f), 1.25f, red);
            t.Show();
            Props.Cull(go, 2f, 90f);
            FeatTracker.BirdDown += t.OnBird;
            t.listening = true;
            return t;
        }

        // After the first choice: x, z and turn in the shop's space, for when the dynamite crates or something else stand there already.
        static readonly float[] others = { -7.8f, 2.9f, 62f, -6.9f, 4.6f, 80f, -5.4f, 5.6f, 85f, 6.4f, 5.2f, -80f, 8.6f, 1.6f, -40f, -4.6f, 7f, 90f, 4.6f, 7f, -90f };

        static bool Place(PropsGround g, Transform shop, TrophySettings s, out Vector3 at, out float yaw)
        {
            Vector3 f = Vector3.ProjectOnPlane(shop.forward, Vector3.up).normalized, r = Vector3.Cross(Vector3.up, f);
            float ahead = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            for (int i = -3; i < others.Length; i += 3)
            {
                float x = i < 0 ? s.x : others[i], z = i < 0 ? s.z : others[i + 1];
                yaw = ahead + (i < 0 ? s.turn : others[i + 2]);
                at = shop.position + r * x + f * z;
                at.y = g.Height(at.x, at.z);
                if (Fits(g, at, yaw)) return true;
            }
            at = Vector3.zero; yaw = 0f;
            return false;
        }

        static bool Fits(PropsGround g, Vector3 at, float yaw)
        {
            Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
            for (int i = -1; i <= 1; i++)
                for (int j = 0; j <= 1; j++)        // and where somebody stands to read it
                {
                    Vector3 p = at + turn * new Vector3(i * Wide * 0.5f, 0f, j * 1.2f);
                    float h = g.Height(p.x, p.z);
                    if (h < g.Water + 0.08f || Mathf.Abs(h - at.y) > (j == 0 ? 0.16f : 0.5f)) return false;
                }
            foreach (PropsGround.Thing t in g.Trees)
                if (new Vector2(t.At.x - at.x, t.At.z - at.z).magnitude < t.Wide * 0.5f + 0.75f) return false;
            return !g.Blocked(at + turn * new Vector3(0f, 1.2f, 0.06f), new Vector3(Wide * 0.5f + 0.06f, 0.8f, 0.14f), yaw) &&
                   !g.Blocked(at + turn * new Vector3(0f, 1.2f, 0.7f), new Vector3(0.3f, 0.7f, 0.3f), yaw);
        }

        void Cup(Transform on, float height, float x)
        {
            GameObject cup = PropModel.Make("trophy", on, 0);
            if (cup == null) return;
            Bounds b = Props.Size(PropModel.Load("trophy"), null);
            float scale = Mathf.Min(height / Mathf.Max(0.01f, b.size.y), 0.4f / Mathf.Max(0.01f, b.size.x));
            cup.transform.localScale = Vector3.one * scale;
            cup.transform.localPosition = new Vector3(x - b.center.x * scale, 1.078f - b.min.y * scale, 0.17f - b.center.z * scale);
            Props.Shadows(cup, true);
        }

        // the shop's own lettering
        static TextMesh Sign(Transform on, Transform like, string text, Vector3 at, float scale, Color colour)
        {
            GameObject go = UnityEngine.Object.Instantiate(like.gameObject, on, false);
            foreach (MonoBehaviour b in go.GetComponents<MonoBehaviour>()) UnityEngine.Object.DestroyImmediate(b);
            go.name = "Sign";
            go.transform.localPosition = at;
            go.transform.localScale = like.localScale * scale;
            TextMesh t = go.GetComponent<TextMesh>();
            t.text = Loc.T(text);
            t.color = colour;
            return t;
        }

        void OnBird(FeatTracker.Down down) { try { Show(); } catch (Exception e) { Plugin.Once("trophy shelf", e); Gone(); } }

        void Show()
        {
            if (multi == null || far == null) return;
            float m = Achievements.Get(Stat.BestMulti), f = Achievements.Get(Stat.Longest);
            if (m != shownMulti)
            {
                shownMulti = m;
                int n = Mathf.RoundToInt(m);
                multi.text = n <= 0 ? "-" : n == 1 ? Loc.T("1 prey") : Loc.F("{0} prey", n);
            }
            if (f != shownFar)
            {
                shownFar = f;
                far.text = f < 0.5f ? "-" : Loc.F("{0} m", Mathf.RoundToInt(f));
            }
        }

        public void Gone()
        {
            if (listening) FeatTracker.BirdDown -= OnBird;
            listening = false;
        }
    }
}
