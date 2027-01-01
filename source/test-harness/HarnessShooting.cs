using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BHTest
{
    // shoot clays|birds <shots> <lead> <error> ... : follows something that flies with the mouse, as a player does, shoots at it and counts the hits.
    public partial class Steps
    {
        // what the last shot was like, as the game really fired it
        static float shotSpeed, shotMass, shotAcross;
        static int shotPellets;
        static readonly List<Vector2> landed = new List<Vector2>();      // where shots go at 60 m, in metres right of and above the middle of the screen
        static bool watching;
        static Prey target;
        static readonly List<Vector3> passed = new List<Vector3>();      // how the shots pass the target: metres ahead of it, above it, and how near
        static readonly List<Vector2> pointed = new List<Vector2>();     // degrees the sights were off the place they should have been on
        static Vector3 wanted;

        public static void SeeShell(PelletSimulation __instance, Vector3 muzzle, Vector3 direction, int count, float muzzleVelocity, float pelletMass, float pelletDiameter)
        {
            shotPellets = count;
            if (count <= 0) return;                                      // a rocket
            shotSpeed = muzzleVelocity; shotMass = pelletMass; shotAcross = pelletDiameter;
            Transform eye = Look.WorldCamera.transform;
            float t = __instance.FlightTime(60f, muzzleVelocity, pelletMass, pelletDiameter);
            Vector3 at = muzzle + direction * 60f + Physics.gravity * (0.5f * t * t), off = eye.InverseTransformPoint(at);
            landed.Add(new Vector2(off.x, off.y));
            if (target == null || !target.There()) return;
            GunRig rig = Rig(Gun);
            Vector3 line = rig.frontSight.position - rig.rearSight.position, want = wanted - eye.position;
            pointed.Add(new Vector2(Mathf.DeltaAngle(Mathf.Atan2(want.x, want.z) * Mathf.Rad2Deg, Mathf.Atan2(line.x, line.z) * Mathf.Rad2Deg), (Mathf.Asin(line.normalized.y) - Mathf.Asin(want.normalized.y)) * Mathf.Rad2Deg));
            // the same flight as the game's, in small steps
            float best = float.MaxValue, drag = 1.225f * Mathf.PI * pelletDiameter * pelletDiameter * 0.25f / (2f * pelletMass);
            Vector3 p = muzzle, v = direction * muzzleVelocity, miss = Vector3.zero, go = target.At(0.05f) - target.At(0f);
            MethodInfo cd = AccessTools.Method(typeof(PelletSimulation), "DragCoefficient");
            go.y = 0f; go.Normalize();
            for (float s = 0f; s < 1.5f; s += 0.001f)
            {
                Vector3 d = p - target.At(s);
                if (d.sqrMagnitude < best) { best = d.sqrMagnitude; miss = d; } else if (s > 0.02f) break;
                v += (Physics.gravity - v * v.magnitude * drag * (float)cd.Invoke(__instance, new object[] { v.magnitude })) * 0.001f;
                p += v * 0.001f;
            }
            passed.Add(new Vector3(Vector3.Dot(miss, go), miss.y, Mathf.Sqrt(best)));
        }

        static void Watch()
        {
            if (watching) return;
            new Harmony("bhtest.shooting").Patch(AccessTools.Method(typeof(PelletSimulation), "FireShell"), null, new HarmonyMethod(typeof(Steps).GetMethod("SeeShell")) { priority = Priority.Last });
            watching = true;
        }

        class Prey { public Func<bool> There, Down; public Func<float, Vector3> At; }

        static float counts, gain;                                       // mouse counts sent last, degrees for one of them

        // turns the mouse so that the sights (or from the hip the middle of the screen) come onto this place
        static void Steer(Vector3 to, bool aimed)
        {
            HunterLook l = Look;
            Transform eye = l.WorldCamera.transform;
            GunRig rig = Rig(Gun);
            Vector3 now = aimed ? rig.frontSight.position - rig.rearSight.position : eye.forward, want = to - (aimed ? rig.rearSight.position : eye.position);
            float yaw = Mathf.DeltaAngle(Mathf.Atan2(now.x, now.z) * Mathf.Rad2Deg, Mathf.Atan2(want.x, want.z) * Mathf.Rad2Deg);
            float pitch = Mathf.Asin(want.normalized.y) * Mathf.Rad2Deg - Mathf.Asin(now.normalized.y) * Mathf.Rad2Deg;
            if (Mathf.Abs(counts) > 2f && Mathf.Abs(l.LookDelta.x) > 1e-4f) gain = Mathf.Abs(l.LookDelta.x / counts);
            if (gain <= 0f) gain = 0.05f;
            Vector2 by = Vector2.ClampMagnitude(new Vector2(yaw, pitch), 12f) / gain;
            if (!(Mathf.Abs(by.x) < 1e5f) || !(Mathf.Abs(by.y) < 1e5f))
                throw Fail("the mouse would jump by " + by + ": gain " + gain + ", last counts " + counts + ", look " + l.LookDelta + ", eye " + eye.position + " " + eye.forward + ", sights " + now + ", to " + to + ", yaw " + Get(l, "yaw") + ", pitch " + Get(l, "pitch") + ", recoil " + Get(l, "recoil") + ", jolt " + Get(l, "jolt"));
            counts = by.x;
            Pad.Turn(by);
        }

        // The game only says "out of view frustum" when a view breaks: this is how things stood.
        public static string View()
        {
            try
            {
                System.Text.StringBuilder b = new System.Text.StringBuilder();
                HunterLook l = Look;
                b.Append("frame " + Time.frameCount + " time " + Time.time + " dt " + Time.deltaTime + " scale " + Time.timeScale + "; yaw " + Get(l, "yaw") + " pitch " + Get(l, "pitch") + " recoil " + Get(l, "recoil") + " jolt " + Get(l, "jolt") + " punch " + Get(l, "fovPunch") + " delta " + l.LookDelta + " input " + l.InputActive + " aim blocked " + l.AimBlocked + "; dead " + (HunterHealth.Player != null && HunterHealth.Player.IsDead) + " boss " + (EagleBoss.Instance != null) + " mouse " + counts + " x " + gain);
                foreach (Camera c in Camera.allCameras) b.Append("; " + c.name + " at " + c.transform.position.ToString("F2") + " turned " + c.transform.rotation.ToString("F3") + " fov " + c.fieldOfView + " near " + c.nearClipPlane + " far " + c.farClipPlane + " rect " + c.pixelRect);
                return b.ToString();
            }
            catch (Exception e) { return e.Message; }
        }

        // the giant eagle comes by after a few minutes, and a dead hunter neither shoots nor loads
        static void Alive()
        {
            HunterHealth me = HunterHealth.Player;
            if (me == null || !me.IsDead) return;
            throw Fail("the hunter died at " + Time.timeSinceLevelLoad.ToString("F0") + " s: eagle " + me.KilledByEagle + ", meteor " + me.KilledByMeteor + ", fox " + me.KilledByFox + ", shot by " + (me.KilledBy != null ? me.KilledBy.ToString() : "nobody") + "; " + View());
        }

        static List<Duck> Near(float far)
        {
            Transform me = Look.WorldCamera.transform;
            List<Duck> l = new List<Duck>();
            foreach (Duck d in Duck.Active)
            {
                Vector3 to = d.transform.position - me.position;
                if (d.CurrentState == Duck.State.Flying && to.magnitude < far && Vector3.Dot(to.normalized, me.forward) > 0.6f) l.Add(d);
            }
            l.Sort(delegate(Duck x, Duck y) { return (x.transform.position - me.position).sqrMagnitude.CompareTo((y.transform.position - me.position).sqrMagnitude); });
            return l;
        }

        IEnumerator Shoot()
        {
            string what = a[1];
            int n = int.Parse(a[2]), many = 1;
            float lead = F(a[3]), error = F(a[4]), speed = 0f, hold = 0f, far = 32f, lag = 0f;
            string kind = "Mallard";
            bool aimed = false;
            for (int i = 5; i + 1 < a.Length; i += 2)
            {
                if (a[i] == "speed") speed = F(a[i + 1]);                // of a rocket: a bullet's is known after the first shot
                else if (a[i] == "hold") hold = F(a[i + 1]);             // full auto for so many seconds
                else if (a[i] == "many") many = int.Parse(a[i + 1]);     // clays or birds in the air at once
                else if (a[i] == "far") far = F(a[i + 1]);
                else if (a[i] == "lag") lag = F(a[i + 1]);               // frames between the hand and the shot that are made up for
                else if (a[i] == "kind") kind = a[i + 1];
                else if (a[i] == "aim") aimed = a[i + 1] == "on";
                else throw Fail("no such word: " + a[i]);
            }
            TrainingRange range = TrainingRange.Instance;
            if (what == "clays" && range == null) throw Fail("clays fly only on the map Training");
            Watch();
            SemiAutoShotgun g = Gun;
            PelletSimulation sim = PelletSimulation.Instance;
            MethodInfo fly = what == "clays" ? AccessTools.Method(typeof(TrainingRange), "Fly") : null;
            landed.Clear(); passed.Clear(); pointed.Clear();
            int good = 0, down = 0, used = 0;
            float away = 0f, ahead = 0f;
            for (int shot = 0; shot < n; shot++)
            {
                Alive();
                if (g.Rounds == 0) { IEnumerator r = Reload(); while (r.MoveNext()) { Alive(); yield return r.Current; } }
                yield return Until(delegate { return !Busy(g) && Time.time >= (float)Get(g, "nextShotTime"); }, 20f, "the gun being ready");
                if (aimed) { Pad.Right(true); yield return Until(delegate { return Look.IsAiming; }, 5f, "the gun being aimed"); }
                List<Prey> all = new List<Prey>();
                if (what == "clays")
                {
                    IList clays = (IList)Get(range, "clays");
                    foreach (object c in clays) Set(c, "broken", true);          // the last ones are done with
                    yield return Frames(2);
                    for (int k = 0; k < many; k++)
                    {
                        int id = range.ThrowNow((shot + k) % range.MachineCount);
                        foreach (object c in clays) if ((int)Get(c, "id") == id) all.Add(ClayPrey(range, fly, c, id));
                    }
                }
                else if (what == "flock")
                {
                    // the birds that are there: in somebody else's hunt his PC sends them (see feed)
                    yield return Until(delegate { return Near(far).Count > 0; }, 20f, "a bird flying by");
                    foreach (Duck x in Near(far * 1.6f))
                    {
                        Duck d = x;
                        all.Add(new Prey { There = delegate { return d != null && d.isActiveAndEnabled && d.CurrentState == Duck.State.Flying; }, Down = delegate { return d.CurrentState == Duck.State.Dead; }, At = delegate(float t) { return d.transform.position + d.Velocity * t; } });
                    }
                }
                else
                {
                    foreach (Duck d in new List<Duck>(Duck.Active)) d.Retire();
                    yield return null;
                    DuckSpawner s = UnityEngine.Object.FindFirstObjectByType<DuckSpawner>(FindObjectsInactive.Include);
                    Duck like = s.AllPrefabs().Find(delegate(Duck d) { return string.Equals(d.Species.ToString(), kind, StringComparison.OrdinalIgnoreCase); });
                    Transform me = Look.transform;
                    float side = shot % 2 == 0 ? 1f : -1f;
                    for (int k = 0; k < many; k++)
                    {
                        Vector3 from = me.position + me.forward * (far + 1.5f * (k % 3)) + me.right * side * (-14f - 1.6f * k) + Vector3.up * (9f + k % 2);
                        Duck d = s.Take(like);
                        d.Launch(from, me.right * side, from + me.right * side * 80f, 11f);
                        all.Add(new Prey { There = delegate { return d != null && d.isActiveAndEnabled && d.CurrentState == Duck.State.Flying; }, Down = delegate { return d.CurrentState == Duck.State.Dead; }, At = delegate(float t) { return d.transform.position + d.Velocity * t; } });
                    }
                }
                if (all.Count == 0) throw Fail("nothing to shoot at");
                Prey prey = all[0];
                target = prey;
                float angle = UnityEngine.Random.value * Mathf.PI * 2f, size = error * Mathf.Sqrt(-2f * Mathf.Log(Mathf.Max(1e-6f, UnityEngine.Random.value)));
                Vector2 off = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * size;
                float fire = Time.time + UnityEngine.Random.Range(0.9f, 1.3f), end = float.MaxValue, late = 0f;
                int rounds = g.Rounds;
                bool fired = false, pressed = false;
                float since = 0f;
                while (Time.time < end)
                {
                    Alive();
                    if (prey.There())
                    {
                        Vector3 eye = Look.WorldCamera.transform.position;
                        late = 0f;
                        for (int k = 0; k < 2; k++)
                        {
                            float d = (prey.At(late) - eye).magnitude;
                            late = speed > 0f ? d / speed : shotSpeed > 0f ? sim.FlightTime(d, shotSpeed, shotMass, shotAcross) : d / 350f;
                        }
                        Vector3 to = prey.At(late * lead + Time.deltaTime * lag), way = to - eye;
                        Quaternion turn = Quaternion.LookRotation(way);
                        wanted = eye + turn * (Quaternion.Euler(-off.y, off.x, 0f) * Vector3.forward) * way.magnitude;
                        Steer(wanted, aimed);
                        if (!pressed && Time.time >= fire) { Pad.Left(true); pressed = true; away += way.magnitude; ahead += (prey.At(late) - prey.At(0f)).magnitude; }
                    }
                    else if (!pressed) break;
                    if (pressed && !fired && g.Rounds < rounds) { fired = true; since = Time.time; end = Time.time + Mathf.Max(hold, 0f) + late + 0.35f; }
                    if (pressed && Pad.LeftDown && fired && Time.time >= since + hold) Pad.Left(false);
                    if (pressed && !fired && Time.time > fire + 3f) throw Fail("no shot: " + g.Rounds + " rounds, busy " + Busy(g) + "; " + View());
                    yield return null;
                }
                Pad.Left(false);
                used += rounds - g.Rounds;
                int got = 0;
                foreach (Prey p in all) if (p.Down()) got++;
                if (got > 0) good++;
                down += got;
            }
            Pad.Right(false);
            Vector2 mid = Vector2.zero; float wide = 0f;
            foreach (Vector2 v in landed) mid += v / landed.Count;
            foreach (Vector2 v in landed) wide += (v - mid).sqrMagnitude / landed.Count;
            target = null;
            Vector3 by = Vector3.zero; foreach (Vector3 v in passed) by += v / passed.Count;
            Vector2 point = Vector2.zero; foreach (Vector2 v in pointed) point += v / pointed.Count;
            string name = Rig(g).NameInText;
            h.Out.Value("hits " + name + " " + string.Join(" ", a, 1, a.Length - 1) + (aimed ? " aimed" : " hip"), good * 100f / n);
            Note = name + ": " + good + " of " + n + " hit, " + down + " down, " + used + " rounds, " + Report.Show(away / n) + " m away, needs a lead of " + Report.Show(ahead / n) + " m"
                + (landed.Count > 0 ? "; at 60 m shots go " + Report.Show(mid.x) + " m right, " + Report.Show(mid.y) + " m above the middle, scatter " + Report.Show(Mathf.Sqrt(wide)) : "")
                + (passed.Count > 0 ? "; they pass " + Report.Show(by.z) + " m from the middle of it: " + Report.Show(by.x) + " ahead, " + Report.Show(by.y) + " above; sights off by " + Report.Show(point) + " deg" : "");
        }

        Prey ClayPrey(TrainingRange range, MethodInfo fly, object c, int id)
        {
            FieldInfo at = Field(c.GetType(), "position"), v = Field(c.GetType(), "velocity"), no = Field(c.GetType(), "id"), broken = Field(c.GetType(), "broken"), ground = Field(c.GetType(), "landed");
            bool hit = false;
            return new Prey
            {
                There = delegate { if ((int)no.GetValue(c) == id && (bool)broken.GetValue(c)) hit = true; return (int)no.GetValue(c) == id && !(bool)broken.GetValue(c) && !(bool)ground.GetValue(c); },
                Down = delegate { return hit || (int)no.GetValue(c) == id && (bool)broken.GetValue(c); },
                At = delegate(float t)
                {
                    object[] o = { at.GetValue(c), v.GetValue(c), 1f / 60f };
                    for (; t > 1f / 60f; t -= 1f / 60f) fly.Invoke(range, o);
                    o[2] = Mathf.Max(0f, t);
                    fly.Invoke(range, o);
                    return (Vector3)o[0];
                }
            };
        }
    }
}
