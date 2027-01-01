using System;
using System.Collections.Generic;
using UnityEngine;

namespace HuntGuns
{
    // Moves what the game's own three actions cannot: a lever, a turning bolt, a cylinder, spinning barrels, a bowstring, a ramrod.
    // Sits on our guns and on the shop's copies of them. Public fields go along when the shop copies a gun; private ones start afresh.
    public class ActionRig : MonoBehaviour
    {
        public enum Kinds { None, Lever, Bolt, Revolver, Spin, Crossbow, Muzzle }

        public string id;
        public GunRig rig;
        public Transform visual, lever, bolt, crane, cylinder, hammer, barrels, limbLeft, limbRight, stringLeft, stringRight, arrow, rod;
        public Transform port, second, onHandle;     // where the hands go: left, left, right
        public Transform[] seated = new Transform[0];// the rounds in an open cylinder
        public bool ownRod, ownArrow;                // made here: the model has none
        public Vector3 rodRest;                      // front end of the ramrod in its place

        GunInfo info;
        Kinds kind;
        readonly Dictionary<Transform, Vector3> rests = new Dictionary<Transform, Vector3>();
        readonly Dictionary<string, Transform> things = new Dictionary<string, Transform>();
        bool live, fresh = true;
        float amount;                                // 0 closed, 1 fully open
        float open, wantOpen, hand, wantHand, pace = 1f;
        float since = 100f, up, spin, angle, chamber, wantChamber, drawn = 1f, asked = -10f, atWork;
        float tilt;                                  // 0 held as always, 1 tipped to work it
        bool cocked, held, away, humming;
        Vector3 gripAt, portRest, secondRest, handleRest, tip;
        Quaternion gripTurn, portTurn, secondTurn, handleTurn = Quaternion.identity;
        Transform carried;
        Vector3 heldAt;
        Quaternion heldTurn;
        int layer;

        public GunInfo Info { get { if (info == null) { info = Actions.InfoOf(id); kind = KindOf(info); } return info; } }
        public Kinds Kind { get { return Info != null ? kind : Kinds.None; } }
        ActionInfo Work { get { return Info.work; } }

        public static Kinds KindOf(GunInfo i)
        {
            if (i == null || i.work == null) return Kinds.None;
            switch (i.action)
            {
                case "lever": return Kinds.Lever;
                case "bolt": return Kinds.Bolt;
                case "revolver": return Kinds.Revolver;
                case "spin": return Kinds.Spin;
                case "crossbow": return Kinds.Crossbow;
                case "muzzle": return Kinds.Muzzle;
                default: return Kinds.None;
            }
        }

        // ---- putting it together

        // null for guns that work like the gun they are built on
        public static ActionRig Add(GunRig rig, Transform visual, GunInfo i)
        {
            if (string.IsNullOrEmpty(i.action)) return null;
            if (KindOf(i) == Kinds.None) { Plugin.Log.LogWarning(i.name + ": unknown action \"" + i.action + "\" or no \"work\", it works like its base gun"); return null; }
            ActionRig a = rig.gameObject.AddComponent<ActionRig>();
            a.id = i.id; a.rig = rig; a.visual = visual;
            Actions.Forget();
            ActionInfo w = i.work;
            Vector3 pivot = PackGun.V(w.pivot, Vector3.zero);
            switch (a.Kind)
            {
                case Kinds.Lever: a.lever = a.Holder("Lever", visual, pivot); break;
                case Kinds.Bolt: a.bolt = a.Holder("Bolt", visual, pivot); break;
                case Kinds.Revolver: a.crane = a.Holder("Crane", visual, pivot); break;
                case Kinds.Spin: a.barrels = a.Holder("Barrels", visual, pivot); break;
            }
            if (PackGun.Has(w.hand)) a.onHandle = MagazineRig.Anchor(rig, a.lever != null ? a.lever : a.bolt != null ? a.bolt : rig.transform, "Right Hand At Work", PackGun.V(w.hand), PackGun.V(w.handForward, Vector3.forward), PackGun.V(w.handPalm, Vector3.left));
            if (PackGun.Has(w.load)) a.port = MagazineRig.Anchor(rig, rig.transform, "Left Hand Loading", PackGun.V(w.load), PackGun.V(w.loadForward, Vector3.forward), PackGun.V(w.loadPalm, Vector3.up));
            if (PackGun.Has(w.second)) a.second = MagazineRig.Anchor(rig, rig.transform, "Left Hand At Work", PackGun.V(w.second), PackGun.V(w.secondForward, Vector3.forward), PackGun.V(w.secondPalm, Vector3.up));
            if (a.port != null) { a.portRest = a.port.localPosition; a.portTurn = a.port.localRotation; }
            if (a.second != null) { a.secondRest = a.second.localPosition; a.secondTurn = a.second.localRotation; }
            if (a.onHandle != null) { a.handleRest = a.onHandle.localPosition; a.handleTurn = Quaternion.Inverse(rig.transform.rotation) * a.onHandle.rotation; }
            return a;
        }

