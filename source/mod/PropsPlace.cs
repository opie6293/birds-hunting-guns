using System;
using System.Collections.Generic;
using UnityEngine;

namespace HuntGuns
{
    // Where the new things stand and fly. Only sums about a map that is handed in, no calls to the engine, so that the rules can be tried on every
    // map outside the game. The same map always gives the same places.
    public class PropsGround
    {
        public class Camp
        {
            public int Index;
            public Vector3 Blind, Forward, Shop, ShopForward, Dog;
            public bool HasDog;
        }

        // a rock, a bale or a tree: its foot, how wide and how high it is
        public class Thing { public Vector3 At; public float Wide, High; }

        public class Spot { public Vector3 At; public float Yaw; }

        public string Map;
        public List<Camp> Camps = new List<Camp>();
        public List<Thing> Trees = new List<Thing>();               // things that no collider tells of: the terrain's trees, bushes, rocks for show
        public List<Thing> Cover = new List<Thing>();
        public float Water = -1000f, Far = -1000f;                  // the water's level; the top of the mountains around the map
        public float LowX = -250f, LowZ = -250f, HighX = 250f, HighZ = 250f;
        public Func<float, float, float> Height;
        public Func<Vector3, Vector3, float, bool> Blocked;         // middle, half size, turn in degrees: is there anything but ground in this box?
        public Func<Vector3, Vector3, bool> Walled;                 // does an edge of the map lie between these two points?
        public Func<Vector3, Vector3, bool> Hidden;                 // can one not be seen from the other?

