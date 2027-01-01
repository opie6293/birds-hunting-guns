using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // Closes the player's fingers round the grips of the new guns. The game only moves the wrists; its fingers are posed once, for shotgun stocks.
    //
    // A finger is four numbers in gun.json (GunInfo) or on a part in options.json (PartData): [bend, side, bend, side], degrees, first bone then
    // second bone, each measured from the hand and not from the bone before: bend 0 = straight ahead, 90 = across the palm, 180 = back to the
    // wrist; side = toward the thumb. A finger without numbers keeps the game's pose.
    public static class Hands
    {
        static readonly string[] names = { "rightIndex", "rightFingers", "rightThumb", "rightIndexPulled", "leftIndex", "leftFingers", "leftThumb" };
        static readonly FieldInfo[] ofGun = new FieldInfo[7], ofPart = new FieldInfo[7];
        static FieldInfo leftArm, rightArm, viewArms, leftTarget, leftGoal;
        static bool off;
        static GunRig pulledRig;
        static float pulled;

        public static void Install(Harmony h)
        {
            try
            {
                leftArm = Need(AccessTools.Field(typeof(ArmsIK), "left"), "ArmsIK.left");
                rightArm = Need(AccessTools.Field(typeof(ArmsIK), "right"), "ArmsIK.right");
                viewArms = Need(AccessTools.Field(typeof(ViewmodelAnimator), "arms"), "ViewmodelAnimator.arms");
                leftTarget = Need(AccessTools.Field(typeof(ViewmodelAnimator), "leftHandTarget"), "ViewmodelAnimator.leftHandTarget");
                leftGoal = Need(AccessTools.Field(typeof(ViewmodelAnimator), "handTo"), "ViewmodelAnimator.handTo");
                int found = 0;
                for (int i = 0; i < names.Length; i++)
                {
                    ofGun[i] = Numbers(typeof(GunInfo), names[i]);
                    ofPart[i] = Numbers(typeof(PartData), names[i]);
                    if (ofGun[i] != null) found++;
                }
                if (found == 0) { off = true; Plugin.Log.LogWarning("Hands: GunInfo has no finger numbers, the fingers stay as they are."); return; }
                h.Patch(Need(AccessTools.Method(typeof(GunRig), "SetTrigger"), "GunRig.SetTrigger"), null, new HarmonyMethod(typeof(Hands).GetMethod("AfterTrigger")));
                h.Patch(Need(AccessTools.Method(typeof(ArmsIK), "LateUpdate"), "ArmsIK.LateUpdate"), null, new HarmonyMethod(typeof(Hands).GetMethod("AfterArms")));
            }
            catch (Exception e) { off = true; Plugin.Once("hands", e); }     // the guns work without it
        }

        static T Need<T>(T member, string name) where T : class
        {
            if (member == null) throw new MissingMemberException("the game no longer has " + name);
            return member;
        }

        static FieldInfo Numbers(Type t, string name)
        {
            FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            return f != null && f.FieldType == typeof(float[]) ? f : null;
        }

        // the game sets the trigger of the gun in the hands every frame, before the arms
        public static void AfterTrigger(GunRig __instance, float pull) { pulledRig = __instance; pulled = pull; }

        // right after the wrists have been placed, in the same frame
        public static void AfterArms(ArmsIK __instance)
        {
            if (off) return;
            FingerPose p = null;
            try
            {
                p = __instance.GetComponent<FingerPose>();
                if (p == null) { p = __instance.gameObject.AddComponent<FingerPose>(); p.Begin(__instance); }
                p.Step();
            }
            catch (Exception e)
            {
                off = true;
                Plugin.Once("hands", e);
                try { if (p != null) p.Release(); } catch (Exception) { }
            }
        }

        // One finger: two bones that bend. Rotations are always worked out from the pose the game gave them, never from the frame before.
        class Finger
        {
            Transform first, second;
            Quaternion restFirst, restSecond;            // as the game posed them, local
            Quaternion root, inFirst, inSecond;          // at rest, in the hand's frame (forward = fingers, up = out of the palm)
            Quaternion lineFirst, lineSecond;
            Quaternion toFirst, toSecond, pullFirst, pullSecond;
            float side;
            float[] from, fromPulled;
            bool posed, hasPull, touched;

            public static Finger Find(Transform hand, Quaternion axes, float side, string stem)
            {
                Transform a = null, b = null, end = null;
                foreach (Transform t in hand.GetComponentsInChildren<Transform>(true))
                {
                    bool last = t.name.EndsWith("_end", StringComparison.Ordinal);
                    if (t.name.StartsWith(stem + ".", StringComparison.Ordinal) && !last) a = t;
                    else if (t.name.StartsWith(stem + "Tip.", StringComparison.Ordinal)) { if (last) end = t; else b = t; }
                }
                if (a == null || b == null || !b.IsChildOf(a) || a.parent == null) return null;
                Finger f = new Finger();
                f.first = a; f.second = b; f.side = side;
                f.restFirst = a.localRotation; f.restSecond = b.localRotation;
                Quaternion back = Quaternion.Inverse(hand.rotation * axes);
                f.root = back * a.parent.rotation;
                f.inFirst = back * a.rotation; f.inSecond = back * b.rotation;
                f.lineFirst = Along(back * (b.position - a.position));
                f.lineSecond = Along(back * (end != null ? end.position - b.position : b.up));    // these bones lie along their own Y
                return f;
            }

            // a bone's direction and the way it bends
            static Quaternion Along(Vector3 d) { return Line(d.normalized, Mathf.Atan2(d.y, d.z)); }
            static Quaternion Line(Vector3 d, float bend) { return Quaternion.LookRotation(d, new Vector3(0f, Mathf.Cos(bend), -Mathf.Sin(bend))); }

            Quaternion Line(float bend, float toThumb)
            {
                bend *= Mathf.Deg2Rad; toThumb *= Mathf.Deg2Rad;
                float c = Mathf.Cos(toThumb);
                return Line(new Vector3(side * Mathf.Sin(toThumb), c * Mathf.Sin(bend), c * Mathf.Cos(bend)), bend);
            }

            void Work(float[] n, out Quaternion one, out Quaternion two)
            {
                Quaternion a = Line(n[0], n[1]) * Quaternion.Inverse(lineFirst) * inFirst, b = Line(n[2], n[3]) * Quaternion.Inverse(lineSecond) * inSecond;
                one = Quaternion.Inverse(root) * a;
                two = Quaternion.Inverse(a) * b;
            }

            public void Aim(float[] n, float[] whenPulled)
            {
                if (ReferenceEquals(n, from) && ReferenceEquals(whenPulled, fromPulled)) return;
                from = n; fromPulled = whenPulled;
                posed = n != null; hasPull = posed && whenPulled != null;
                if (posed) Work(n, out toFirst, out toSecond);
                if (hasPull) Work(whenPulled, out pullFirst, out pullSecond);
            }

            public void Set(float amount, float pull)
            {
                if (first == null || second == null) return;
                if (!posed || amount <= 0f) { Rest(); return; }
                Quaternion a = toFirst, b = toSecond;
                if (hasPull && pull > 0f) { a = Quaternion.Slerp(a, pullFirst, pull); b = Quaternion.Slerp(b, pullSecond, pull); }
                first.localRotation = Quaternion.Slerp(restFirst, a, amount);
                second.localRotation = Quaternion.Slerp(restSecond, b, amount);
                touched = true;
            }

            public void Rest()
            {
                if (!touched) return;
                touched = false;
                if (first != null) first.localRotation = restFirst;
                if (second != null) second.localRotation = restSecond;
            }
        }

        // Sits next to the ArmsIK of the player's own arms. Other hunters' bodies have no ArmsIK.
        class FingerPose : MonoBehaviour
        {
            const float Near = 0.012f, Far = 0.060f;     // the left hand lets go between these distances from its place on the gun, metres
            const float Speed = 9f;                      // closing and opening, per second
            ViewmodelAnimator view;
            Transform leftAt;
            readonly Finger[] right = new Finger[3], left = new Finger[3];
            readonly float[][] want = new float[7][], shown = new float[7][];
            GunRig rig;
            GunVisual gun;
            ActionRig action;
            float again, rightAmount, leftAmount;

            public void Begin(ArmsIK arms)
            {
                ViewmodelAnimator v = arms.GetComponentInParent<ViewmodelAnimator>();
                if (v == null) v = FindFirstObjectByType<ViewmodelAnimator>();
                if (v == null || !ReferenceEquals(viewArms.GetValue(v), arms)) return;           // not the player's own arms
                leftAt = leftTarget.GetValue(v) as Transform;
                Find(rightArm.GetValue(arms) as ArmsIK.Arm, 1f, right);
                Find(leftArm.GetValue(arms) as ArmsIK.Arm, -1f, left);
                view = v;
            }

            static void Find(ArmsIK.Arm arm, float side, Finger[] f)
            {
                if (arm == null || arm.hand == null) return;
                f[0] = Finger.Find(arm.hand, arm.handAxes, side, "Index");
                f[1] = Finger.Find(arm.hand, arm.handAxes, side, "DoubleFingers");
                f[2] = Finger.Find(arm.hand, arm.handAxes, side, "Thumb");
                for (int i = 0; i < 3; i++) if (f[i] == null) Plugin.Log.LogWarning("Hands: a finger was not found (" + (side > 0f ? "right " : "left ") + i + "), it stays as it is.");
            }

            public void Step()
            {
                if (view == null) return;
                GunRig now = view.Rig;
                if (now == null) { rig = null; Release(); return; }
                if (now != rig || Time.unscaledTime >= again)            // parts can be swapped while the gun is held
                {
                    again = Time.unscaledTime + 0.3f;
                    if (now != rig) { rig = now; gun = now.GetComponent<GunVisual>(); action = now.GetComponent<ActionRig>(); }
                    Look();
                }
                bool holdsRight = want[0] != null || want[1] != null || want[2] != null, holdsLeft = want[4] != null || want[5] != null || want[6] != null;
                float near = 0f;
                // on its way to the magazine, the slide or the pouch the hand is open; it closes as it comes back
                if (holdsLeft && leftAt != null && rig.foreEndGrip != null && ReferenceEquals(leftGoal.GetValue(view), rig.foreEndGrip))
                    near = Mathf.Clamp01(Mathf.InverseLerp(Far, Near, Vector3.Distance(leftAt.position, rig.foreEndGrip.position)));
                float step = Time.deltaTime * Speed;
                bool away = action != null && action.HandAway;           // at the lever, the bolt or the string
                rightAmount = Mathf.MoveTowards(rightAmount, holdsRight && !away ? 1f : 0f, step);
                leftAmount = Mathf.MoveTowards(leftAmount, near, step);
                // numbers that are gone stay in use until the hand has opened
                if (holdsRight || rightAmount <= 0f) for (int i = 0; i < 4; i++) shown[i] = want[i];
                if (holdsLeft || leftAmount <= 0f) for (int i = 4; i < 7; i++) shown[i] = want[i];
                float pull = pulledRig == rig ? Mathf.Clamp01(pulled) : 0f;
                Put(right, 0, rightAmount, shown[3], pull);
                Put(left, 4, leftAmount, null, 0f);
            }

            void Put(Finger[] f, int first, float amount, float[] whenPulled, float pull)
            {
                amount = Mathf.SmoothStep(0f, 1f, amount);
                for (int i = 0; i < 3; i++)
                {
                    if (f[i] == null) continue;
                    f[i].Aim(shown[first + i], i == 0 ? whenPulled : null);
                    f[i].Set(amount, i == 0 ? pull : 0f);
                }
            }

            // whose numbers count: the part that decides where a hand goes also decides how it closes (see GunVisual.Fit)
            void Look()
            {
                for (int i = 0; i < 7; i++) want[i] = null;
                if (gun == null || gun.Gun == null || gun.Gun.Info == null) return;
                PartData held = gun.Gun.Part("Stock");
                if (held == null || !PackGun.Has(held.rightHand)) held = gun.Gun.Part("Grip");
                Read(0, 4, held != null && PackGun.Has(held.rightHand) ? held : null);
                PartData fore = gun.Gun.Part("Foregrip");
                Read(4, 7, fore != null && PackGun.Has(fore.foreEndGrip) ? fore : null);
            }

            void Read(int from, int to, PartData part)
            {
                for (int i = from; i < to; i++)
                {
                    FieldInfo f = part != null ? ofPart[i] : ofGun[i];
                    float[] n = f != null ? f.GetValue(part != null ? (object)part : gun.Gun.Info) as float[] : null;
                    want[i] = n != null && n.Length == 4 ? n : null;
                }
            }

            public void Release()
            {
                for (int i = 0; i < 3; i++) { if (right[i] != null) right[i].Rest(); if (left[i] != null) left[i].Rest(); }
                rightAmount = leftAmount = 0f;
            }

            void OnDisable() { Release(); }
        }
    }
}