        Transform Holder(string name, Transform on, Vector3 at)
        {
            Transform t = new GameObject(name + " Holder").transform;
            t.SetParent(on, false);
            Vector3 from;
            rests.TryGetValue(on, out from);
            t.localPosition = at - from;
            rests[t] = at;
            return t;
        }

        // what this part hangs on, null = it does not move
        public Transform ParentOf(GunPart p)
        {
            string n = p.Name;
            switch (Kind)
            {
                case Kinds.Lever: if (PackGun.Role(n, "Lever")) return lever; break;
                case Kinds.Bolt: if (PackGun.Role(n, "Bolt")) return bolt; break;
                case Kinds.Revolver:
                    if (PackGun.Role(n, "Crane")) return crane;
                    if (PackGun.Role(n, "Cylinder") || PackGun.Role(n, "Ejector")) { if (cylinder == null) cylinder = Holder("Cylinder", crane, p.Pivot); return cylinder; }
                    break;
                case Kinds.Spin: if (PackGun.Role(n, "Barrels") || PackGun.Role(n, "Barrel")) return barrels; break;
                case Kinds.Crossbow:
                    if (PackGun.Role(n, "LimbLeft")) { if (limbLeft == null) limbLeft = Holder("Left Limb", visual, p.Pivot); return limbLeft; }
                    if (PackGun.Role(n, "LimbRight")) { if (limbRight == null) limbRight = Holder("Right Limb", visual, p.Pivot); return limbRight; }
                    if (PackGun.Role(n, "Arrow")) { if (arrow == null) arrow = Holder("Arrow", visual, p.Pivot); return arrow; }
                    break;
                case Kinds.Muzzle: if (PackGun.Role(n, "Ramrod")) { if (rod == null) { rod = Holder("Ramrod", visual, p.Pivot); rodRest = tip = p.Pivot; } return rod; } break;
            }
            if (PackGun.Role(n, "Hammer") && Work.hammer != null && Work.hammer.Length == 2) { if (hammer == null) hammer = Holder("Hammer", visual, p.Pivot); return hammer; }
            return null;
        }

        public Vector3 RestOf(Transform holder)
        {
            Vector3 at;
            return holder != null && rests.TryGetValue(holder, out at) ? at : Vector3.zero;
        }