        // the same numbers on every computer; System.Random may change with the runtime
        uint dice;
        void Seed(string from) { dice = 2166136261u; foreach (char c in from) { dice ^= c; dice *= 16777619u; } if (dice == 0) dice = 1; }
        float Roll(float low, float high)
        {
            dice ^= dice << 13; dice ^= dice >> 17; dice ^= dice << 5;
            return low + (high - low) * ((dice & 0xFFFFFF) / 16777216f);
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
        public static float Yaw(Vector3 forward) { return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg; }
        static Vector3 Turned(Vector3 v, float degrees)
        {
            float s = Mathf.Sin(degrees * Mathf.Deg2Rad), c = Mathf.Cos(degrees * Mathf.Deg2Rad);
            return new Vector3(v.x * c + v.z * s, v.y, v.z * c - v.x * s);
        }

        public Vector3 On(Vector3 at) { at.y = Height(at.x, at.z); return at; }
        bool Within(Vector3 at, float margin) { return at.x > LowX + margin && at.x < HighX - margin && at.z > LowZ + margin && at.z < HighZ - margin; }

        static float FromLine(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = Flat(b - a), ap = Flat(p - a);
            float t = ab.sqrMagnitude > 0.001f ? Mathf.Clamp01(Vector3.Dot(ap, ab) / ab.sqrMagnitude) : 0f;
            return (ap - ab * t).magnitude;
        }

        // ---- the watchtower: beside or behind the player's own blind, off every path, out of every hunter's view

        // halfX, halfZ: half the size it needs on the ground with its ladder. Null: no good place on this map.
        public Spot Tower(float halfX, float halfZ)
        {
            Camp home = Camps.Count > 0 ? Camps[0] : null;
            if (home == null) return null;
            Vector3 f = Flat(home.Forward).normalized, r = new Vector3(f.z, 0f, -f.x);
            float yaw = Yaw(f), round = Mathf.Sqrt(halfX * halfX + halfZ * halfZ);
            Spot best = null;
            float least = float.MaxValue;
            for (int back = -2; back <= 24; back++)
                for (int side = 7; side <= 28; side++)
                    for (int hand = -1; hand <= 1; hand += 2)
                    {
                        Vector3 at = On(home.Blind - f * back + r * (side * hand));
                        // close by, a little behind the blind
                        float cost = side + Mathf.Abs(back - 5f) * 1.5f;
                        if (cost >= least) continue;
                        float uneven;
                        if (!TowerFits(at, yaw, halfX, halfZ, round, out uneven)) continue;
                        cost += uneven * 12f;
                        if (cost >= least) continue;
                        least = cost;
                        best = new Spot();
                        best.At = at;
                        best.Yaw = yaw;
                    }
            return best;
        }

        bool TowerFits(Vector3 at, float yaw, float halfX, float halfZ, float round, out float uneven)
        {
            uneven = 0f;
            if (!Within(at, round + 2f)) return false;
            foreach (Camp c in Camps)
            {
                if (Flat(at - c.Blind).magnitude < round + 4f) return false;
                Vector3 right = new Vector3(c.ShopForward.z, 0f, -c.ShopForward.x), customer = c.Shop + c.ShopForward * 4f;
                // the boards and ammunition shelves beside the shop, the people in front of it, and the ways between shop, blind and dog
                Vector3 end1 = c.Shop - right * 6.2f + c.ShopForward * 2.1f, end2 = c.Shop + right * 7.6f + c.ShopForward * 2.4f;
                if (FromLine(at, c.Shop, end1) < round + 1.3f || FromLine(at, c.Shop, end2) < round + 1.3f) return false;
                if (FromLine(at, c.Shop, customer) < round + 2.5f || FromLine(at, customer, c.Blind) < round + 1.5f) return false;
                if (c.HasDog && (FromLine(at, c.Blind, c.Dog) < round + 1f || FromLine(at, customer, c.Dog) < round + 1f)) return false;
                Vector3 d = Flat(at - c.Blind);
                if (d.magnitude < 28f && Vector3.Dot(d, Flat(c.Forward).normalized) > d.magnitude * 0.35f) return false;
            }
            foreach (Thing t in Trees) if (Flat(t.At - at).magnitude < round + t.Wide * 0.5f + 0.2f) return false;
            float low = at.y, high = at.y;
            for (int x = -2; x <= 2; x++)
                for (int z = -2; z <= 2; z++)
                {
                    Vector3 o = Turned(new Vector3(x * 0.5f * (halfX + 0.5f), 0f, z * 0.5f * (halfZ + 0.5f)), yaw);
                    float y = Height(at.x + o.x, at.z + o.z);
                    low = Mathf.Min(low, y); high = Mathf.Max(high, y);
                }
            uneven = high - low;
            if (uneven > 0.5f || low < Water + 0.08f) return false;
            if (Walled(Camps[0].Blind + Vector3.up, at + Vector3.up)) return false;
            return !Blocked(new Vector3(at.x, high + 3.1f, at.z), new Vector3(halfX + 0.4f, 3f, halfZ + 0.4f), yaw);
        }

        // ---- the garden gnomes: behind rocks, bales and trees as seen from the nearest camp. Where nobody can go they stand in sight instead.

        const float Cell = 5f, Shot = 85f;                          // Shot: as far as a gnome can be hit with some luck
        HashSet<int> open;
        int Key(float x, float z) { return Mathf.FloorToInt((x - LowX) / Cell) * 10000 + Mathf.FloorToInt((z - LowZ) / Cell); }
        Vector3 Middle(int key) { return On(new Vector3(LowX + (key / 10000 + 0.5f) * Cell, 0f, LowZ + (key % 10000 + 0.5f) * Cell)); }

        // the part of the map the player can walk to
        void FindOpen()
        {
            open = new HashSet<int>();
            List<int> next = new List<int>();
            int first = Key(Camps[0].Blind.x, Camps[0].Blind.z);
            open.Add(first);
            next.Add(first);
            int[] steps = { 10000, -10000, 1, -1 };
            while (next.Count > 0)
            {
                int k = next[next.Count - 1];
                next.RemoveAt(next.Count - 1);
                Vector3 a = Middle(k);
                foreach (int s in steps)
                {
                    int n = k + s;
                    if (n < 0 || n % 10000 > 5000 || open.Contains(n)) continue;
                    Vector3 b = Middle(n);
                    if (!Within(b, 1f) || b.y < Water - 0.6f || Walled(a + Vector3.up, b + Vector3.up)) continue;
                    open.Add(n);
                    next.Add(n);
                }
            }
        }

        public bool Reachable(Vector3 at)
        {
            if (open == null) FindOpen();
            return open.Contains(Key(at.x, at.z));
        }

        Camp Nearest(Vector3 at, out float distance)
        {
            Camp best = null;
            distance = float.MaxValue;
            foreach (Camp c in Camps)
            {
                float d = Flat(at - c.Blind).magnitude;
                if (d < distance) { distance = d; best = c; }
            }
            return best;
        }

        public List<Spot> Gnomes(int want, Spot tower)
        {
            Seed("gnomes " + Map);
            List<Thing> all = new List<Thing>(Cover);
            all.AddRange(Trees);
            // the order in which the engine hands them over is not fixed
            all.Sort(delegate(Thing a, Thing b) { int c = a.At.x.CompareTo(b.At.x); return c != 0 ? c : a.At.z.CompareTo(b.At.z); });
            List<Spot> good = new List<Spot>();
            foreach (Thing t in all) { Spot s = Behind(t, tower); if (s != null) good.Add(s); }
            for (int i = good.Count - 1; i > 0; i--)
            {
                int k = Mathf.Min(i, (int)Roll(0f, i + 1f));
                Spot s = good[i]; good[i] = good[k]; good[k] = s;
            }
            List<Spot> taken = new List<Spot>();
            // two of them not too far from home, so that the player finds out that there are any
            foreach (Spot s in good) { if (taken.Count >= Mathf.Min(2, want)) break; if (Flat(s.At - Camps[0].Blind).magnitude < 50f && Apart(s, taken, 30f)) taken.Add(s); }
            for (float apart = 32f; apart > 7f && taken.Count < want; apart *= 0.75f)
                foreach (Spot s in good) { if (taken.Count >= want) break; if (Apart(s, taken, apart)) taken.Add(s); }
            // maps with nothing to hide behind: simply somewhere in the grass
            for (int i = 0; i < 1500 && taken.Count < want; i++)
            {
                Camp c = Camps[(int)Roll(0f, Camps.Count - 0.001f)];
                Spot s = Stand(c.Blind + Turned(Vector3.forward, Roll(0f, 360f)) * Roll(18f, 90f), true, tower);
                if (s != null && Apart(s, taken, i < 700 ? 22f : 12f)) taken.Add(s);
            }
            // the hunters cannot leave their strip of land: on the shores round it, in sight
            for (int i = 0; i < 4000 && taken.Count < want; i++)
            {
                Spot s = Stand(Camps[0].Blind + Turned(Vector3.forward, Roll(0f, 360f)) * Roll(25f, Shot), false, tower);
                if (s != null && Apart(s, taken, i < 1500 ? 20f : 10f)) taken.Add(s);
            }
            return taken;
        }

        static bool Apart(Spot s, List<Spot> others, float metres)
        {
            foreach (Spot o in others) if (Flat(o.At - s.At).magnitude < metres) return false;
            return true;
        }

        Spot Behind(Thing t, Spot tower)
        {
            float d;
            Camp c = Nearest(t.At, out d);
            if (c == null || d > 80f || d < 12f) return null;
            Vector3 away = Flat(t.At - c.Blind).normalized, across = new Vector3(away.z, 0f, -away.x);
            Spot s = null;
            if (Reachable(t.At + away * (t.Wide * 0.5f + 0.4f))) s = Stand(t.At + away * (t.Wide * 0.5f + 0.4f), true, tower);
            if (s != null) return s;
            if (Reachable(t.At)) return null;
            // across the water or beyond the fence: beside its tree, where it can be seen and shot from the blind
            if (Flat(t.At - Camps[0].Blind).magnitude > Shot) return null;
            return Stand(t.At + across * ((Roll(0f, 1f) < 0.5f ? -1f : 1f) * (t.Wide * 0.5f + 0.35f)) - away * 0.3f, false, tower);
        }

        Spot Stand(Vector3 at, bool walkTo, Spot tower)
        {
            at = On(at);
            if (!Within(at, 4f) || at.y < Water + 0.12f || Reachable(at) != walkTo) return null;
            float slope = Mathf.Max(Mathf.Abs(Height(at.x + 0.5f, at.z) - Height(at.x - 0.5f, at.z)), Mathf.Abs(Height(at.x, at.z + 0.5f) - Height(at.x, at.z - 0.5f)));
            if (slope > 0.36f) return null;
            float far;
            Camp c = Nearest(at, out far);
            if (walkTo && far < 13f) return null;
            foreach (Camp k in Camps)
            {
                if (Flat(at - k.Shop).magnitude < 11f) return null;
                if (k.HasDog && Flat(at - k.Dog).magnitude < 5f) return null;
            }
            if (tower != null && Flat(at - tower.At).magnitude < 7f) return null;
            foreach (Thing t in Trees) if (Flat(t.At - at).magnitude < t.Wide * 0.5f + 0.25f) return null;
            if (Blocked(at + Vector3.up * 0.5f, new Vector3(0.2f, 0.3f, 0.2f), 0f)) return null;
            if (!walkTo && Hidden(Camps[0].Blind + Vector3.up * 1.65f, at + Vector3.up * 0.4f)) return null;
            Spot s = new Spot();
            s.At = at;
            s.Yaw = Yaw(Flat(c.Blind - at)) + Roll(-50f, 50f);
            return s;
        }
    }

