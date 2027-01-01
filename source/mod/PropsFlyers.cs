using System;
using System.Collections.Generic;
using UnityEngine;

namespace HuntGuns
{
    // props/balloon/prop.json. Times in seconds, lengths in metres.
    [Serializable]
    public class BalloonSettings
    {
        public float height = 16f;              // of the whole balloon; 0: as the model is
        public float firstFrom = 150f, firstTo = 270f, againFrom = 320f, againTo = 600f;
        public float speed = 6f, low = 42f, high = 58f, away = 600f;
        public int hits = 1;
        public float fall = 6.5f, lies = 14f;
    }

    // props/biplane/prop.json
    [Serializable]
    public class BiplaneSettings
    {
        public float span = 9f;                 // of the wings; 0: as the model is
        public float firstFrom = 80f, firstTo = 180f, againFrom = 240f, againTo = 480f;
        public float speed = 38f, low = 42f, high = 62f, radius = 160f, away = 1300f;
        public float propeller = 1500f;         // degrees a second
    }

    // Comes up behind the trees far off, drifts past in front of the blind and goes down again on the other side. One hit in the envelope and it
    // sinks to the ground, where it lies for a while.
    public class PropsBalloon
    {
        enum State { Waits, Flies, Falls, Lies, Sinks }
        const float Flat = 0.07f;               // how high the cloth still is when it lies, of its full height
        PropsScene scene;
        BalloonSettings set;
        GameObject root;
        Transform envelope;                     // turns and shrinks about its mouth
        Collider skin;
        float tall, wide, envelopeTall, clock, way, cruise, floor, turn, nextBurner, spin;
        Vector3 over, course, drift, mouth, mouthDown;
        Quaternion leant, flatOn;
        int struck;
        bool wet;
        State state;

        public static PropsBalloon Build(PropsScene on)
        {
            GunModel m = PropModel.Load("balloon");
            if (m == null) return null;
            PropsBalloon b = new PropsBalloon();
            b.scene = on;
            b.set = Props.Settings<BalloonSettings>("balloon");
            Bounds all = Props.Size(m, null), skin = Props.Size(m, "Envelope");
            bool parts = skin.size.y > 0.01f;
            if (!parts) skin = all;
            float scale = b.set.height > 0f ? b.set.height / Mathf.Max(0.01f, all.size.y) : 1f;
            b.root = new GameObject("Hot air balloon");
            b.root.transform.SetParent(on.transform, false);
            GameObject model = PropModel.Make("balloon", b.root.transform, 0);
            if (model == null) { UnityEngine.Object.Destroy(b.root); return null; }
            // the basket's bottom is the balloon's own zero
            model.transform.localScale = Vector3.one * scale;
            model.transform.localPosition = new Vector3(-all.center.x, -all.min.y, -all.center.z) * scale;
            b.envelope = new GameObject("Envelope pivot").transform;
            b.envelope.SetParent(model.transform, false);
            b.envelope.localPosition = b.mouth = new Vector3(skin.center.x, skin.min.y, skin.center.z);
            List<Transform> move = new List<Transform>();
            foreach (Transform t in model.transform) if (t != b.envelope && (!parts || t.name.StartsWith("Envelope", StringComparison.OrdinalIgnoreCase) || t.name.StartsWith("Rope", StringComparison.OrdinalIgnoreCase))) move.Add(t);
            foreach (Transform t in move) t.SetParent(b.envelope, true);
            Props.Shadows(model, true);
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true)) r.allowOcclusionWhenDynamic = false;