        // after the parts were put on: what the model does not have is made here
        public void Dressed(int on)
        {
            layer = on;
            ActionInfo w = Work;
            if (kind == Kinds.Crossbow && stringLeft == null && PackGun.Has(w.stringLeft) && PackGun.Has(w.stringRight) && PackGun.Has(w.stringRest) && PackGun.Has(w.stringDrawn))
            {
                stringLeft = Shapes.Thing("String", visual, Shapes.Rod(0.5f, 1f), Rounds.Paint("string", new Color(0.05f, 0.05f, 0.06f, 1f), 0f, 0.35f), layer);
                stringRight = Shapes.Thing("String", visual, Shapes.Rod(0.5f, 1f), Rounds.Paint("string", new Color(0.05f, 0.05f, 0.06f, 1f), 0f, 0.35f), layer);
            }
            if (kind == Kinds.Crossbow && arrow == null && PackGun.Has(w.round))
            {
                GameObject made = PropModel.Make("bolt", visual, layer);
                if (made != null) { arrow = made.transform; ownArrow = true; arrow.localPosition = PackGun.V(w.round) + PackGun.V(w.push, Vector3.zero); }
            }
            if (kind == Kinds.Muzzle && rod == null && w.strokes > 0)
            {
                rod = Holder("Ramrod", visual, new Vector3(0f, -0.03f, PackGun.V(Info.muzzle, Vector3.forward * 0.5f).z - 0.01f));
                rodRest = tip = rod.localPosition;
                ownRod = true;
                Transform stick = Shapes.Thing("Rod", rod, Shapes.Rod(0.0042f, w.rodLength), Rounds.Paint("rod", new Color(0.16f, 0.09f, 0.05f, 1f), 0f, 0.4f), layer);
                stick.localPosition = new Vector3(0f, 0f, -0.5f * w.rodLength);
                rod.gameObject.SetActive(false);
            }
            if (kind == Kinds.Revolver && seated.Length == 0 && cylinder != null && w.ring != null && w.ring.Length == 2 && Info.cartridge != null && Info.cartridge.Length == 6)
            {
                seated = new Transform[Mathf.Clamp(w.chambers, 1, 12)];
                for (int i = 0; i < seated.Length; i++)
                {
                    seated[i] = Shapes.Cartridge(Info.cartridge, cylinder, layer);
                    seated[i].localPosition = Chamber(i) - RestOf(cylinder) + new Vector3(0f, 0f, Info.cartridge[5] * 0.0005f);
                    seated[i].gameObject.SetActive(false);
                }
            }
            Show(amount);
        }

        // rear end of a chamber, the cylinder closed
        Vector3 Chamber(int i)
        {
            float turn = (0.25f + i / (float)Mathf.Max(1, Work.chambers)) * Mathf.PI * 2f;
            Vector3 c = RestOf(cylinder);
            return new Vector3(c.x + Mathf.Cos(turn) * Work.ring[0], c.y + Mathf.Sin(turn) * Work.ring[0], Work.ring[1]);
        }

        // where the right hand belongs, every time the parts were changed
        public void Grip()
        {
            if (rig.rightHandTarget == null) return;
            gripAt = rig.transform.InverseTransformPoint(rig.rightHandTarget.position);
            gripTurn = Quaternion.Inverse(rig.transform.rotation) * rig.rightHandTarget.rotation;
        }

        // ---- while it is held

        void OnEnable()
        {
            GunVisual v = GetComponent<GunVisual>();
            live = v != null && v.Gun != null;           // a copy does not know its gun
            fresh = true;
        }

        void OnDisable()
        {
            if (!live) return;
            spin = 0f; asked = -10f;
            if (humming) { humming = false; Sounds.Hum(null, null, 0f); }
            held = false;
            Tidy();
        }

        // Everything a reload or a stroke has moved goes back. A crossbow that was drawn stays drawn.
        public void Tidy()
        {
            Drop();
            Anchors();
            open = wantOpen = hand = wantHand = 0f;
            if (rod != null) { tip = rodRest; rod.localPosition = tip; if (ownRod) rod.gameObject.SetActive(false); }
            Right();
        }

        // given up half way: lever and bolt close at their own pace
        public void GiveUp()
        {
            Drop();
            wantOpen = 0f; pace = 1.3f;
            wantHand = open > 0.02f ? 1f : 0f;
            if (rod != null && ownRod) rod.gameObject.SetActive(false);
            if (rod != null) { tip = rodRest; rod.localPosition = tip; }
        }

        public void Anchors()
        {
            if (port != null) { port.localPosition = portRest; port.localRotation = portTurn; }
            if (second != null) { second.localPosition = secondRest; second.localRotation = secondTurn; }
            if (onHandle != null) onHandle.localPosition = handleRest;
        }

        static int Loaded { get { HunterProfile p = HuntEconomy.Instance != null ? HuntEconomy.Instance.Player : null; return p != null ? p.GunShells : 0; } }