    // The biplane's way for one visit, worked out beforehand: straight in, one banked turn over the hunting ground, straight out again.
    public class PropsPath
    {
        public const float Step = 0.1f;
        public int Count;
        public float[] X, Z, Yaw, Bank;
        public float Y, Speed;
        public float Lift;                      // how much higher it is far away: it comes in over the mountains and dives
        Vector3 middle;

        public float Length { get { return (Count - 1) * Step; } }

        // over: the middle of the turn; from: the course it arrives on; turn: degrees, to the left when negative
        public void Plan(Vector3 over, float from, float turn, float speed, float radius, float away)
        {
            float rate = speed / radius * Mathf.Rad2Deg, ease = 2.2f;                                 // degrees a second; seconds to roll into the turn
            float hold = Mathf.Max(0f, Mathf.Abs(turn) / rate - ease), straight = away / speed;
            float whole = straight * 2f + hold + ease * 2f;
            int n = Mathf.CeilToInt(whole / Step) + 1;
            if (X == null || X.Length < n) { X = new float[n + 64]; Z = new float[n + 64]; Yaw = new float[n + 64]; Bank = new float[n + 64]; }
            Count = n;
            Speed = speed;
            Y = over.y;
            middle = over;
            Lift = 0f;
            float x = 0f, z = 0f, yaw = from, sign = turn < 0f ? -1f : 1f;
            for (int i = 0; i < n; i++)
            {
                X[i] = x; Z[i] = z; Yaw[i] = yaw;
                float t = i * Step - straight, k = Smooth(t / ease) * (1f - Smooth((t - ease - hold) / ease));
                float now = rate * k * sign;
                // what a real pilot has to do to keep the turn level
                Bank[i] = Mathf.Min(55f, Mathf.Atan(speed * Mathf.Abs(now) * Mathf.Deg2Rad / 9.81f) * Mathf.Rad2Deg) * sign;
                yaw += now * Step;
                float half = (yaw - now * Step * 0.5f) * Mathf.Deg2Rad;
                x += Mathf.Sin(half) * speed * Step;
                z += Mathf.Cos(half) * speed * Step;
            }
            int mid = n / 2;
            float dx = over.x - X[mid], dz = over.z - Z[mid];
            for (int i = 0; i < n; i++) { X[i] += dx; Z[i] += dz; }
        }

        // an even climb with a round beginning and end
        static float Slope(float t)
        {
            const float End = 0.25f, Steep = 1f / (1f - End);
            t = Mathf.Clamp01(t);
            return t < End ? Steep * t * t / (2f * End) : t > 1f - End ? 1f - Steep * (1f - t) * (1f - t) / (2f * End) : Steep * (t - End * 0.5f);
        }

        static float Smooth(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

        public void At(float time, out Vector3 at, out float yaw, out float bank)
        {
            float f = Mathf.Clamp(time / Step, 0f, Count - 1.001f);
            int i = (int)f;
            f -= i;
            at = new Vector3(Mathf.Lerp(X[i], X[i + 1], f), Y, Mathf.Lerp(Z[i], Z[i + 1], f));
            if (Lift > 0f) at.y += Lift * Slope((new Vector2(at.x - middle.x, at.z - middle.z).magnitude - 130f) / 440f);
            yaw = Mathf.Lerp(Yaw[i], Yaw[i + 1], f);
            bank = Mathf.Lerp(Bank[i], Bank[i + 1], f);
        }
    }
}