            GameObject hit = new GameObject("Hit");
            hit.layer = 1;
            hit.transform.SetParent(model.transform, false);
            CapsuleCollider c = hit.AddComponent<CapsuleCollider>();
            // the upper part only: the cloth, not the ropes
            float from = parts ? skin.min.y : all.min.y + all.size.y * 0.3f;
            c.center = new Vector3(skin.center.x, (from + skin.max.y) * 0.5f, skin.center.z);
            c.radius = Mathf.Max(skin.extents.x, skin.extents.z) * 0.97f;
            c.height = skin.max.y - from;
            b.skin = c;
            Rigidbody body = b.root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            b.tall = all.size.y * scale;
            b.envelopeTall = skin.size.y * scale;
            b.wide = Mathf.Max(skin.size.x, skin.size.z) * scale;
            b.root.SetActive(false);
            on.Target(c, b.Hit, 0.3f);
            b.Wait(b.set.firstFrom, b.set.firstTo);
            return b;
        }

        void Wait(float from, float to) { state = State.Waits; clock = UnityEngine.Random.Range(from, to); }

        public string Come()
        {
            PropsGround g = scene.Ground;
            PropsGround.Camp home = g.Camps[0];
            Vector3 f = home.Forward, r;
            f.y = 0f;
            f.Normalize();
            r = new Vector3(f.z, 0f, -f.x);
            over = home.Blind + f * UnityEngine.Random.Range(38f, 62f) + r * UnityEngine.Random.Range(-15f, 15f);
            // across the hunter's view
            course = Quaternion.Euler(0f, UnityEngine.Random.Range(-30f, 30f), 0f) * (UnityEngine.Random.value < 0.5f ? r : -r);
            floor = home.Blind.y;
            cruise = floor + UnityEngine.Random.Range(set.low, set.high);
            for (float s = -400f; s <= 400f; s += 10f)
            {
                Vector3 p = over + course * s;
                if (p.x > g.LowX && p.x < g.HighX && p.z > g.LowZ && p.z < g.HighZ) cruise = Mathf.Max(cruise, g.Height(p.x, p.z) + 25f);
            }
            way = -set.away;
            turn = UnityEngine.Random.Range(0f, 360f);
            spin = UnityEngine.Random.value < 0.5f ? -1.6f : 1.6f;
            struck = 0;
            nextBurner = Time.time + 6f;
            skin.enabled = true;
            envelope.localScale = Vector3.one;
            envelope.localRotation = Quaternion.identity;
            envelope.localPosition = mouth;
            state = State.Flies;
            Place(0f);
            root.SetActive(true);
            return "balloon on its way, " + root.transform.position.ToString("0") + " to " + (over + course * set.away).ToString("0") + ", " + (cruise - floor).ToString("0") + " m up, " + (2f * set.away / set.speed).ToString("0") + " s";
        }

        void Place(float dt)
        {
            way += set.speed * dt;
            float k = Mathf.Clamp01((set.away - Mathf.Abs(way)) / (set.away * 0.55f));
            k = k * k * (3f - 2f * k);
            Vector3 p = over + course * way;
            p.y = Mathf.Lerp(floor - tall - 8f, cruise, k) + Mathf.Sin(Time.time * 0.31f) * 0.6f;
            turn += spin * dt;
            root.transform.SetPositionAndRotation(p, Quaternion.Euler(Mathf.Sin(Time.time * 0.43f) * 1.6f, turn, Mathf.Sin(Time.time * 0.37f + 1f) * 1.6f));
        }

        public void Move(float dt)
        {
            switch (state)
            {
                case State.Waits:
                    clock -= dt;
                    if (clock <= 0f) Come();
                    break;
                case State.Flies:
                    Place(dt);
                    if (Time.time > nextBurner)
                    {
                        nextBurner = Time.time + UnityEngine.Random.Range(9f, 17f);
                        if (HuntAudio.Instance != null) HuntAudio.Instance.PlayAt(PropsSounds.Burner, root.transform.position + Vector3.up * (tall - envelopeTall), 0.5f, UnityEngine.Random.Range(0.9f, 1.05f), 14f);
                    }
                    if (way > set.away) { root.SetActive(false); Wait(set.againFrom, set.againTo); }
                    break;
                case State.Falls: Fall(dt); break;
                case State.Lies:
                    clock += dt;
                    float k = Mathf.Clamp01(clock / 2.8f);
                    Wilt(k, 0.45f, Flat);
                    k = k * k * (3f - 2f * k);
                    envelope.localPosition = Vector3.Lerp(mouth, mouthDown, k);
                    envelope.localRotation = Quaternion.Slerp(leant, flatOn, k);
                    if (clock > (wet ? 4f : set.lies)) { state = State.Sinks; clock = 0f; }
                    break;
                case State.Sinks:
                    clock += dt;
                    root.transform.position += Vector3.down * (0.9f * dt);
                    if (clock > (envelopeTall * 0.2f + (tall - envelopeTall) + 2f) / 0.9f) { root.SetActive(false); Wait(set.againFrom, set.againTo); }
                    break;
            }
        }

        void Hit(Vector3 at)
        {
            if (state != State.Flies) return;
            if (++struck < set.hits) { HuntHud.ShowHit(false); return; }
            state = State.Falls;
            clock = 0f;
            skin.enabled = false;
            drift = course * set.speed;
            drift.y = 0f;
            Vector3 middle = root.transform.position + Vector3.up * (tall - envelopeTall * 0.5f);
            if (HuntAudio.Instance != null) HuntAudio.Instance.PlayAt(PropsSounds.Pop, middle, 1f, UnityEngine.Random.Range(0.95f, 1.05f), 45f);
            if (HuntEffects.Instance != null)
            {
                HuntEffects.Instance.EmitPartyBurst(at, drift, 2f);
                for (int i = 0; i < 4; i++) HuntEffects.Instance.EmitPartyBurst(middle + UnityEngine.Random.insideUnitSphere * wide * 0.35f, drift, 2f);
            }
            HuntHud.ShowHit(true);
            Props.Pay(Props.BalloonCash.Value, at, "HOT AIR BALLOON", "Somebody will have to walk home");
        }

        // how far the cloth has gone down between two heights
        void Wilt(float k, float from, float to)
        {
            float flap = (1f - k * 0.6f) * 0.05f * Mathf.Sin(Time.time * 11f), y = Mathf.Lerp(from, to, k), side = Mathf.Lerp(from > 0.9f ? 1f : 0.82f, to > 0.3f ? 0.82f : 0.95f, k);
            envelope.localScale = new Vector3(side + flap, y * (1f + flap), side - flap);
        }

        void Fall(float dt)
        {
            clock += dt;
            Transform t = root.transform;
            Vector3 p = t.position;
            drift.y = Mathf.MoveTowards(drift.y, -set.fall, 4.5f * dt);
            Vector3 flat = new Vector3(drift.x, 0f, drift.z) * (1f - 0.25f * dt);
            // not onto anybody's head, not onto a shop
            if (p.y - floor < 45f)
            {
                Camera eye = Camera.main;
                if (eye != null) flat += Push(p, eye.transform.position, 20f) * dt;
                foreach (PropsGround.Camp c in scene.Ground.Camps) flat += (Push(p, c.Blind, 14f) + Push(p, c.Shop, 16f)) * dt;
                if (scene.TowerSpot != null) flat += Push(p, scene.TowerSpot.At, 14f) * dt;
            }
            flat = Vector3.ClampMagnitude(flat, 9f);
            drift = new Vector3(flat.x, drift.y, flat.z);
            p += drift * dt;
            PropsGround g = scene.Ground;
            bool inside = p.x > g.LowX && p.x < g.HighX && p.z > g.LowZ && p.z < g.HighZ;
            float ground = inside ? g.Height(p.x, p.z) : floor;
            wet = inside && ground < g.Water;
            if (wet) ground = g.Water - 0.35f;
            bool down = p.y <= ground;
            if (down) p.y = ground - 0.05f;
            float lean = Mathf.Min(24f, clock * 9f);
            t.position = p;
            t.rotation = Quaternion.Slerp(t.rotation, Quaternion.Euler(0f, turn, Mathf.Sin(clock * 2.3f) * 5f), 2f * dt);
            envelope.localRotation = Quaternion.Euler(lean * 0.6f, 0f, lean);
            Wilt(Mathf.Clamp01(clock / 3.5f), 1f, 0.45f);
            if (!down) return;
            HuntAudio a = HuntAudio.Instance;
            if (a != null) a.PlayAt(wet ? a.BigSplash : a.GroundThud, p, 1f, 0.8f, 14f);
            if (wet && HuntEffects.Instance != null) HuntEffects.Instance.EmitSplash(new Vector3(p.x, g.Water, p.z), 1.5f);
            Settle(g);
            state = State.Lies;
            clock = 0f;
        }

        // The cloth slides off on the side it leans to, and comes to rest beside the basket, flat on the ground or on the water.
        void Settle(PropsGround g)
        {
            leant = envelope.localRotation;
            Vector3 to = Vector3.ProjectOnPlane(envelope.up, Vector3.up);
            to = to.sqrMagnitude > 0.0001f ? to.normalized : root.transform.right;
            Vector3 middle = root.transform.position + to * (wide * 0.5f), side = Vector3.Cross(Vector3.up, to) * (wide * 0.3f), ahead = to * (wide * 0.3f);
            Vector3 a = On(g, middle - side), b = On(g, middle + side), c = On(g, middle - ahead), d = On(g, middle + ahead);
            Vector3 up = Vector3.Cross(d - c, b - a).normalized;
            if (up.y < 0f) up = -up;
            middle = (a + b + c + d) * 0.25f;
            // the widest part, half way up, is the edge of the cloth
            middle -= up * (envelopeTall * Flat * 0.5f);
            Transform on = envelope.parent;
            mouthDown = on.InverseTransformPoint(middle);
            flatOn = Quaternion.Inverse(on.rotation) * Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0f, envelope.eulerAngles.y, 0f);
        }

        Vector3 On(PropsGround g, Vector3 p)
        {
            bool inside = p.x > g.LowX && p.x < g.HighX && p.z > g.LowZ && p.z < g.HighZ;
            p.y = inside ? Mathf.Max(g.Height(p.x, p.z), g.Water) : floor;
            return p;
        }

        static Vector3 Push(Vector3 at, Vector3 from, float keep)
        {
            Vector3 d = at - from;
            d.y = 0f;
            float m = d.magnitude;
            return m >= keep ? Vector3.zero : (m > 0.1f ? d / m : Vector3.right) * ((keep - m) * 1.4f + 3f);
        }

        public void Away() { if (root != null) UnityEngine.Object.Destroy(root); }
    }

    // Flies in from far away, makes one banked turn over the hunting ground and leaves. A hit makes it smoke and stutter, but it always gets home.
    public class PropsBiplane
    {
        PropsScene scene;
        BiplaneSettings set;
        GameObject root;
        readonly List<Transform> propellers = new List<Transform>();
        readonly PropsPath path = new PropsPath();
        AudioSource engine;
        ParticleSystem smoke;
        Vector3 nose;
        float clock, time, before, pitch, hurt, roughness;
        bool flies;

        public static PropsBiplane Build(PropsScene on)
        {
            GunModel m = PropModel.Load("biplane");
            if (m == null) return null;
            PropsBiplane b = new PropsBiplane();
            b.scene = on;
            b.set = Props.Settings<BiplaneSettings>("biplane");
            Bounds all = Props.Size(m, null);
            float scale = b.set.span > 0f ? b.set.span / Mathf.Max(0.01f, all.size.x) : 1f;
            b.root = new GameObject("Biplane");
            b.root.transform.SetParent(on.transform, false);
            GameObject model = PropModel.Make("biplane", b.root.transform, 0);
            if (model == null) { UnityEngine.Object.Destroy(b.root); return null; }
            model.transform.localScale = Vector3.one * scale;
            model.transform.localPosition = -all.center * scale;
            foreach (Transform t in model.transform) if (t.name.StartsWith("Propeller", StringComparison.OrdinalIgnoreCase)) b.propellers.Add(t);
            Props.Shadows(model, true);
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true)) r.allowOcclusionWhenDynamic = false;
            b.nose = Vector3.forward * (all.extents.z * 0.75f * scale);

            GameObject hit = new GameObject("Hit");
            hit.layer = 1;
            hit.transform.SetParent(b.root.transform, false);
            BoxCollider c = hit.AddComponent<BoxCollider>();
            c.size = Vector3.Scale(all.size, new Vector3(0.95f, 0.75f, 0.95f)) * scale;
            Rigidbody body = b.root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;

            AudioSource s = b.engine = b.root.AddComponent<AudioSource>();
            s.clip = PropsSounds.Engine;
            s.loop = true;
            s.playOnAwake = false;
            s.spatialBlend = 1f;
            s.dopplerLevel = 0f;                                                 // worked out below, the game's own sources have none either
            s.rolloffMode = AudioRolloffMode.Logarithmic;
            s.minDistance = 30f;
            s.maxDistance = 1200f;
            s.spread = 30f;
            s.volume = 0f;
            b.root.SetActive(false);
            on.Target(c, b.Hit, 0.5f);
            b.clock = UnityEngine.Random.Range(b.set.firstFrom, b.set.firstTo);
            return b;
        }

        public string Come()
        {
            PropsGround g = scene.Ground;
            PropsGround.Camp home = g.Camps[0];
            Vector3 f = home.Forward;
            f.y = 0f;
            f.Normalize();
            Vector3 over = home.Blind + f * UnityEngine.Random.Range(35f, 80f) + new Vector3(f.z, 0f, -f.x) * UnityEngine.Random.Range(-35f, 35f);
            over.y = home.Blind.y + UnityEngine.Random.Range(set.low, set.high);
            path.Plan(over, UnityEngine.Random.Range(0f, 360f), UnityEngine.Random.Range(60f, 125f) * (UnityEngine.Random.value < 0.5f ? -1f : 1f), set.speed, set.radius, set.away);
            for (int i = 0; i < path.Count; i += 3)
                if (path.X[i] > g.LowX && path.X[i] < g.HighX && path.Z[i] > g.LowZ && path.Z[i] < g.HighZ) path.Y = Mathf.Max(path.Y, g.Height(path.X[i], path.Z[i]) + 24f);
            path.Lift = Mathf.Max(0f, g.Far + 16f - path.Y);
            time = 0f;
            hurt = 0f;
            pitch = 1f;
            flies = true;
            if (smoke != null) smoke.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            root.SetActive(true);
            Place();
            before = Distance();
            engine.volume = 0f;
            engine.Play();
            return "biplane on its way, over " + over.ToString("0") + ", " + path.Length.ToString("0") + " s, closest after " + (path.Length * 0.5f).ToString("0") + " s";
        }

        float Distance()
        {
            Camera eye = Camera.main;
            return eye != null ? (eye.transform.position - root.transform.position).magnitude : 500f;
        }

        void Place()
        {
            Vector3 at, next;
            float yaw, bank, a, b;
            path.At(time, out at, out yaw, out bank);
            path.At(time + 0.2f, out next, out a, out b);
            float dive = Mathf.Atan2(at.y - next.y, path.Speed * 0.2f) * Mathf.Rad2Deg;
            at.y += Mathf.Sin(time * 0.9f) * 0.7f - Mathf.Min(8f, hurt * 0.7f);
            root.transform.SetPositionAndRotation(at, Quaternion.Euler(dive + Mathf.Cos(time * 0.9f) * -1.2f, yaw, -bank + Mathf.Sin(time * 1.7f) * 1.2f + (hurt > 0f ? Mathf.Sin(time * 5.1f) * 3f : 0f)));
        }

        public void Move(float dt)
        {
            if (!flies)
            {
                clock -= dt;
                if (clock <= 0f) Come();
                return;
            }
            time += dt;
            if (hurt > 0f) hurt += dt;
            if (time >= path.Length)
            {
                flies = false;
                engine.Stop();
                root.SetActive(false);
                clock = UnityEngine.Random.Range(set.againFrom, set.againTo);
                return;
            }
            Place();
            for (int i = 0; i < propellers.Count; i++) propellers[i].Rotate(0f, 0f, set.propeller * dt, Space.Self);
            // higher while it comes, lower once it is past
            float d = Distance(), speed = Mathf.Clamp((d - before) / dt, -60f, 60f);
            before = d;
            pitch = Mathf.Lerp(pitch, 343f / (343f + speed), 6f * dt);
            if (hurt > 0f) roughness = Mathf.Lerp(roughness, UnityEngine.Random.Range(-0.16f, 0.05f), 9f * dt); else roughness = 0f;
            engine.pitch = pitch + roughness;
            engine.volume = 0.95f * Mathf.Clamp01(Mathf.Min(time, path.Length - time) / 6f) * (1f + roughness * 2f);
        }

        void Hit(Vector3 at)
        {
            if (!flies) return;
            HuntHud.ShowHit(false);
            if (hurt > 0f) return;
            hurt = 0.01f;
            Smoke();
            Props.Pay(Props.BiplaneCash.Value, at, "BIPLANE HIT", "It limps home");
        }

        void Smoke()
        {
            if (smoke == null)
            {
                smoke = Props.Particles("impactDust", root.transform);
                if (smoke == null) return;
                smoke.transform.localPosition = nose;
                ParticleSystem.MainModule m = smoke.main;
                m.loop = true;
                m.playOnAwake = false;
                m.simulationSpace = ParticleSystemSimulationSpace.World;
                m.startLifetime = new ParticleSystem.MinMaxCurve(2.4f, 4.2f);
                m.startSize = new ParticleSystem.MinMaxCurve(2.2f, 4.6f);
                m.startSpeed = new ParticleSystem.MinMaxCurve(0.1f, 0.6f);
                m.startColor = new ParticleSystem.MinMaxGradient(new Color(0.16f, 0.15f, 0.15f, 0.75f), new Color(0.34f, 0.33f, 0.32f, 0.6f));
                m.gravityModifier = -0.02f;
                m.maxParticles = 700;
                ParticleSystem.EmissionModule e = smoke.emission;
                e.enabled = true;
                e.rateOverTime = 0f;
                e.rateOverDistance = 1.3f;
                ParticleSystem.ShapeModule s = smoke.shape;
                s.enabled = true;
                s.shapeType = ParticleSystemShapeType.Sphere;
                s.radius = 0.3f;
            }
            smoke.Play(true);
        }

        public void Away() { if (root != null) UnityEngine.Object.Destroy(root); }
    }
}