        // every picture, after the game has moved its own action
        public void Tick(ViewmodelAnimator view, float dt)
        {
            int rounds = Loaded;
            since += dt;
            if (fresh) { fresh = false; since = 100f; cocked = rounds > 0; up = cocked ? 1f : 0f; held = false; drawn = rounds > 0 ? 1f : 0f; Tidy(); }
            bool busy = view.IsReloading;
            switch (Kind)
            {
                case Kinds.Lever:
                case Kinds.Bolt:
                    float toOpen = Mathf.Max(0.02f, Work.open), toClose = Mathf.Max(0.02f, Work.close);
                    if (!busy && Time.time > atWork) wantOpen = 0f;       // the stroke was cut off: the hunter died
                    open = Mathf.MoveTowards(open, wantOpen, dt * pace / (wantOpen > open ? toOpen : toClose));
                    if (wantOpen <= 0f && open <= 0f && !busy && Time.time > atWork) wantHand = 0f;       // after a reload that was given up
                    hand = Mathf.MoveTowards(hand, wantHand, dt * pace / Mathf.Max(0.02f, wantHand > hand ? Work.reach : Work.back));
                    rig.SetAction(Mathf.SmoothStep(0f, 1f, open));
                    tilt = Mathf.MoveTowards(tilt, !busy && (open > 0f || wantOpen > 0f || wantHand > 0f) ? 1f : 0f, dt * pace / 0.16f);
                    if (tilt > 0f) Lean(view);
                    break;
                case Kinds.Revolver:
                    // the thumb cocks it for the next shot, and that turns the cylinder
                    if (!cocked && !busy && rounds > 0 && since > 0.10f) { cocked = true; wantChamber += 360f / Mathf.Max(1, Work.chambers); Sounds.Hands(Actions.GunOf(view), "hammer"); }
                    up = Mathf.MoveTowards(up, cocked ? 1f : 0f, dt / (cocked ? 0.11f : 0.012f));
                    chamber = Mathf.MoveTowards(chamber, wantChamber, dt * 360f / Mathf.Max(1, Work.chambers) / 0.11f);
                    if (chamber >= 360f) { chamber -= 360f; wantChamber -= 360f; }
                    break;
                case Kinds.Spin:
                    bool on = Time.time - asked < 0.12f + dt;
                    spin = Mathf.MoveTowards(spin, on ? 1f : 0f, dt / Mathf.Max(0.05f, on ? Work.spinUp : Work.spinDown));
                    angle = Mathf.Repeat(angle + spin * Work.spinSpeed * dt, 360f);
                    if (spin > 0f || humming) { humming = spin > 0f; Sounds.Hum(Actions.GunOf(view), Info, spin); }
                    break;
                case Kinds.Crossbow:
                    if (!busy && since > 0.3f) { if (rounds > 0) held = true; if (held) drawn = 1f; }     // loaded some other way
                    if (!held && !busy) drawn = Mathf.MoveTowards(drawn, 0f, dt / 0.02f);
                    hand = Mathf.MoveTowards(hand, wantHand, dt * pace / Mathf.Max(0.02f, wantHand > hand ? Work.reach : Work.back));
                    if (!busy) wantHand = 0f;
                    break;
                case Kinds.Muzzle:
                    if (!cocked && !busy && rounds > 0 && since > 0.3f) cocked = true;
                    up = Mathf.MoveTowards(up, cocked ? 1f : 0f, dt / (cocked ? 0.14f : 0.02f));
                    break;
            }
            if (Kind != Kinds.Lever && Kind != Kinds.Bolt) Show(amount);
            Right();
        }

        // the game places the gun anew for every picture, just before this
        void Lean(ViewmodelAnimator view)
        {
            Transform weapon = Actions.WeaponOf(view);
            if (weapon == null || !PackGun.Has(Work.lean) || !PackGun.Has(Work.leanTurn)) return;
            float much = Mathf.SmoothStep(0f, 1f, tilt) * Mathf.Lerp(1f, 0.33f, Actions.AimOf(view));
            weapon.localPosition += PackGun.V(Work.lean) * much;
            weapon.localRotation *= Quaternion.Euler(PackGun.V(Work.leanTurn) * much);
        }

        const float Fingers = 0.085f;                // from the wrist to what the fingers hold

        // the left hand has just been placed: what it carries goes along
        public void Follow(Transform leftHand)
        {
            if (carried != null && leftHand != null) carried.SetPositionAndRotation(leftHand.position + leftHand.rotation * heldAt, leftHand.rotation * heldTurn);
        }

        void Right()
        {
            if (hand <= 0f && !away || onHandle == null || rig.rightHandTarget == null) return;
            away = hand > 0f;
            Transform body = rig.transform;
            Vector3 grip = body.TransformPoint(gripAt);
            if (!away) { rig.rightHandTarget.SetPositionAndRotation(grip, body.rotation * gripTurn); return; }
            float t = Mathf.SmoothStep(0f, 1f, hand);
            Quaternion on = Quaternion.Slerp(body.rotation * handleTurn, onHandle.rotation, Work.follow);
            // the fingers stay on the handle, the wrist turns about them
            Vector3 wrist = onHandle.position + onHandle.forward * Fingers - on * Vector3.forward * Fingers;
            // round the stock, not through it
            rig.rightHandTarget.SetPositionAndRotation(Vector3.Lerp(grip, wrist, t) + body.right * (Mathf.Sin(t * Mathf.PI) * 0.02f), Quaternion.Slerp(body.rotation * gripTurn, on, t));
        }

        public bool Busy { get { return open > 0f || hand > 0f || carried != null; } }
        public bool HandAway { get { return hand > 0.1f || wantHand > 0f; } }

        // ---- what it looks like: 0 closed, 1 open. Called by every GunRig.SetAction, in the hands, online and in the shop.

        public void Show(float now)
        {
            amount = now;
            ActionInfo w = Work;
            switch (Kind)
            {
                case Kinds.Lever:
                    if (lever != null) lever.localRotation = Quaternion.Euler(w.turn * now, 0f, 0f);
                    if (!cocked) { up = Mathf.Max(up, Mathf.Clamp01(now / 0.6f)); cocked = now >= 0.6f; }  // the bolt going back cocks it
                    break;
                case Kinds.Bolt:
                    float share = Mathf.Clamp(w.share, 0.05f, 0.95f);
                    if (bolt == null) break;
                    bolt.localRotation = Quaternion.Euler(0f, 0f, w.turn * Mathf.SmoothStep(0f, 1f, now / share));
                    bolt.localPosition = RestOfBolt() + rig.actionTravel * Mathf.SmoothStep(0f, 1f, (now - share) / (1f - share));
                    break;
                case Kinds.Revolver:
                    if (crane != null) crane.localRotation = Quaternion.Euler(0f, 0f, w.turn * now);
                    if (cylinder != null) cylinder.localRotation = Quaternion.Euler(0f, 0f, chamber);
                    bool see = now <= 0.02f || full || !live;
                    for (int i = 0; i < seated.Length; i++) if (seated[i] != null && seated[i].gameObject.activeSelf != see) seated[i].gameObject.SetActive(see);
                    break;
                case Kinds.Spin:
                    if (barrels != null) barrels.localRotation = Quaternion.Euler(0f, 0f, live ? angle : 60f * now);
                    break;
                case Kinds.Crossbow:
                    Bow(live ? drawn : 1f - now);
                    bool lies = live ? laid || Loaded > 0 && since > 0.1f : now < 0.05f;
                    if (arrow != null && arrow.gameObject.activeSelf != lies) arrow.gameObject.SetActive(lies);
                    break;
                case Kinds.Muzzle:
                    if (!live) up = 1f - now;
                    break;
            }
            if (hammer != null) hammer.localRotation = Quaternion.Euler(Mathf.Lerp(w.hammer[1], w.hammer[0], up), 0f, 0f);
        }

        Vector3 RestOfBolt() { return PackGun.V(Work.pivot, Vector3.zero); }

        bool full, laid;                                 // rounds in the open cylinder; a bolt lies on the crossbow

        // the limbs bend, and the string runs from their tips to its middle
        void Bow(float back)
        {
            ActionInfo w = Work;
            float bend = w.limb != null && w.limb.Length == 2 ? Mathf.Lerp(w.limb[1], w.limb[0], back) : 0f;
            Quaternion left = Quaternion.Euler(0f, bend, 0f), right = Quaternion.Euler(0f, -bend, 0f);
            if (limbLeft != null) limbLeft.localRotation = left;
            if (limbRight != null) limbRight.localRotation = right;
            if (stringLeft == null || stringRight == null) return;
            Vector3 middle = Nock(back);
            String(stringLeft, limbLeft, left, PackGun.V(w.stringLeft), middle);
            String(stringRight, limbRight, right, PackGun.V(w.stringRight), middle);
        }

        void String(Transform line, Transform limb, Quaternion bend, Vector3 end, Vector3 middle)
        {
            if (limb != null) end = limb.localPosition + bend * (end - limb.localPosition);
            Vector3 way = middle - end;
            if (way.sqrMagnitude < 1e-6f) return;
            line.localPosition = (end + middle) * 0.5f;
            line.localRotation = Quaternion.LookRotation(way);
            line.localScale = new Vector3(Work.stringWidth, Work.stringWidth, way.magnitude);
        }

        Vector3 Nock(float back) { return Vector3.Lerp(PackGun.V(Work.stringRest, Vector3.zero), PackGun.V(Work.stringDrawn, Vector3.zero), back); }

        // ---- what happens to it

        public void Fired()
        {
            since = 0f;
            cocked = false; up = 0f;
            held = laid = false;
            if (Kind == Kinds.Crossbow) Show(amount);
        }

        // a click on an empty gun
        public void Clicked() { if (Loaded == 0) cocked = false; }

        public void Ask() { asked = Time.time; }
        public bool AtSpeed { get { return spin >= 0.985f; } }

        public void Cock() { if (!cocked) { cocked = true; } }
        public bool Cocked { get { return cocked; } }

        // ---- lever and bolt

        // seconds from the shot's pumpDelay to the hand being back on the grip
        public float CycleTime { get { ActionInfo w = Work; return w.reach + w.open + w.dwell + w.close + w.back; } }

        // for so long the lever or the bolt is being worked, and nothing else moves the hand
        public void AtWork(float seconds) { atWork = Time.time + seconds; }
        public void HandTo(bool handle, float speed) { wantHand = handle ? 1f : 0f; pace = Mathf.Max(0.1f, speed); }
        public void OpenTo(float to, float speed) { wantOpen = to; pace = Mathf.Max(0.1f, speed); }
        public float HandOut { get { return hand; } }

        // ---- crossbow: both hands pull the string back

        public bool StringHeld { get { return held; } }
        public void Draw(float back)
        {
            drawn = back;
            Vector3 by = Nock(back) - Nock(0f);
            if (second != null) second.localPosition = secondRest + by;
            if (onHandle != null) onHandle.localPosition = handleRest + by;
        }
        public void HoldString() { held = true; drawn = 1f; }
        public void Lay() { laid = true; }

        // ---- cylinder and ramrod

        public void Fill(bool withRounds) { full = withRounds; }
        public Transform Cylinder { get { return cylinder != null ? cylinder : crane; } }

        public Vector3 Tip
        {
            get { return tip; }
            set
            {
                tip = value;
                if (rod != null) { rod.localPosition = tip; if (!rod.gameObject.activeSelf) rod.gameObject.SetActive(true); }
                if (second != null) second.localPosition = secondRest + (tip - rodRest);
            }
        }

        // ---- what the left hand carries

        // From here on the thing is in the hand, held so that it is exactly in its place (rig space) once the hand is at the anchor.
        public void Carry(Transform thing, Transform anchor, Vector3 at, Quaternion turn)
        {
            Carry(thing, anchor, rig.transform.TransformPoint(at), rig.transform.rotation * turn, true);
        }

        public void Carry(Transform thing, Transform anchor, Vector3 place, Quaternion way, bool world)
        {
            Drop();
            if (thing == null || anchor == null) return;
            heldAt = Quaternion.Inverse(anchor.rotation) * (place - anchor.position);
            heldTurn = Quaternion.Inverse(anchor.rotation) * way;
            carried = thing;
            thing.gameObject.SetActive(true);
        }

        public void Drop()
        {
            if (carried != null) carried.gameObject.SetActive(false);
            carried = null;
        }

        // Made when first needed: "round", "clip", "loader", "powder", "shot", "bolt"
        public Transform Thing(string name)
        {
            Transform t;
            if (things.TryGetValue(name, out t) && t != null) return t;
            float[] c = Info.cartridge;
            t = new GameObject("In Hand " + name).transform;
            t.SetParent(rig.transform, false);
            t.gameObject.layer = layer;
            bool brass = c != null && c.Length == 6;
            if (name == "round" && brass) Shapes.Cartridge(c, t, layer);
            else if (name == "clip" && brass)
            {
                int n = Mathf.Clamp(Work.clip, 1, 12);
                float step = c[0] * 0.00205f;
                for (int i = 0; i < n; i++) Shapes.Cartridge(c, t, layer).localPosition = new Vector3(0f, (i - 0.5f * (n - 1)) * step, 0f);
                Transform strip = Shapes.Thing("Clip", t, Ammo.Cube(), Rounds.Paint("steel", new Color(0.30f, 0.31f, 0.33f, 1f), 1f, 0.55f), layer);
                strip.localPosition = new Vector3(0f, 0f, c[5] * -0.0005f + 0.001f);
                strip.localScale = new Vector3(c[0] * 0.0022f, step * (n + 0.2f), 0.0035f);
            }
            else if (name == "loader" && brass && cylinder != null)
            {
                GunVisual v = rig.GetComponent<GunVisual>();
                GunModel from = null;
                List<GunPart> own = v != null && v.Gun != null ? v.Gun.PartsOf("Speedloader", out from) : new List<GunPart>();
                bool full = false;                                                     // the model's own, with its rounds in it
                foreach (GunPart p in own)
                {
                    Material[] look = new Material[p.MaterialIds.Length];
                    for (int i = 0; i < look.Length; i++) look[i] = from.MaterialFor(p.MaterialIds[i], v.Material);
                    Shapes.Thing("Speedloader", t, p.Mesh, null, layer).GetComponent<MeshRenderer>().sharedMaterials = look;
                    full |= p.High.z - p.Pivot.z > 0.015f;
                }
                if (!full) for (int i = 0; i < Work.chambers; i++) Shapes.Cartridge(c, t, layer).localPosition = Chamber(i) - RestOf(cylinder) + new Vector3(0f, 0f, c[5] * 0.0005f - Work.ring[1] + RestOf(cylinder).z);
                if (own.Count == 0)
                {
                    Material black = Rounds.Paint("black", new Color(0.06f, 0.06f, 0.07f, 1f), 0.1f, 0.45f);
                    Shapes.Thing("Speedloader", t, Shapes.Rod(Work.ring[0] + 0.005f, 0.010f), black, layer).localPosition = new Vector3(0f, 0f, -0.006f);
                    Shapes.Thing("Knob", t, Shapes.Rod(0.007f, 0.016f), black, layer).localPosition = new Vector3(0f, 0f, -0.018f);
                }
            }
            else if (name == "powder") Shapes.Thing("Powder", t, Shapes.Rod(0.010f, 0.075f), Rounds.Paint("paper", new Color(0.74f, 0.66f, 0.50f, 1f), 0f, 0.15f), layer);
            else if (name == "shot") Shapes.Thing("Shot", t, Shapes.Rod(0.013f, 0.050f), Rounds.Paint("leather", new Color(0.34f, 0.20f, 0.11f, 1f), 0f, 0.25f), layer);
            else if (name == "bolt")
            {
                GameObject made = PropModel.Make("bolt", t, layer);
                if (made == null && arrow != null)                                     // the one that lies on the gun, once more
                {
                    made = Instantiate(arrow.gameObject, t, false);
                    made.transform.localPosition = Vector3.zero;
                    made.transform.localRotation = Quaternion.identity;
                    made.SetActive(true);
                }
            }
            t.gameObject.SetActive(false);
            things[name] = t;
            return t;
        }

        // the middle of the thing in its place, and the way it is pushed from there
        public Vector3 RoundAt { get { return PackGun.V(Work.round, PackGun.V(Info.loadingPort, Vector3.zero)); } }
        public Vector3 Push { get { return PackGun.V(Work.push, new Vector3(0f, 0f, 0.02f)); } }
    }

    // Small things that need no model: cartridges, a clip, a bowstring, a ramrod.
    static class Shapes
    {
        static readonly Dictionary<string, Mesh> meshes = new Dictionary<string, Mesh>();

        public static Transform Thing(string name, Transform on, Mesh mesh, Material material, int layer)
        {
            GameObject go = new GameObject(name);
            go.layer = layer;
            go.transform.SetParent(on, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            Material[] own = new Material[mesh.subMeshCount];
            for (int i = 0; i < own.Length; i++) own[i] = material;
            go.AddComponent<MeshRenderer>().sharedMaterials = own;
            return go.transform;
        }

        // a round stick along Z, its middle at zero, metres
        public static Mesh Rod(float radius, float length)
        {
            string key = "rod/" + radius + "/" + length;
            Mesh m;
            if (meshes.TryGetValue(key, out m) && m != null) return m;
            float h = 500f * length, r = radius * 1000f;
            return meshes[key] = Turned(key, new float[][] { new float[] { -h, -h, -h, h, h, h } }, new float[][] { new float[] { 0f, r, r, r, r, 0f } });
        }

        // a whole cartridge, its middle at zero, the bullet towards +Z; sizes as in GunInfo.cartridge
        public static Transform Cartridge(float[] c, Transform on, int layer)
        {
            string key = "round/" + c[0] + "/" + c[1] + "/" + c[2] + "/" + c[3] + "/" + c[4] + "/" + c[5];
            Mesh m;
            if (!meshes.TryGetValue(key, out m) || m == null)
            {
                float rim = c[0], mouth = c[3], length = c[4], all = c[5], body = Mathf.Lerp(rim, mouth, 0.35f), h = all * 0.5f;
                float[] z = { 0f, 0f, 1.4f, 1.4f, 2.5f, 2.9f, c[1], c[2], length }, r = { 0f, rim, rim, rim * 0.86f, rim * 0.86f, rim, body, mouth, mouth };
                float[] z2 = new float[8], r2 = new float[8];
                for (int i = 0; i < 8; i++)
                {
                    float t = i / 7f;
                    z2[i] = Mathf.Lerp(length, all, t) - h;
                    r2[i] = mouth * 0.93f * Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow(t, 2.2f)));
                }
                for (int i = 0; i < z.Length; i++) z[i] -= h;
                meshes[key] = m = Turned(key, new float[][] { z, z2 }, new float[][] { r, r2 });
            }
            Transform made = Thing("Cartridge", on, m, Rounds.BrassMaterial, layer);
            made.GetComponent<MeshRenderer>().sharedMaterials = new Material[] { Rounds.BrassMaterial, Rounds.Paint("copper", new Color(0.72f, 0.40f, 0.26f, 1f), 1f, 0.62f) };
            return made;
        }

        // turned on a lathe about Z, millimetres; each outline is a submesh
        static Mesh Turned(string name, float[][] z, float[][] r)
        {
            const int around = 14;
            List<Vector3> v = new List<Vector3>();
            List<int>[] tris = new List<int>[z.Length];
            for (int part = 0; part < z.Length; part++)
            {
                List<int> t = tris[part] = new List<int>();
                for (int s = 0; s + 1 < z[part].Length; s++)
                {
                    int start = v.Count;
                    for (int a = 0; a <= around; a++)
                    {
                        float w = a * Mathf.PI * 2f / around, x = Mathf.Cos(w), y = Mathf.Sin(w);
                        v.Add(new Vector3(x * r[part][s], y * r[part][s], z[part][s]) * 0.001f);
                        v.Add(new Vector3(x * r[part][s + 1], y * r[part][s + 1], z[part][s + 1]) * 0.001f);
                    }
                    for (int a = 0; a < around; a++)
                    {
                        int i = start + a * 2;
                        t.Add(i); t.Add(i + 2); t.Add(i + 1);
                        t.Add(i + 1); t.Add(i + 2); t.Add(i + 3);
                    }
                }
            }
            Mesh m = new Mesh();
            m.name = "HuntGuns " + name;
            m.SetVertices(v);
            m.uv = new Vector2[v.Count];
            m.subMeshCount = tris.Length;
            for (int i = 0; i < tris.Length; i++) m.SetTriangles(tris[i], i);
            m.RecalculateNormals();
            Vector4[] tan = new Vector4[v.Count];
            for (int i = 0; i < tan.Length; i++) tan[i] = new Vector4(0f, 0f, 1f, 1f);
            m.tangents = tan;
            m.RecalculateBounds();
            m.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return m;
        }
    }
}
