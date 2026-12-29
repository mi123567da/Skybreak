using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Skybreak
{
    /// <summary>Relay 09 interceptor. All joints are in feet-local space, facing +Z.</summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public sealed class OperatorRig : MonoBehaviour
    {
        const float RifleTip = .852f, ShotgunTip = .744f;
        const float CompactTip = .572f, MarksmanTip = 1.125f;
        const float SniperTip = 1.32f, PistolTip = .36f, KnifeTip = .24f, GrenadeTip = .16f;
        const float Thigh = .45f, Shin = .445f, Arm = .305f, Forearm = .275f;
        const float HitPaintTime = .11f;
        const float Cycle = 2f * Mathf.PI;
        enum Joint { Hips, Chest, Helmet, LThigh, LShin, LFoot, RThigh, RShin, RFoot,
                     LArm, LForearm, RArm, RForearm, Count }

        // The shared mesh has one rigid weight per vertex. Identity bind poses let
        // every plate be authored directly in the local coordinates of its bone.
        static Parts shared;
        Parts parts;
        Transform owner, visual, gun, flare, field;
        Transform[] joints;
        SkinnedMeshRenderer body, rimBody, rimMaskBody;
        MeshRenderer serialRenderer, factionRenderer, helmetFactionRenderer;
        MeshFilter weaponMesh, numberPlate, factionMarker, helmetFactionMarker;
        Mesh digits;
        Material coating, factionCoating, rimCoating;
        WeaponModel equipped;
        bool alive, protectedSpawn, distant, muzzleLit, pending, fresh, crouching;
        int unit, faction, lastFrame, stretched;
        float pitch, spinePitch, fired, struck, flinchSide, lastSolve, lastSample;
        float gait, speedMps, phase, strideLength, lift, flightTime, crouchBlend;
        Vector3 lastPosition, travel, restBreech;
        Quaternion bore;
        Foot leftFoot, rightFoot;
        static readonly Bounds SuitBounds = new Bounds(new Vector3(0f, 1.01f, .07f), new Vector3(1.45f, 2.22f, 1.72f));

        // A stance anchor follows the moving body in Y only. Sliding and turning
        // the controller must not drag the supporting sole along the ground.
        struct Foot
        {
            public Vector3 contact, correction;
            public Quaternion facing;
            public bool planted;
        }

        float Tip => equipped.tip;
        public Vector3 Muzzle => gun == null ? transform.position :
            gun.TransformPoint(new Vector3(0f, 0f, Tip));

        // The legacy entry point remains deterministic for free-for-all matches.
        // A later roster with real factions can call Init(id, faction) directly.
        public void Init(int id) => Init(id, (Mathf.Max(1, id) - 1) & 1);

        public void Init(int id, int factionId)
        {
            if (visual == null)
            {
                if (shared == null) shared = new Parts();
                parts = shared;
                ++parts.users;
                owner = transform;
                visual = Child(owner, "Interceptor");
                joints = new Transform[(int)Joint.Count];
                for (int i = 0; i < joints.Length; ++i)
                    joints[i] = Child(visual, ((Joint)i).ToString());

                body = visual.gameObject.AddComponent<SkinnedMeshRenderer>();
                body.sharedMesh = parts.suit;
                body.bones = joints;
                body.rootBone = visual;
                body.quality = SkinQuality.Bone1;
                body.skinnedMotionVectors = false;
                body.updateWhenOffscreen = false;
                body.localBounds = SuitBounds;
                body.sharedMaterial = coating = parts.paint;

                if (parts.hasRim)
                {
                    Transform rimNode = Child(visual, "Rim");
                    rimBody = rimNode.gameObject.AddComponent<SkinnedMeshRenderer>();
                    rimBody.sharedMesh = parts.suit;
                    rimBody.bones = joints;
                    rimBody.rootBone = visual;
                    rimBody.quality = SkinQuality.Bone1;
                    rimBody.skinnedMotionVectors = false;
                    rimBody.updateWhenOffscreen = false;
                    rimBody.shadowCastingMode = ShadowCastingMode.Off;
                    rimBody.receiveShadows = false;
                    rimBody.localBounds = SuitBounds;
                    rimBody.sharedMaterial = rimCoating = parts.RimMaterial(0, 0);
                    Transform maskNode = Child(visual, "Art silhouette mask");
                    rimMaskBody = maskNode.gameObject.AddComponent<SkinnedMeshRenderer>();
                    rimMaskBody.sharedMesh = parts.suit;
                    rimMaskBody.bones = joints;
                    rimMaskBody.rootBone = visual;
                    rimMaskBody.quality = SkinQuality.Bone1;
                    rimMaskBody.skinnedMotionVectors = false;
                    rimMaskBody.updateWhenOffscreen = false;
                    rimMaskBody.shadowCastingMode = ShadowCastingMode.Off;
                    rimMaskBody.receiveShadows = false;
                    rimMaskBody.localBounds = SuitBounds;
                    rimMaskBody.sharedMaterial = parts.rimMask;
                }

                Transform serial = Child(joints[(int)Joint.Chest], "Serial");
                numberPlate = Attach(serial, null, parts.paint, out serialRenderer);
                Transform marker = Child(joints[(int)Joint.Chest], "Faction marker");
                factionMarker = Attach(marker, parts.factionMarker, parts.FactionMaterial(0, 0), out factionRenderer);
                Transform helmetMarker = Child(joints[(int)Joint.Helmet], "Helmet faction");
                helmetFactionMarker = Attach(helmetMarker, parts.helmetFactionMarker, parts.FactionMaterial(0, 0), out helmetFactionRenderer);
                gun = Child(visual, "Weapon");
                equipped = parts.weapons[0];
                weaponMesh = Attach(gun, equipped.near, parts.paint, out _);
                flare = Child(gun, "Ignition");
                Attach(flare, parts.flash, parts.lights, out _);
                field = Child(visual, "Spawn field");
                Attach(field, parts.shield, parts.lights, out _);
                flare.gameObject.SetActive(false);
                field.gameObject.SetActive(false);
            }

            int serialId = Mathf.Clamp(id, 1, 99);
            SetFaction(factionId, 0);
            if (unit != serialId)
            {
                unit = serialId;
                if (digits != null) Destroy(digits);
                digits = Forge.Number(unit);
                numberPlate.sharedMesh = digits;
            }
            alive = false;
            Pose(0f, 0f, true, 0, false);
        }

        /// <summary>切换阵营配色并随色觉辅助模式自动适配高辨识护甲光带（0=蓝队潮汐青蓝，1=橙队余烬橙红，2=大乱斗统一中立银灰）。</summary>
        public void SetFaction(int factionId, int visionMode = 0)
        {
            faction = Mathf.Clamp(factionId, 0, 2);
            factionCoating = null;
            if (parts != null)
            {
                parts.ApplyVisionPalette(visionMode);
                Material mat = parts.FactionMaterial(faction, 0);
                if (factionRenderer != null) factionRenderer.sharedMaterial = mat;
                if (helmetFactionRenderer != null) helmetFactionRenderer.sharedMaterial = mat;
                if (rimBody != null && parts.hasRim)
                {
                    Material rMat = parts.RimMaterial(faction, 0);
                    if (rimCoating != rMat) rimBody.sharedMaterial = rimCoating = rMat;
                }
            }
        }

        static Transform Child(Transform parent, string label)
        {
            var child = new GameObject(label) { layer = parent.gameObject.layer };
            child.transform.SetParent(parent, false);
            return child.transform;
        }

        static MeshFilter Attach(Transform t, Mesh mesh, Material material, out MeshRenderer renderer)
        {
            var filter = t.gameObject.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            renderer = t.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return filter;
        }

        void OnDestroy()
        {
            if (visual != null) Destroy(visual.gameObject);
            if (digits != null) Destroy(digits);
            if (parts != null && --parts.users == 0)
            {
                parts.Release();
                shared = null;
            }
        }

        void ResetMotion(Vector3 position)
        {
            lastPosition = position;
            travel = Vector3.forward;
            phase = Mathf.Repeat(unit * .618034f, 1f);
            leftFoot = rightFoot = default;
            gait = speedMps = lift = flightTime = 0f;
            crouchBlend = crouching ? 1f : 0f;
            strideLength = 1.15f;
            spinePitch = pitch;
            flinchSide = (unit & 1) == 0 ? 1f : -1f;
            lastFrame = -1;
            fired = struck = -100f;
            fresh = true;
            pending = false;
            LightMuzzle(false);
        }

        /// <summary>Call after moving the owner. Pitch is positive down, speed is normalized.</summary>
        public void Pose(float pitch, float speed, bool alive, int weapon, bool shield, bool crouch = false)
        {
            if (visual == null) Init(1);
            crouching = crouch;
            if (!alive)
            {
                if (this.alive)
                {
                    LightMuzzle(false);
                    pending = false;
                    visual.gameObject.SetActive(false);
                }
                this.alive = false;
                return;
            }

            float now = Time.time;
            int frame = Time.frameCount;
            Vector3 position = owner.position;
            Vector3 delta = position - lastPosition;
            this.pitch = Mathf.Clamp(pitch, -90f, 90f);
            if (!this.alive || (shield && !protectedSpawn) || delta.sqrMagnitude > 1.44f || now-lastSample > .25f)
            {
                ResetMotion(position);
                delta = Vector3.zero;
            }
            if (!this.alive)
            {
                visual.gameObject.SetActive(true);
                this.alive = true;
            }
            if (protectedSpawn != shield)
            {
                protectedSpawn = shield;
                field.gameObject.SetActive(shield);
            }

            bool far = parts.UseDistanceMesh(position, frame, distant);
            WeaponModel next = parts.weapons[(uint)weapon < (uint)parts.weapons.Length ? weapon : 0];
            bool changed = equipped != next;
            if (far != distant || changed)
            {
                if (far != distant)
                {
                    distant = far;
                    body.sharedMesh = far ? parts.farSuit : parts.suit;
                    body.localBounds = SuitBounds;
                    if (rimBody != null)
                    {
                        rimBody.sharedMesh = far ? parts.farSuit : parts.suit;
                        rimBody.localBounds = SuitBounds;
                        if (rimMaskBody != null) { rimMaskBody.sharedMesh = rimBody.sharedMesh; rimMaskBody.localBounds = SuitBounds; }
                    }
                    serialRenderer.enabled = !far;
                    factionMarker.sharedMesh = far ? parts.farFactionMarker : parts.factionMarker;
                    helmetFactionMarker.sharedMesh = far ? parts.farHelmetFactionMarker : parts.helmetFactionMarker;
                }
                equipped = next;
                weaponMesh.sharedMesh = far ? equipped.far : equipped.near;
                if (changed) { fired = -100f; LightMuzzle(false); }
                fresh = true;
            }
            Quaternion rotation = owner.rotation;
            if (frame != lastFrame)
            {
                float dt = Mathf.Clamp(Time.deltaTime, .0001f, .055f);
                Advance(delta, Mathf.Clamp01(speed), dt, rotation);
                lastSample = now;
                lastPosition = position;
                lastFrame = frame;
            }
            Animate(now, position, rotation);
        }

        // Relay can request Muzzle before presenting this frame's Pose. Update the
        // barrel immediately, then solve both hands once in the presentation pass.
        public void Fire()
        {
            if (!alive) return;
            fired = Time.time;
            pending = true;
            LightMuzzle(true);
            flare.SetLocalPositionAndRotation(new Vector3(0f, 0f, Tip),
                Quaternion.Euler(0f, 0f, Mathf.Repeat(fired, 1f) * 360f));
            SetWeapon(0f);
        }

        public void Hit()
        {
            if (!alive) return;
            float now = Time.time;
            if (now - struck < .085f) return;
            struck = now;
            flinchSide = -flinchSide;
            pending = true;
        }

        // No locomotion between presentation samples (including local pause).
        void LateUpdate()
        {
            if (alive && pending && lastFrame != Time.frameCount)
                Animate(Time.time, owner.position, owner.rotation);
        }

        void LightMuzzle(bool on)
        {
            if (on == muzzleLit) return;
            muzzleLit = on;
            flare.gameObject.SetActive(on);
        }

        Vector3 SetWeapon(float age)
        {
            float kick = Mathf.Clamp01(1f - age / equipped.recovery);
            Vector3 breech = restBreech - bore * new Vector3(0f, 0f, equipped.recoil * kick * kick);
            gun.SetLocalPositionAndRotation(breech, bore);
            if (muzzleLit)
            {
                float life = 1f - age / equipped.burn;
                if (life <= 0f) LightMuzzle(false);
                else flare.localScale = Vector3.one * (equipped.flashScale * Mathf.Sqrt(life));
            }
            return breech;
        }

        void Advance(Vector3 delta, float hint, float dt, Quaternion rotation)
        {
            float vertical = delta.y / dt;
            delta.y = 0f;
            float distance = delta.magnitude;
            float measured = Mathf.Min(distance / dt, 10f);

            // Use actual displacement for phase. Input speed alone keeps running
            // into walls and produces a different stride at each network cadence.
            float proxy = Mathf.Min(hint * 8.5f, measured + 1f);
            float target = measured < .065f ? 0f : Mathf.Lerp(measured, proxy, .18f);
            float blend = 1f - Mathf.Exp(-(target < speedMps ? 19f : 14f) * dt);
            speedMps = Mathf.Lerp(speedMps, target, blend);
            gait = Mathf.Clamp01(speedMps / 4.7f);
            strideLength = 1.15f + 1.84f * Mathf.Clamp01(speedMps / 8.5f);
            if (measured >= .065f)
            {
                Vector3 direction = Quaternion.Inverse(rotation) * (delta / distance);
                if (speedMps < .35f || fresh) travel = direction;
                else travel = Vector3.Lerp(travel, direction, 1f - Mathf.Exp(-23f * dt));
                phase = Mathf.Repeat(phase + Mathf.Min(distance / strideLength, .19f), 1f);
            }

            // Short vertical bursts are steps. Sustained lift or a drop folds
            // the legs and releases both anchors until the body settles.
            if (Mathf.Abs(vertical) > 2.7f) flightTime += dt;
            else if (Mathf.Abs(vertical) < .5f) flightTime = 0f;
            float air = flightTime > .052f ? 1f : 0f;
            lift = Mathf.Lerp(lift, air, 1f - Mathf.Exp(-18f * dt));
            crouchBlend = Mathf.Lerp(crouchBlend, crouching ? 1f : 0f, 1f - Mathf.Exp(-14f * dt));
            spinePitch = Mathf.Lerp(spinePitch, pitch, 1f - Mathf.Exp(-24f * dt));
        }

        void Animate(float now, Vector3 position, Quaternion rotation)
        {
            float shotAge = now - fired, hitAge = now - struck;
            bool settling = pending;
            pending = shotAge < .19f || hitAge < .28f;
            int factionState = protectedSpawn ? 2 : hitAge < HitPaintTime ? 1 : 0;
            Material paint = protectedSpawn ? parts.guard : factionState == 1 ? parts.hit : parts.paint;
            if (coating != paint) body.sharedMaterial = coating = paint;
            Material factionPaint = parts.FactionMaterial(faction, factionState);
            if (factionCoating != factionPaint)
                factionRenderer.sharedMaterial = helmetFactionRenderer.sharedMaterial = factionCoating = factionPaint;
            if (rimBody != null && parts.hasRim)
            {
                Material rimPaint = parts.RimMaterial(faction, factionState);
                if (rimCoating != rimPaint) rimBody.sharedMaterial = rimCoating = rimPaint;
            }

            // Always update the muzzle. Sleep only the articulated mesh when out
            // of view, and stagger hidden actors' catch-up poses across frames.
            bool crouchSettled = Mathf.Abs(crouchBlend - (crouching ? 1f : 0f)) < .01f;
            bool idle = gait < .001f && lift < .001f && crouchSettled && Mathf.Abs(spinePitch-pitch) < .01f;
            bool solve = fresh || settling || (body.isVisible ? !idle || now-lastSolve >= .04f :
                         ((Time.frameCount + unit) & 7) == 0);
            float react = Mathf.Clamp01(1f - hitAge / .27f);
            float stun = react * react;
            float twist = stun * flinchSide * Mathf.Cos(hitAge * 17f);
            float wave = Mathf.Sin(phase * Cycle) * gait * (1f - lift);
            float bob = gait * (.015f * Mathf.Cos((phase + .065f) * Cycle * 2f) - .057f) - .036f * lift;
            float breath = .003f * (Mathf.Sin(now * 2.35f + unit) - 1f) * (1f - gait);
            // 下蹲时骨盆平滑下沉约 0.48m（0.942 -> 0.462），上半身前倾并保持双脚贴地屈膝
            Vector3 hip = new Vector3(.021f * wave, Mathf.Lerp(.942f + bob, .462f + bob * .6f, crouchBlend), -.03f * crouchBlend);
            Vector3 waist = hip + new Vector3(.009f * twist, .108f + breath - .01f * stun, 0f);
            Quaternion chest = Quaternion.Euler(4f + 5f * gait + 18f * crouchBlend + spinePitch * .135f - 4.8f * stun,
                                                14f - 3f * wave + 4f * twist, -1.35f * wave - 4f * twist);

            // The barrel follows the supplied pitch exactly. Only the spine and
            // helmet lag slightly, keeping the sightline stable under corrections.
            bore = Quaternion.Euler(pitch, 0f, 0f);
            Vector3 right = waist + chest * new Vector3(.216f, .375f, 0f);
            float up = Mathf.SmoothStep(0f, 1f, (-pitch - 22f) / 60f);
            float down = Mathf.SmoothStep(0f, 1f, (pitch - 16f) / 72f);
            restBreech = right + new Vector3(-.074f + up * .045f - down * .108f,
                .015f - up * .082f + .055f * down, .068f + up * .205f + down * .396f);
            Vector3 breech = SetWeapon(shotAge);
            if (!solve) return;

            fresh = false;
            lastSolve = now;
            Quaternion belt = Quaternion.Euler(0f, 6f * wave, 2f * wave);
            Place(Joint.Hips, hip, belt);
            Leg(ref leftFoot, false, hip, belt, phase, position, rotation);
            Leg(ref rightFoot, true, hip, belt, Mathf.Repeat(phase + .5f, 1f), position, rotation);

            Place(Joint.Chest, waist, chest);
            Vector3 crown = waist + chest * new Vector3(-.01f, .489f, .009f);
            Vector3 head = crown + new Vector3(.022f, .12282f - breath, .034f);
            Place(Joint.Helmet, head, Quaternion.Euler(.73f * spinePitch - 6f * stun, 4f * twist, -4f * twist));

            Vector3 left = waist + chest * new Vector3(-.216f, .375f, 0f);
            Sleeve(true, right, breech + bore * new Vector3(.014f, -.088f, .184f));
            Sleeve(false, left, breech + bore * new Vector3(-.036f, -.062f, equipped.support));
        }

        void Place(Joint joint, Vector3 p, Quaternion q) => joints[(int)joint].SetLocalPositionAndRotation(p, q);

        void Leg(ref Foot anchor, bool right, Vector3 hip, Quaternion belt, float t,
                 Vector3 position, Quaternion rotation)
        {
            float side = right ? 1f : -1f;
            Vector3 start = hip + belt * new Vector3(.101f * side, 0f, 0f);
            float lateral = Mathf.Abs(travel.x);
            float reach = Mathf.Min(.36f, .078f + .069f * speedMps) * (1f - .52f * lateral);
            float contact = Mathf.Clamp(2f * reach / strideLength, .125f, .52f);
            float swing = Mathf.Clamp01((t - contact) / (1f - contact));
            float stride = t <= contact ? 1f - 2f * t / contact : -Mathf.Cos(Mathf.PI * swing);
            float step = Mathf.Sin(Mathf.PI * swing) * gait * (1f - lift);
            float roll = step * (11f + 29f * Mathf.Cos(Mathf.PI * swing)) + lift * (11f + side * 4f);
            Vector3 foot = new Vector3(side * (.161f - .036f * gait + .073f * lateral * gait + .03f * crouchBlend),
                .088f + step * (.193f - .056f * stride) * (1f - .45f * crouchBlend) + lift * (.105f + side * .045f),
                -side * (.109f * (1f - gait) + .083f * lateral * gait + .09f * lift + .09f * crouchBlend));
            float drive = Mathf.Clamp01(speedMps / 1.65f) * (1f - lift);
            foot += travel * (stride * reach * drive);
            Quaternion facing = Quaternion.Euler(roll, side * 8f, 0f);

            // Preserve the anchor through toe-off. Snapshot timing can move
            // the computed phase past contact before the sole actually lifts.
            bool touching = t <= contact || (anchor.planted && swing < .10f && foot.y < .093f);
            bool support = touching && drive > .42f && lift < .025f;
            if (support && !anchor.planted)
            {
                anchor.contact = position + rotation * foot;
                anchor.facing = rotation * facing;
            }
            if (support)
            {
                Quaternion inverse = Quaternion.Inverse(rotation);
                Vector3 offset = inverse * (anchor.contact - position) - foot;
                offset.y = 0f;
                // Break contact on a hard reversal or an abrupt yaw correction.
                if (offset.sqrMagnitude < .0081f && Mathf.Abs(Quaternion.Dot(rotation * facing, anchor.facing)) > .966f)
                {
                    anchor.correction = offset;
                    facing = inverse * anchor.facing;
                }
                else support = false;
            }
            if (!support)
                anchor.correction = Vector3.Lerp(anchor.correction, Vector3.zero, 1f - Mathf.Exp(-28f * Time.deltaTime));
            anchor.planted = support;
            foot += anchor.correction;
            Joint top = right ? Joint.RThigh : Joint.LThigh;
            Bend(top, start, foot, new Vector3(.18f * side, 0f, 1f), Thigh, Shin, true);
            Place(right ? Joint.RFoot : Joint.LFoot, foot, facing);
        }

        void Sleeve(bool right, Vector3 start, Vector3 palm)
        {
            Vector3 pole = new Vector3(right ? .54f : -.39f, -1f, -.29f);
            Bend(right ? Joint.RArm : Joint.LArm, start, palm, pole, Arm, Forearm, false);
        }

        // Two-link IK. The pole sets the bend plane and the facing of the
        // knee/elbow plates. Only overextended reaches need a length adjustment.
        void Bend(Joint first, Vector3 start, Vector3 end, Vector3 pole, float a, float b, bool leg)
        {
            Vector3 delta = end - start;
            float length = Mathf.Max(.001f, delta.magnitude);
            Vector3 axis = delta / length;
            Vector3 guide = Vector3.ProjectOnPlane(pole, axis);
            if (guide.sqrMagnitude < .0001f) guide = Vector3.ProjectOnPlane(Vector3.right, axis);
            guide.Normalize();
            float scale = Mathf.Max(1f, length / (a + b));
            a *= scale;
            b *= scale;
            float along = (length * length + a * a - b * b) / (2f * length);
            Vector3 mid = start + axis * along + guide * Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
            Vector3 lateral = Vector3.Cross(guide, axis);
            if (!leg) lateral = -lateral;
            Transform upper = joints[(int)first], lower = joints[(int)first + 1];
            Link(upper, start, mid, lateral);
            Link(lower, mid, end, lateral);
            int bit = 1 << (int)first;
            if (scale > 1f || (stretched & bit) != 0)
            {
                upper.localScale = lower.localScale = new Vector3(1f, scale, 1f);
                stretched = scale > 1f ? stretched | bit : stretched & ~bit;
            }
        }

        static void Link(Transform bone, Vector3 from, Vector3 to, Vector3 lateral)
        {
            Vector3 up = from - to;
            bone.SetLocalPositionAndRotation(from, Quaternion.LookRotation(Vector3.Cross(lateral, up), up));
        }

        enum Ink
        {
            Black, Rubber, Blue, Slate, Edge, Silver, Ivory, Oxblood, Red, Orange, Brass,
            Signal, Fire, Amber, White, Teal, Mint, Ice, Sand
        }

        enum Pattern { Carbine, Scatter, VX45, MR12, SR9, P19, BF1, HE1 }

        // Held geometry, IK and the world-space muzzle use the same sockets at both LODs.
        // Construct the eight meshes once per team. Switching only rebinds the filter.
        sealed class WeaponModel
        {
            internal readonly Pattern kind;
            internal readonly Ink colour;
            internal readonly float tip, support, recoil, recovery, burn, flashScale;
            internal readonly Mesh near, far;

            internal WeaponModel(Pattern kind, string name, Ink colour, float tip, float support,
                                 float recoil, float recovery, float burn, float flashScale)
            {
                this.kind = kind;
                this.colour = colour;
                this.tip = tip;
                this.support = support;
                this.recoil = recoil;
                this.recovery = recovery;
                this.burn = burn;
                this.flashScale = flashScale;
                near = Forge.Weapon(this, name, false);
                far = Forge.Weapon(this, name + " LOD", true);
            }
        }

        sealed class Parts
        {
            internal int users;
            internal readonly Mesh suit, farSuit, factionMarker, farFactionMarker, helmetFactionMarker, farHelmetFactionMarker, flash, shield;
            internal readonly WeaponModel[] weapons;
            internal readonly Material paint, guard, lights, hit;
            internal readonly bool hasRim;
            internal readonly Material rimMask;
            readonly Material[] factionPaint;
            readonly Material[] rimPaint;
            readonly Texture2D palette, contact, protection;
            int viewFrame = -1;
            Camera cachedView;
            Vector3 eye;
            float lodScale;

            // One camera lookup per presentation frame for the whole team.
            internal bool UseDistanceMesh(Vector3 position, int frame, bool distant)
            {
                if (frame != viewFrame)
                {
                    viewFrame = frame;
                    if (cachedView == null || !cachedView.isActiveAndEnabled)
                        cachedView = Camera.main;
                    Camera view = cachedView;
                    lodScale = 0f;
                    if (view != null)
                    {
                        eye = view.transform.position;
                        float relativeFov = Mathf.Clamp(view.fieldOfView / 68f, .55f, 1.35f);
                        lodScale = relativeFov * relativeFov;
                    }
                }
                return (position - eye).sqrMagnitude * lodScale > (distant ? 144f : 225f);
            }

            internal Parts()
            {
                // SDR albedos. Red oxide shoulders and a smoked copper visor keep
                // faction and facing readable without a permanent luminous outline.
                palette = RuntimeAssetCache.Required<Texture2D>("SuitFinish", "operator rig");
                contact = RuntimeAssetCache.Required<Texture2D>("SuitHit", "operator rig");
                protection = RuntimeAssetCache.Required<Texture2D>("SuitGuard", "operator rig");
                var lit = RuntimeAssetCache.RequiredShader("Universal Render Pipeline/Lit", "operator rig");
                paint = Enamel(lit, palette);
                hit = Enamel(lit, contact);
                guard = Enamel(lit, protection);
                lights = new Material(RuntimeAssetCache.RequiredShader("Universal Render Pipeline/Unlit",
                    "operator rig")) { name = "Relay / Port" };
                lights.SetTexture("_BaseMap", palette);
                suit = Forge.Armour(false);
                farSuit = Forge.Armour(true);
                factionMarker = Forge.FactionMarker(false);
                farFactionMarker = Forge.FactionMarker(true);
                helmetFactionMarker = Forge.HelmetFactionMarker(false);
                farHelmetFactionMarker = Forge.HelmetFactionMarker(true);
                factionPaint = new[]
                {
                    // faction 0 = 蓝队（潮汐青蓝），faction 1 = 橙队（余烬橙红），faction 2 = 大乱斗统一中立钛银
                    Accent(lit, "Tide", new Color(.08f, .78f, .94f, 1f), .44f),
                    Accent(lit, "Tide / Hit", new Color(1f, .56f, .08f, 1f), .55f),
                    Accent(lit, "Tide / Guard", new Color(.22f, .96f, .84f, 1f), .55f),
                    Accent(lit, "Ember", new Color(.98f, .32f, .06f, 1f), .44f),
                    Accent(lit, "Ember / Hit", new Color(1f, .56f, .08f, 1f), .55f),
                    Accent(lit, "Ember / Guard", new Color(.22f, .96f, .84f, 1f), .55f),
                    Accent(lit, "Neutral", new Color(.74f, .80f, .85f, 1f), .28f),
                    Accent(lit, "Neutral / Hit", new Color(1f, .56f, .08f, 1f), .55f),
                    Accent(lit, "Neutral / Guard", new Color(.22f, .96f, .84f, 1f), .55f)
                };
                Shader rimShader = RuntimeAssetCache.Optional<Shader>("OperatorRim", "operator rig");
                if (rimShader == null) rimShader = RuntimeAssetCache.OptionalShader("Skybreak/OperatorRim");
                Shader rimMaskShader = RuntimeAssetCache.Optional<Shader>("OperatorRimMask", "operator art silhouette");
                if (rimShader != null && rimMaskShader != null)
                {
                    hasRim = true;
                    rimMask = new Material(rimMaskShader) { name = "Operator / art silhouette mask" };
                    rimPaint = new[]
                    {
                        // 非穿墙 Fresnel 边缘高亮（ZTest LEqual）：0=蓝队，1=橙队，2=大乱斗中立；状态 0=常规，1=受击，2=护盾
                        Rim(rimShader, "Tide", new Color(.20f, .84f, .98f, .52f), 2.7f),
                        Rim(rimShader, "Tide / Hit", new Color(1f, .62f, .18f, .78f), 2.1f),
                        Rim(rimShader, "Tide / Guard", new Color(.28f, .96f, .86f, .66f), 2.3f),
                        Rim(rimShader, "Ember", new Color(1f, .07f, .10f, .90f), 2.6f),
                        Rim(rimShader, "Ember / Hit", new Color(1f, .62f, .18f, .78f), 2.1f),
                        Rim(rimShader, "Ember / Guard", new Color(.28f, .96f, .86f, .66f), 2.3f),
                        Rim(rimShader, "Neutral", new Color(.84f, .90f, .95f, .48f), 2.7f),
                        Rim(rimShader, "Neutral / Hit", new Color(1f, .62f, .18f, .78f), 2.1f),
                        Rim(rimShader, "Neutral / Guard", new Color(.28f, .96f, .86f, .66f), 2.3f)
                    };
                }
                else
                {
                    rimPaint = new Material[0];
                }
                weapons = new[]
                {
                    new WeaponModel(Pattern.Carbine, "Carbine", Ink.Ivory, RifleTip, .426f, .023f, .104f, .038f, .63f),
                    new WeaponModel(Pattern.Scatter, "Scatter", Ink.Orange, ShotgunTip, .385f, .045f, .185f, .054f, .85f),
                    new WeaponModel(Pattern.VX45, "VX-45", Ink.Teal, CompactTip, .379f, .014f, .074f, .029f, .44f),
                    new WeaponModel(Pattern.MR12, "MR-12", Ink.Sand, MarksmanTip, .442f, .034f, .165f, .022f, .19f),
                    new WeaponModel(Pattern.SR9, "SR-9", Ink.Slate, SniperTip, .465f, .052f, .21f, .028f, .92f),
                    new WeaponModel(Pattern.P19, "P-19", Ink.Slate, PistolTip, .24f, .018f, .075f, .028f, .36f),
                    new WeaponModel(Pattern.BF1, "BF-1", Ink.Teal, KnifeTip, .20f, .01f, .04f, .01f, 0f),
                    new WeaponModel(Pattern.HE1, "HE-1", Ink.Orange, GrenadeTip, .18f, .008f, .03f, .01f, 0f)
                };
                flash = Forge.Ignition();
                shield = Forge.Shield();
            }

            static Material Enamel(Shader shader, Texture2D texture)
            {
                var material = new Material(shader) { name = texture.name };
                material.SetTexture("_BaseMap", texture);
                material.SetFloat("_Metallic", .17f);
                material.SetFloat("_Smoothness", .255f);
                return material;
            }

            static Material Accent(Shader shader, string name, Color colour, float glow = .42f)
            {
                var material = new Material(shader)
                {
                    name = "Relay / Faction / " + name
                };
                material.SetColor("_BaseColor", colour);
                material.SetFloat("_Metallic", .14f);
                material.SetFloat("_Smoothness", .46f);
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", colour * glow);
                return material;
            }

            static Material Rim(Shader shader, string name, Color colour, float power)
            {
                var material = new Material(shader) { name = "Relay / Rim / " + name };
                material.SetColor("_RimColor", colour);
                material.SetFloat("_RimPower", power);
                return material;
            }

            internal void ApplyVisionPalette(int visionMode)
            {
                Color blue = visionMode == 1 ? new Color(.34f, .71f, .91f, 1f) :
                    visionMode == 2 ? new Color(.04f, .48f, .82f, 1f) :
                    visionMode == 3 ? new Color(0f, .94f, 1f, 1f) : new Color(.08f, .78f, .94f, 1f);
                Color orange = visionMode == 1 ? new Color(.95f, .64f, .02f, 1f) :
                    visionMode == 2 ? new Color(.90f, .36f, .02f, 1f) :
                    visionMode == 3 ? new Color(1f, .56f, 0f, 1f) : new Color(.98f, .32f, .06f, 1f);
                float glow = visionMode == 3 ? .62f : .44f;
                factionPaint[0].SetColor("_BaseColor", blue);
                factionPaint[0].SetColor("_EmissionColor", blue * glow);
                factionPaint[3].SetColor("_BaseColor", orange);
                factionPaint[3].SetColor("_EmissionColor", orange * glow);
                if (hasRim)
                {
                    float rimAlpha = visionMode == 3 ? .72f : .52f;
                    rimPaint[0].SetColor("_RimColor", new Color(blue.r, blue.g, blue.b, rimAlpha));
                    rimPaint[3].SetColor("_RimColor", visionMode == 0 ? new Color(1f, .07f, .10f, .90f) : new Color(orange.r, orange.g, orange.b, rimAlpha + .04f));
                    rimPaint[6].SetColor("_RimColor", new Color(.84f, .90f, .95f, visionMode == 3 ? .66f : .48f));
                }
            }

            internal Material FactionMaterial(int faction, int state)
                => factionPaint[Mathf.Clamp(faction, 0, 2) * 3 + Mathf.Clamp(state, 0, 2)];

            internal Material RimMaterial(int faction, int state)
                => rimPaint[Mathf.Clamp(faction, 0, 2) * 3 + Mathf.Clamp(state, 0, 2)];

            internal void Release()
            {
                Destroy(suit); Destroy(farSuit); Destroy(factionMarker); Destroy(farFactionMarker);
                Destroy(helmetFactionMarker); Destroy(farHelmetFactionMarker);
                Destroy(flash); Destroy(shield);
                foreach (WeaponModel model in weapons) { Destroy(model.near); Destroy(model.far); }
                foreach (Material material in factionPaint) Destroy(material);
                foreach (Material material in rimPaint) Destroy(material);
                Destroy(rimMask);
                Destroy(paint); Destroy(hit); Destroy(guard); Destroy(lights);
            }
        }

        // One opaque submesh per piece. Distant parts use constant texels to avoid shimmer.
        sealed class Forge
        {
            readonly bool distant;
            readonly List<Vector3> vertices = new List<Vector3>();
            readonly List<Vector3> normals = new List<Vector3>();
            readonly List<Vector2> uv = new List<Vector2>();
            readonly List<int> panels = new List<int>();
            readonly List<BoneWeight> skin = new List<BoneWeight>();
            Joint bone = Joint.Count;

            Forge(bool distant = false, int capacity = 64, bool skinned = false)
            {
                this.distant = distant;
                vertices.Capacity = normals.Capacity = uv.Capacity = capacity;
                panels.Capacity = 2 * capacity;
                if (skinned) skin.Capacity = capacity;
            }

            Mesh Finish(string name)
            {
                var m = new Mesh { name = "Relay / " + name };
                m.SetVertices(vertices);
                m.SetNormals(normals);
                SuitFinish.Remap(vertices, normals, uv, panels, name.EndsWith(" LOD", System.StringComparison.Ordinal));
                m.SetUVs(0, uv);
                m.subMeshCount = 1;
                m.SetTriangles(panels, 0);
                if (skin.Count != 0)
                {
                    var bind = new Matrix4x4[(int)Joint.Count];
                    for (int i = 0; i < bind.Length; ++i) bind[i] = Matrix4x4.identity;
                    m.bindposes = bind;
                    m.boneWeights = skin.ToArray();
                    m.bounds = SuitBounds;
                }
                else m.UploadMeshData(true);
                return m;
            }

            void Vertex(Vector3 p, Vector3 normal, Ink k)
            {
                vertices.Add(p);
                normals.Add(normal);
                uv.Add(new Vector2(((int)k + .5f) / 32f, .5f));
                if (bone != Joint.Count)
                    skin.Add(new BoneWeight { boneIndex0 = (int)bone, weight0 = 1f });
            }

            void Face(Ink k, Vector3 a, Vector3 b, Vector3 c, Vector3? d = null)
            {
                int i = vertices.Count;
                var indices = panels;
                Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
                Vertex(a, normal, k); Vertex(b, normal, k); Vertex(c, normal, k);
                indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
                if (!d.HasValue) return;
                Vertex(d.Value, normal, k);
                indices.Add(i); indices.Add(i + 2); indices.Add(i + 3);
            }

            void Box(Ink k, float x, float y, float z, float w, float h, float d,
                     float pitch = 0f, float yaw = 0f, float roll = 0f)
            {
                if (distant && k != Ink.Signal && k != Ink.Ivory && k != Ink.Red && w*h + h*d + w*d < .0095f)
                    return;
                Block(k, new Vector3(x, y, z), new Vector3(w, h, d), Quaternion.Euler(pitch, yaw, roll));
            }

            void Block(Ink k, Vector3 p, Vector3 size, Quaternion q)
            {
                Vector3 r = q * Vector3.right * (.5f * size.x);
                Vector3 u = q * Vector3.up * (.5f * size.y);
                Vector3 f = q * Vector3.forward * (.5f * size.z);
                Face(k, p+f-r-u, p+f+r-u, p+f+r+u, p+f-r+u);
                Face(k, p-f+r-u, p-f-r-u, p-f-r+u, p-f+r+u);
                Face(k, p+r+f-u, p+r-f-u, p+r-f+u, p+r+f+u);
                Face(k, p-r-f-u, p-r+f-u, p-r+f+u, p-r-f+u);
                Face(k, p+u-r+f, p+u+r+f, p+u+r-f, p+u-r-f);
                Face(k, p-u-r-f, p-u+r-f, p-u+r+f, p-u-r+f);
            }

            // Each cross section can taper and move off axis, for swept hard-surface silhouettes.
            readonly struct Slice
            {
                internal readonly float y, w, d, z, x;
                internal Slice(float y, float w, float d, float z = 0f, float x = 0f)
                {
                    this.y = y; this.w = w; this.d = d; this.z = z; this.x = x;
                }
            }

            void Shell(Ink k, float x, float y, float z, params Slice[] cuts)
            {
                Loft(k, new Vector3(x, y, z), Quaternion.identity, cuts);
            }

            void Plate(Ink k, float x, float y, float z, float w, float h, float d,
                       float pitch = 0f, float yaw = 0f, float roll = 0f)
            {
                if (distant)
                {
                    if (w*h + h*d + w*d > .011f)
                        Block(k, new Vector3(x,y,z), new Vector3(w,h,d), Quaternion.Euler(pitch,yaw,roll));
                    return;
                }
                if (Mathf.Min(w,d) <= .046f || h < .038f)
                {
                    Block(k, new Vector3(x,y,z), new Vector3(w,h,d), Quaternion.Euler(pitch,yaw,roll));
                    return;
                }
                float b = Mathf.Min(h * .23f, Mathf.Min(w, d) * .095f);
                float a = h * .5f;
                if (b < .009f || h < .08f)
                {
                    Loft(k, new Vector3(x,y,z), Quaternion.Euler(pitch,yaw,roll),
                        new[] { new Slice(-a,w,d), new Slice(a,w,d) });
                    return;
                }
                Loft(k, new Vector3(x, y, z), Quaternion.Euler(pitch, yaw, roll), new[]
                {
                    new Slice(-a, w - b, d - b), new Slice(b - a, w, d),
                    new Slice(a - b, w, d), new Slice(a, w - 1.6f * b, d - 1.6f * b)
                });
            }

            // Share the planar cap vertices without smoothing the bevels.
            readonly Vector3[] ringA = new Vector3[12], ringB = new Vector3[12];
            void Cap(Ink ink, Vector3[] rim, int count, Vector3 normal, bool reverse)
            {
                int start = vertices.Count;
                for (int j = 0; j < count; ++j) Vertex(rim[j], normal, ink);
                for (int j = 1; j < count - 1; ++j)
                {
                    panels.Add(start);
                    panels.Add(start + (reverse ? j+1 : j));
                    panels.Add(start + (reverse ? j : j+1));
                }
            }

            void Loft(Ink k, Vector3 p, Quaternion q, Slice[] cuts)
            {
                var a = ringA;
                var b = ringB;
                for (int i = 0; i < cuts.Length; ++i)
                {
                    Slice s = cuts[i];
                    for (int j = 0; j < 8; ++j)
                    {
                        float x = (j == 0 || j >= 5 ? -.5f : .5f) * s.w;
                        float z = (j < 3 || j == 7 ? -.5f : .5f) * s.d;
                        if (j == 0 || j == 1 || j == 4 || j == 5) x *= .64f;
                        else z *= .64f;
                        b[j] = p + q * new Vector3(x + s.x, s.y, z + s.z);
                    }
                    if (i == 0) Cap(k, b, 8, q * -Vector3.up, false);
                    if (i == cuts.Length - 1) Cap(k, b, 8, q * Vector3.up, true);
                    if (i > 0)
                        for (int j = 0; j < 8; ++j)
                        {
                            int n = (j+1) & 7;
                            Face(k, a[j], b[j], b[n], a[n]);
                        }
                    var temp = a; a = b; b = temp;
                }
            }

            void Tube(Ink k, float x, float y, float z, float radius, float length,
                      int count = 10, float pitch = 0f, float yaw = 0f)
            {
                Vector3 p = new Vector3(x,y,z);
                Quaternion q = Quaternion.Euler(pitch, yaw, 0f);
                Vector3 f = q * Vector3.forward * (length * .5f);
                if (distant)
                {
                    if (radius < .036f) return;
                    count = 6;
                }
                for (int i = 0; i < count; ++i)
                {
                    float t = Cycle * i / count;
                    Vector3 centre = p + q * new Vector3(radius * Mathf.Cos(t), radius * Mathf.Sin(t), 0f);
                    ringA[i] = centre - f;
                    ringB[i] = centre + f;
                }
                for (int i = 0; i < count; ++i)
                {
                    int j = (i+1) % count;
                    Face(k, ringA[i], ringA[j], ringB[j], ringB[i]);
                }
                Cap(k, ringA, count, q * -Vector3.forward, true);
                Cap(k, ringB, count, q * Vector3.forward, false);
            }

            internal static Mesh Armour(bool distant)
            {
                var f = new Forge(distant, distant ? 4300 : 10600, true);
                f.Belt();
                f.Torso();
                f.Reactor();
                f.Helmet();
                f.Limbs(-1);
                f.Limbs(1);
                return f.Finish(distant ? "Interceptor LOD" : "Interceptor");
            }

            // 胸甲灯条、双肩甲外轮廓与背包反应堆外环，统一使用阵营材质并联动色觉辅助。
            // 所有构件均位于 Ink.Signal 通道，保证远景 LOD 不被裁切且不埋入背包壳体。
            internal static Mesh FactionMarker(bool distant)
            {
                var f = new Forge(distant, distant ? 280 : 560);
                // 胸甲正面 V 形主护胸灯条与锁骨横向战术标识条
                for (int s = -1; s <= 1; s += 2)
                    f.Box(Ink.Signal, s * .108f, .295f, .186f, .138f, .030f, .016f, -8f, s * 10f, s * 14f);
                f.Box(Ink.Signal, 0f, .372f, .184f, .186f, .026f, .016f);
                if (!distant)
                    f.Box(Ink.Signal, 0f, .312f, .196f, .042f, .042f, .012f, 0f, 0f, 45f);

                // 双肩甲阵营装甲壳/灯带（20-40m 中远距离敌我辨识核心）
                for (int s = -1; s <= 1; s += 2)
                {
                    f.Box(Ink.Signal, s * .356f, .374f, 0f, .026f, .092f, .196f, 0f, 0f, s * 8f);
                    f.Box(Ink.Signal, s * .256f, .458f, .004f, .098f, .026f, .212f, 0f, 0f, -s * 14f);
                    f.Box(Ink.Signal, s * .272f, .378f, .138f, .132f, .038f, .016f, 0f, 0f, -s * 8f);
                    f.Box(Ink.Signal, s * .272f, .378f, -.138f, .132f, .038f, .016f, 0f, 0f, -s * 8f);
                }

                // 背包外轮廓（移出壳体 z=-0.250..-0.304，杜绝被背包遮埋）
                for (int s = -1; s <= 1; s += 2)
                {
                    f.Box(Ink.Signal, s * .157f, .404f, -.259f, .088f, .048f, .018f, -5f);
                    f.Box(Ink.Signal, s * .206f, .258f, -.186f, .020f, .276f, .048f, -5f);
                }
                f.Box(Ink.Signal, 0f, .092f, -.236f, .196f, .024f, .016f);
                if (distant)
                {
                    f.Tube(Ink.Signal, 0f, .278f, -.296f, .102f, .018f, 8);
                }
                else
                {
                    for (int i = 0; i < 8; ++i)
                    {
                        float a = i * Cycle / 8f;
                        float x = Mathf.Sin(a), y = Mathf.Cos(a);
                        f.Box(Ink.Signal, .106f * x, .278f + .106f * y, -.288f, .032f, .042f, .016f, 0f, 0f, -i * 45f);
                    }
                }
                return f.Finish(distant ? "Faction marker LOD" : "Faction marker");
            }

            // 头盔环绕式阵营面罩主光带 + 顶脊与耳侧示宽条，严格保持头部身高与命中球不变。
            internal static Mesh HelmetFactionMarker(bool distant)
            {
                var f = new Forge(distant, distant ? 160 : 280);
                float[] sx = { -.145f, -.121f, -.067f, 0f, .067f, .121f, .145f };
                float[] sz = { .052f, .125f, .168f, .183f, .168f, .125f, .052f };
                float[] lo = { -.019f, -.028f, -.05f, -.041f, -.05f, -.028f, -.019f };
                float[] hi = { .061f, .069f, .079f, .071f, .079f, .069f, .061f };
                for (int i = 0; i < 6; ++i)
                {
                    int j = i + 1;
                    Vector3 a = new Vector3(sx[i] * 1.045f, lo[i], sz[i] + .007f);
                    Vector3 b = new Vector3(sx[j] * 1.045f, lo[j], sz[j] + .007f);
                    Vector3 c = new Vector3(sx[j] * 1.045f, hi[j], sz[j] - .001f);
                    Vector3 d = new Vector3(sx[i] * 1.045f, hi[i], sz[i] - .001f);
                    Vector3 v0 = Vector3.Lerp(a, d, .22f), v1 = Vector3.Lerp(b, c, .22f);
                    Vector3 v2 = Vector3.Lerp(b, c, .82f), v3 = Vector3.Lerp(a, d, .82f);
                    f.Face(Ink.Signal, v0, v1, v2, v3);
                }
                f.Box(Ink.Signal, 0f, .161f, -.018f, .052f, .016f, .156f);
                f.Box(Ink.Signal, 0f, .135f, .112f, .050f, .014f, .094f, 32f);
                for (int s = -1; s <= 1; s += 2)
                {
                    f.Box(Ink.Signal, s * .179f, .004f, -.035f, .014f, .034f, .076f, -18f);
                    f.Box(Ink.Signal, s * .079f, .029f, -.159f, .074f, .028f, .014f, 0f, -s * 13f);
                }
                return f.Finish(distant ? "Helmet faction LOD" : "Helmet faction");
            }

            void Belt()
            {
                bone = Joint.Hips;
                Shell(Ink.Rubber, 0f, 0f, 0f, new Slice(-.104f,.214f,.183f),
                    new Slice(-.021f,.35f,.226f), new Slice(.108f,.298f,.2f));
                Plate(Ink.Blue, 0f,.074f,0f, .367f,.091f,.251f);
                Plate(Ink.Slate, 0f,.004f,.092f, .153f,.147f,.062f, -14f);
                Box(Ink.Black, 0f,.068f,.133f, .112f,.071f,.029f);
                Box(Ink.Silver, 0f,.069f,.15f, .078f,.042f,.011f);
                Box(Ink.Orange, 0f,.069f,.157f, .044f,.018f,.008f);
                for (int s = -1; s <= 1; s += 2)
                {
                    Plate(Ink.Rubber, s*.119f,.073f,.112f, .084f,.124f,.069f, 0f,s*18f);
                    Box(Ink.Edge, s*.122f,.099f,.146f, .077f,.038f,.018f, 0f,s*18f);
                    Plate(Ink.Slate, s*.188f,.042f,-.036f, .069f,.144f,.147f, 0f,0f,s*7f);
                    Box(Ink.Edge, s*.224f,.064f,-.036f, .012f,.036f,.116f, 0f,0f,s*7f);
                    Plate(Ink.Blue, s*.087f,.035f,-.119f, .141f,.134f,.066f, 0f,-s*12f);
                }
            }

            void Torso()
            {
                bone = Joint.Chest;
                Shell(Ink.Black, 0f,0f,0f, new Slice(-.026f,.274f,.195f),
                    new Slice(.192f,.353f,.216f), new Slice(.36f,.432f,.24f),
                    new Slice(.447f,.298f,.203f));
                for (int i = 0; i < 3; ++i)
                    Plate(i == 1 ? Ink.Blue : Ink.Slate, 0f,.057f+i*.052f,.063f, .25f+i*.024f,.063f,.122f, -9f);

                // A split ceramic breastplate and the two descending rescue chevrons.
                Shell(Ink.Blue, 0f,0f,.034f, new Slice(.15f,.259f,.188f),
                    new Slice(.248f,.429f,.249f), new Slice(.357f,.452f,.247f),
                    new Slice(.421f,.36f,.156f));
                Tube(Ink.Rubber, 0f,.473f,0f, .102f,.132f, 12,90f);
                Plate(Ink.Slate, 0f,.435f,-.016f, .31f,.072f,.27f, 5f);
                Tube(Ink.Orange, 0f,.484f,0f, .108f,.018f, 12,90f);
                for (int s = -1; s <= 1; s += 2)
                {
                    Plate(Ink.Slate, s*.108f,.303f,.129f, .198f,.135f,.079f, -9f,s*10f,s*13f);
                    Box(Ink.Ivory, s*.122f,.361f,.154f, .154f,.032f,.031f, -9f,s*10f,s*13f);
                    Box(Ink.Black, s*.11f,.282f,.17f, .147f,.041f,.014f, -8f,s*10f,s*13f);
                    Box(Ink.Orange, s*.142f,.212f,.146f, .035f,.052f,.02f, 12f,s*14f,-s*19f);
                    Box(Ink.Silver, s*.196f,.303f,.111f, .017f,.086f,.046f, -9f,s*13f,s*9f);

                    // Overlapping floating pauldrons in neutral armour tones; faction plate overlays the outer profile.
                    Plate(Ink.Black, s*.248f,.352f,0f, .167f,.188f,.234f, 0f,0f,-s*17f);
                    Shell(Ink.Blue, s*.247f,0f,0f, new Slice(.282f,.108f,.208f,0f,s*.051f),
                        new Slice(.39f,.169f,.252f,0f,s*.016f), new Slice(.439f,.136f,.213f));
                    Shell(Ink.Slate, s*.247f,0f,0f, new Slice(.33f,.163f,.247f,0f,s*.034f),
                        new Slice(.393f,.19f,.261f,0f,s*.018f), new Slice(.454f,.134f,.208f,0f,-s*.006f));
                    Box(Ink.Ivory, s*.263f,.44f,.004f, .043f,.038f,.211f, 0f,0f,-s*14f);
                    for (int i = 0; i < 2; ++i)
                        Box(Ink.Ivory, s*.369f,.361f,-.029f+i*.042f, .013f,.046f,.012f, -24f,0f,s*8f);
                }
                Plate(Ink.Black, 0f,.299f,.171f, .069f,.107f,.027f);
                Box(Ink.Mint, 0f,.27f,.187f, .026f,.007f,.008f);
            }

            void Reactor()
            {
                Plate(Ink.Rubber, 0f,.245f,-.129f, .344f,.393f,.126f);
                Plate(Ink.Slate, 0f,.25f,-.168f, .304f,.368f,.087f);
                for (int s = -1; s <= 1; s += 2)
                {
                    Plate(Ink.Blue, s*.158f,.254f,-.159f, .085f,.348f,.129f, -5f);
                    Plate(Ink.Slate, s*.157f,.397f,-.178f, .091f,.102f,.144f, -5f);
                    Box(Ink.Black, s*.157f,.25f,-.229f, .064f,.168f,.021f, -5f);
                    for (int i = 0; i < 5; ++i)
                        Box(Ink.Edge, s*.157f,.19f+i*.03f,-.24f-i*.0026f, .057f,.013f,.017f, -20f);
                    Box(Ink.Orange, s*.157f,.126f,-.216f, .074f,.039f,.034f, -5f);
                    Box(Ink.Ivory, s*.167f,.316f,-.135f, .074f,.06f,.169f);
                }
                const float cy = .278f;
                if (distant)
                {
                    Tube(Ink.Black, 0f,cy,-.23f, .127f,.069f);
                    Tube(Ink.Teal, 0f,cy,-.267f, .1f,.021f);
                    Tube(Ink.Blue, 0f,cy,-.282f, .073f,.019f);
                    Tube(Ink.Mint, 0f,cy,-.296f, .039f,.016f);
                    return;
                }
                Tube(Ink.Black, 0f,cy,-.225f, .134f,.063f, 12);
                Tube(Ink.Edge, 0f,cy,-.255f, .121f,.026f, 12);
                Tube(Ink.Teal, 0f,cy,-.268f, .103f,.014f, 12);
                Tube(Ink.Blue, 0f,cy,-.276f, .083f,.024f, 12);
                for (int i = 0; i < 12; ++i)
                {
                    float a = i * Cycle / 12f;
                    float x = Mathf.Sin(a), y = Mathf.Cos(a);
                    Box(i % 3 == 0 ? Ink.Orange : Ink.Slate, .103f*x,cy+.103f*y,-.275f,
                        .023f,.039f,.019f, 0f,0f,-i*30f);
                    Box(Ink.Silver, .064f*x,cy+.064f*y,-.289f, .011f,.029f,.009f, 0f,0f,21f-i*30f);
                }
                Tube(Ink.Black, 0f,cy,-.29f, .054f,.018f, 8);
                Tube(Ink.Mint, 0f,cy,-.301f, .038f,.012f, 6);
                Plate(Ink.Black, 0f,.092f,-.209f, .203f,.085f,.036f);
            }

            // The small stencilled rear plate is the only unit-specific mesh.
            internal static Mesh Number(int unit)
            {
                var f = new Forge();
                int[] digits = { 63, 6, 91, 79, 102, 109, 125, 7, 127, 111 };
                for (int d = 0; d < 2; ++d)
                {
                    int mask = digits[d == 0 ? unit / 10 : unit % 10];
                    for (int i = 0; i < 7; ++i)
                    {
                        if ((mask & (1 << i)) == 0) continue;
                        float x = (d == 0 ? -.021f : .021f) + (i == 1 || i == 2 ? .013f : i == 4 || i == 5 ? -.013f : 0f);
                        float y = .092f + (i == 0 ? .025f : i == 3 ? -.025f : i == 6 ? 0f : i == 1 || i == 5 ? .0125f : -.0125f);
                        bool vertical = i != 0 && i != 3 && i != 6;
                        float w = vertical ? .0033f : .0126f, h = vertical ? .0108f : .0033f;
                        f.Face(Ink.Ivory, new Vector3(x-w,y-h,-.229f), new Vector3(x-w,y+h,-.229f),
                            new Vector3(x+w,y+h,-.229f), new Vector3(x+w,y-h,-.229f));
                    }
                }
                return f.Finish("Unit " + unit.ToString("00"));
            }

            void Helmet()
            {
                bone = Joint.Helmet;
                Shell(Ink.Blue, 0f,0f,0f, new Slice(-.139f,.166f,.179f,.014f),
                    new Slice(-.057f,.259f,.252f), new Slice(.071f,.28f,.279f,-.006f),
                    new Slice(.137f,.217f,.22f,-.016f), new Slice(.153f,.143f,.153f,-.02f));
                Shell(Ink.Slate, 0f,0f,0f, new Slice(.063f,.291f,.299f,.004f),
                    new Slice(.097f,.275f,.294f,.003f), new Slice(.148f,.211f,.2f,-.021f),
                    new Slice(.158f,.141f,.133f,-.025f));
                Box(Ink.Slate, 0f,.15f,-.024f, .044f,.02f,.141f);
                Box(Ink.Slate, 0f,.126f,.113f, .044f,.013f,.098f, 32f);
                Plate(Ink.Black, 0f,-.082f,.078f, .176f,.125f,.142f, -10f);
                Plate(Ink.Slate, 0f,-.105f,.102f, .123f,.088f,.107f, -13f);
                for (int i = 0; i < 3; ++i)
                    Box(Ink.Black, 0f,-.088f-.016f*i,.159f-i*.0037f, .075f-.009f*i,.008f,.012f, -13f);
                for (int s = -1; s <= 1; s += 2)
                {
                    Plate(Ink.Ivory, s*.096f,-.076f,.102f, .061f,.121f,.077f, -13f,s*28f,-s*31f);
                    Box(Ink.Orange, s*.089f,-.077f,.146f, .018f,.053f,.01f, -12f,s*24f,-s*30f);
                    Tube(Ink.Black, s*.131f,0f,-.035f, .079f,.053f, 10,0f,90f);
                    Tube(Ink.Edge, s*.158f,0f,-.035f, .06f,.017f, 10,0f,90f);
                    Tube(Ink.Slate, s*.168f,0f,-.035f, .048f,.013f, 8,0f,90f);
                    Box(Ink.Ivory, s*.123f,.119f,.003f, .027f,.021f,.155f, 2f,0f,-s*56f);
                    Box(Ink.Black, s*.079f,.027f,-.137f, .088f,.066f,.024f, 0f,-s*13f);
                }
                // Smoked neutral wraparound visor liner beneath the faction visor band.
                float[] sx = { -.145f,-.121f,-.067f,0f,.067f,.121f,.145f };
                float[] sz = { .052f,.125f,.168f,.183f,.168f,.125f,.052f };
                float[] lo = { -.019f,-.028f,-.05f,-.041f,-.05f,-.028f,-.019f };
                float[] hi = { .061f,.069f,.079f,.071f,.079f,.069f,.061f };
                for (int i = 0; i < 6; ++i)
                {
                    int j = i+1;
                    Vector3 a = new Vector3(sx[i],lo[i],sz[i]), b = new Vector3(sx[j],lo[j],sz[j]);
                    Vector3 c = new Vector3(sx[j],hi[j],sz[j]-.008f), d = new Vector3(sx[i],hi[i],sz[i]-.008f);
                    Vector3 l = Vector3.Lerp(a,d,.115f), r = Vector3.Lerp(b,c,.115f);
                    Vector3 m = Vector3.Lerp(a,d,.47f), n = Vector3.Lerp(b,c,.47f);
                    Vector3 u = Vector3.Lerp(a,d,.72f), v = Vector3.Lerp(b,c,.72f);
                    Vector3 o = Vector3.Lerp(a,d,.827f), p = Vector3.Lerp(b,c,.827f);
                    if (distant)
                    {
                        Face(Ink.Black, a,b,n,m);
                        Face(Ink.Slate, m,n,p,o);
                        Face(Ink.Black, o,p,c,d);
                        continue;
                    }
                    Face(Ink.Black,a,b,r,l);
                    Face(i == 0 || i == 5 ? Ink.Black : Ink.Blue,l,r,n,m);
                    Face(i == 0 || i == 5 ? Ink.Slate : Ink.Edge,m,n,v,u);
                    Face(i == 2 ? Ink.Edge : Ink.Slate,u,v,p,o);
                    Face(Ink.Black,o,p,c,d);
                    Vector3 back = new Vector3(0f,0f,-.056f);
                    Face(Ink.Slate,d,c,c+back,d+back);
                    Face(Ink.Black,b,a,a+back,b+back);
                }
            }

            void Limbs(int side)
            {
                float s = side;
                bool right = side > 0;
                if (distant)
                {
                    DistantLimbs(right, s);
                    return;
                }
                bone = right ? Joint.RThigh : Joint.LThigh;
                Shell(Ink.Rubber, 0f,0f,0f, new Slice(-Thigh,.131f,.138f),
                    new Slice(-.159f,.176f,.199f), new Slice(.018f,.16f,.174f));
                Plate(Ink.Blue, 0f,-.19f,.019f, .179f,.288f,.194f, -3f);
                Shell(Ink.Slate, 0f,0f,.066f, new Slice(-.314f,.09f,.065f,.006f),
                    new Slice(-.195f,.157f,.119f), new Slice(-.086f,.148f,.117f,-.014f));
                Box(Ink.Edge, s*.02f,-.177f,.126f, .076f,.022f,.012f, 0f,0f,s*18f);
                Plate(Ink.Slate, 0f,-.207f,-.08f, .129f,.201f,.048f, 5f);
                Box(Ink.Blue, 0f,-.199f,-.104f, .105f,.045f,.016f, 5f,0f,s*18f);
                Box(Ink.Edge, 0f,-.199f,-.112f, .099f,.016f,.012f, 5f,0f,s*18f);
                Plate(Ink.Black, s*.088f,-.198f,-.017f, .052f,.203f,.149f);
                Plate(right ? Ink.Orange : Ink.Edge, s*.114f,-.19f,-.015f, .023f,.158f,.12f);
                Plate(Ink.Black, 0f,-.336f,0f, .16f,.053f,.174f);
                Box(Ink.Ivory, s*.078f,-.335f,.012f, .015f,.032f,.097f);
                Tube(Ink.Black, 0f,-Thigh,0f, .08f,.165f, 10,0f,90f);
                Tube(Ink.Edge, s*.083f,-Thigh,0f, .055f,.022f, 8,0f,90f);

                bone = right ? Joint.RShin : Joint.LShin;
                Shell(Ink.Blue, 0f,0f,-.008f, new Slice(-Shin,.11f,.13f),
                    new Slice(-.159f,.146f,.179f,-.017f), new Slice(-.036f,.141f,.146f));
                Plate(Ink.Black, 0f,-.014f,.063f, .157f,.181f,.102f, -7f);
                Shell(Ink.Slate, 0f,0f,.091f, new Slice(-.109f,.089f,.059f),
                    new Slice(.004f,.166f,.098f), new Slice(.067f,.127f,.061f,-.006f));
                Box(Ink.Orange, 0f,.004f,.139f, .084f,.027f,.011f, 0f,0f,s*8f);
                Shell(Ink.Edge, 0f,0f,.058f, new Slice(-.385f,.076f,.054f),
                    new Slice(-.148f,.126f,.094f), new Slice(-.096f,.108f,.068f));
                Box(Ink.Blue, 0f,-.231f,.099f, .026f,.161f,.014f, 4f);
                Box(Ink.Ivory, 0f,-.166f,.107f, .087f,.025f,.011f, 4f,0f,-s*14f);
                Tube(Ink.Silver, s*.067f,-.252f,-.041f, .014f,.269f, 6,90f);
                Plate(Ink.Black, 0f,-.37f,0f, .148f,.075f,.16f);
                Plate(Ink.Slate, 0f,-.197f,-.093f, .099f,.147f,.052f, 8f);
                for (int i = 0; i < 3; ++i)
                    Box(Ink.Black, 0f,-.156f-i*.033f,-.121f+i*.0046f, .074f,.015f,.015f, 8f);
                Box(Ink.Signal, 0f,-.368f,-.083f, .089f,.022f,.014f);

                bone = right ? Joint.RFoot : Joint.LFoot;
                Plate(Ink.Black, 0f,-.062f,.044f, .156f,.052f,.296f);
                Shell(Ink.Blue, 0f,0f,0f, new Slice(-.046f,.154f,.289f,.044f),
                    new Slice(-.004f,.149f,.269f,.038f), new Slice(.061f,.132f,.153f,-.013f));
                Plate(Ink.Slate, 0f,-.009f,.131f, .146f,.061f,.125f, 8f);
                Box(Ink.Orange, 0f,-.026f,.193f, .081f,.012f,.011f, 8f);
                Plate(Ink.Rubber, 0f,.044f,-.009f, .147f,.066f,.164f);
                Box(Ink.Edge, 0f,-.014f,-.091f, .115f,.069f,.036f);

                bone = right ? Joint.RArm : Joint.LArm;
                Plate(Ink.Rubber, 0f,-.137f,0f, .129f,.326f,.146f);
                Plate(Ink.Blue, 0f,-.156f,0f, .151f,.191f,.166f);
                Plate(Ink.Slate, s*.063f,-.156f,.013f, .049f,.155f,.126f);
                Plate(Ink.Edge, 0f,-.216f,0f, .158f,.042f,.172f);
                Tube(Ink.Black, 0f,-Arm,0f, .068f,.132f, 8,0f,90f);
                Tube(Ink.Edge, s*.071f,-Arm,0f, .049f,.02f, 8,0f,90f);

                bone = right ? Joint.RForearm : Joint.LForearm;
                Shell(Ink.Rubber, 0f,0f,0f, new Slice(-Forearm,.087f,.101f),
                    new Slice(-.08f,.128f,.142f), new Slice(.01f,.109f,.117f));
                Plate(Ink.Blue, 0f,-.122f,0f, .143f,.158f,.154f);
                Plate(right ? Ink.Slate : Ink.Ivory, s*.01f,-.112f,.043f, .13f,.18f,.093f, 4f);
                Box(Ink.Black, s*.012f,-.098f,.088f, .068f,.085f,.019f, 4f);
                for (int i = 0; i < 3; ++i)
                    Box(right ? Ink.Orange : Ink.Mint, s*.012f,-.074f-i*.021f,.099f-i*.0015f, .042f,.008f,.006f, 4f);
                Plate(Ink.Black, 0f,-.219f,0f, .119f,.055f,.126f);
                Plate(Ink.Orange, 0f,-.202f,0f, .124f,.021f,.131f);
            }

            void DistantLimbs(bool right, float s)
            {
                bone = right ? Joint.RThigh : Joint.LThigh;
                Shell(Ink.Blue, 0f,0f,0f, new Slice(-Thigh,.136f,.145f),
                    new Slice(-.165f,.184f,.218f,.01f), new Slice(.02f,.163f,.174f));
                Box(Ink.Slate, 0f,-.19f,.082f, .14f,.222f,.077f);
                Box(right ? Ink.Orange : Ink.Edge, s*.097f,-.19f,-.01f, .048f,.168f,.112f);
                Box(Ink.Rubber, 0f,-.339f,0f, .164f,.048f,.175f);
                Tube(Ink.Black, 0f,-Thigh,0f, .081f,.173f, 6,0f,90f);

                bone = right ? Joint.RShin : Joint.LShin;
                Shell(Ink.Blue, 0f,0f,-.008f, new Slice(-Shin,.119f,.146f),
                    new Slice(-.157f,.146f,.189f,-.009f), new Slice(-.031f,.141f,.146f));
                Box(Ink.Slate, 0f,-.021f,.086f, .151f,.162f,.098f, -6f);
                Block(Ink.Orange, new Vector3(0f,.004f,.141f), new Vector3(.084f,.029f,.012f),
                    Quaternion.Euler(0f,0f,s*8f));
                Box(Ink.Edge, 0f,-.236f,.065f, .109f,.271f,.066f, 4f);
                Box(Ink.Ivory, 0f,-.166f,.107f, .087f,.026f,.012f, 4f,0f,-s*14f);
                Box(Ink.Black, 0f,-.37f,0f, .148f,.075f,.16f);
                Box(Ink.Signal, 0f,-.368f,-.083f, .089f,.022f,.014f);

                bone = right ? Joint.RFoot : Joint.LFoot;
                Box(Ink.Black, 0f,-.062f,.044f, .156f,.052f,.296f);
                Shell(Ink.Blue, 0f,0f,0f, new Slice(-.046f,.154f,.291f,.044f),
                    new Slice(.006f,.151f,.283f,.042f), new Slice(.066f,.132f,.149f,-.01f));

                bone = right ? Joint.RArm : Joint.LArm;
                Box(Ink.Blue, 0f,-.145f,0f, .149f,.31f,.158f);
                Box(Ink.Edge, 0f,-.212f,0f, .159f,.042f,.169f);
                Tube(Ink.Rubber, 0f,-Arm,0f, .068f,.142f, 6,0f,90f);
                bone = right ? Joint.RForearm : Joint.LForearm;
                Box(Ink.Blue, 0f,-.116f,0f, .129f,.263f,.144f);
                Box(right ? Ink.Slate : Ink.Ivory, s*.01f,-.112f,.043f, .13f,.18f,.093f, 4f);
                Box(Ink.Black, 0f,-.219f,0f, .119f,.055f,.126f);
            }

            internal static Mesh Weapon(WeaponModel model, string name, bool distant)
            {
                var f = new Forge(capacity: distant ? 480 : 2700);
                if (model.kind == Pattern.P19)
                {
                    // 第三人称紧凑战术手枪（索引 5）：倒角斜切套筒 + 握把 + 枪管冠面
                    f.Plate(Ink.Black, 0f, -.058f, .16f, .036f, .115f, .058f, 14f);
                    f.Plate(Ink.Slate, 0f, -.018f, .225f, .042f, .044f, .21f);
                    f.Plate(Ink.Ivory, 0f, .012f, .225f, .044f, .028f, .195f);
                    f.Tube(Ink.Black, 0f, -.005f, .335f, .012f, .035f, 8);
                    f.Box(Ink.Edge, 0f, -.045f, .275f, .032f, .018f, .075f);
                    f.Plate(Ink.Rubber, .012f, -.068f, .17f, .088f, .092f, .095f);
                    return f.Finish(name);
                }
                if (model.kind == Pattern.BF1)
                {
                    // 第三人称纤细流线蝴蝶刀（索引 6）
                    f.Plate(Ink.Black, .008f, -.026f, .13f, .013f, .017f, .12f);
                    f.Plate(Ink.Teal, -.008f, -.026f, .13f, .013f, .017f, .12f);
                    f.Shell(Ink.Ivory, 0f, -.022f, .225f,
                        new Slice(-.010f, .006f, .06f, -.03f),
                        new Slice(.008f, .005f, .09f, .03f),
                        new Slice(.018f, .002f, .03f, .06f));
                    f.Tube(Ink.Orange, 0f, -.026f, .185f, .010f, .016f, 8, 0f, 90f);
                    f.Plate(Ink.Rubber, 0f, -.035f, .14f, .085f, .080f, .088f);
                    return f.Finish(name);
                }
                if (model.kind == Pattern.HE1)
                {
                    // 第三人称卵形破片手雷（索引 7）
                    f.Shell(Ink.Black, 0f, -.022f, .18f,
                        new Slice(-.052f, .048f, .048f),
                        new Slice(-.024f, .088f, .088f),
                        new Slice(.006f, .094f, .094f),
                        new Slice(.034f, .078f, .078f),
                        new Slice(.050f, .044f, .044f));
                    f.Tube(Ink.Orange, 0f, -.018f, .18f, .051f, .018f, 10, 90f);
                    f.Tube(Ink.Slate, 0f, .040f, .18f, .022f, .028f, 8, 90f);
                    f.Box(Ink.Edge, 0f, .025f, .145f, .024f, .072f, .014f);
                    f.Plate(Ink.Rubber, 0f, -.032f, .165f, .092f, .084f, .092f);
                    return f.Finish(name);
                }
                if (distant)
                {
                    f.Box(Ink.Blue, 0f,-.01f,.041f, .079f,.117f,.168f);
                    f.Box(Ink.Black, 0f,-.078f,.184f, .079f,.152f,.071f);
                    f.Box(Ink.Slate, 0f,0f,.251f, .105f,.13f,.291f);
                    f.Box(model.colour, 0f,.023f,.241f, .11f,.074f,.241f);
                    if (model.kind != Pattern.MR12 && model.kind != Pattern.SR9)
                        f.Box(Ink.Black, 0f,.092f,.218f, .059f,.076f,.089f);
                    if (model.kind == Pattern.Carbine || model.kind == Pattern.Scatter)
                        f.Box(Ink.Blue, 0f,-.013f,.494f, .105f,.133f,.254f);
                    f.Box(Ink.Rubber, -.018f,-.065f,model.support, .15f,.128f,.121f);
                    if (model.kind == Pattern.VX45) f.Compact(true);
                    else if (model.kind == Pattern.MR12) f.Marksman(true);
                    else if (model.kind == Pattern.SR9)
                    {
                        f.Marksman(true);
                        f.Tube(Ink.Black, 0f, .012f, SniperTip - .16f, .034f, .36f, 6);
                        f.Box(Ink.Slate, 0f, .012f, SniperTip - .038f, .072f, .048f, .105f);
                        f.Box(Ink.Orange, 0f, .034f, SniperTip - .038f, .032f, .014f, .062f);
                        f.Tube(Ink.Black, 0f, .132f, .34f, .054f, .48f, 8);
                        f.Box(Ink.Edge, 0f, -.088f, .79f, .076f, .034f, .17f);
                    }
                    else
                    {
                        if (model.kind == Pattern.Scatter)
                        {
                            f.Tube(Ink.Black, 0f,-.065f,.528f, .051f,.263f, 6);
                            f.Tube(Ink.Slate, 0f,0f,ShotgunTip-.081f, .061f,.162f, 8);
                        }
                        else
                        {
                            f.Box(Ink.Blue, 0f,-.116f,.318f, .067f,.213f,.089f, -12f);
                            f.Tube(Ink.Black, 0f,0f,RifleTip-.123f, .033f,.246f, 6);
                            f.Tube(Ink.Blue, 0f,0f,RifleTip-.044f, .043f,.088f, 6);
                        }
                        f.Box(Ink.Orange, 0f,0f,.614f, .108f,.136f,.032f);
                    }
                }
                else
                {
                    f.Receiver(model);
                    switch (model.kind)
                    {
                        case Pattern.Carbine: f.Rifle(); break;
                        case Pattern.Scatter: f.Shotgun(); break;
                        case Pattern.VX45: f.Compact(false); break;
                        case Pattern.MR12: f.Marksman(false); break;
                        case Pattern.SR9:
                            f.Marksman(false);
                            f.Tube(Ink.Black, 0f, .012f, SniperTip - .16f, .032f, .36f, 8);
                            f.Box(Ink.Slate, 0f, .012f, SniperTip - .038f, .074f, .048f, .11f);
                            f.Box(Ink.Black, 0f, .012f, SniperTip - .056f, .078f, .024f, .022f);
                            f.Box(Ink.Black, 0f, .012f, SniperTip - .022f, .078f, .024f, .022f);
                            f.Box(Ink.Orange, 0f, .034f, SniperTip - .038f, .032f, .014f, .064f);
                            f.Tube(Ink.Black, 0f, .132f, .34f, .054f, .48f, 8);
                            f.Tube(Ink.Slate, 0f, .132f, .57f, .058f, .068f, 8);
                            f.Box(Ink.Edge, -.034f, -.088f, .79f, .022f, .028f, .18f);
                            f.Box(Ink.Edge, .034f, -.088f, .79f, .022f, .028f, .18f);
                            break;
                    }
                    f.Gloves(model.support);
                }
                return f.Finish(name);
            }

            void Receiver(WeaponModel model)
            {
                if (model.kind == Pattern.VX45)
                {
                    Plate(Ink.Black, 0f,-.014f,.011f, .065f,.124f,.039f, 4f);
                    for (int s = -1; s <= 1; s += 2)
                        Box(Ink.Edge, s*.028f,-.008f,.078f, .018f,.025f,.13f);
                    Box(Ink.Teal, 0f,-.055f,.038f, .072f,.027f,.086f, -14f);
                }
                else
                {
                    Plate(Ink.Black, 0f,-.018f,-.028f, .082f,.157f,.051f, 5f);
                    Plate(Ink.Slate, 0f,.004f,.051f, .074f,.078f,.15f);
                    Box(Ink.Blue, 0f,-.053f,.043f, .042f,.031f,.159f, -16f);
                }
                Plate(Ink.Black, 0f,-.093f,.177f, .048f,.163f,.059f, 16f);
                Box(Ink.Edge, 0f,-.048f,.215f, .022f,.06f,.014f, 9f);
                Box(Ink.Blue, 0f,-.081f,.23f, .024f,.014f,.089f);
                Plate(Ink.Blue, 0f,0f,.237f, .104f,.125f,.266f);
                Plate(model.colour, 0f,.023f,.239f, .108f,.074f,.24f);
                Box(Ink.Black, 0f,.067f,.234f, .061f,.02f,.31f);
                for (int s = -1; s <= 1; s += 2)
                {
                    Box(Ink.Black, s*.054f,.021f,.235f, .009f,.027f,.126f);
                    Box(Ink.Silver, s*.06f,.022f,.262f, .007f,.017f,.054f);
                    Box(Ink.Teal, s*.059f,.019f,.141f, .011f,.013f,.024f);
                    if (model.kind != Pattern.MR12)
                        Box(Ink.Slate, s*.029f,.099f,.214f, .013f,.05f,.075f, 0f,0f,s*10f);
                }
                if (model.kind == Pattern.MR12) return;
                Box(Ink.Blue, 0f,.124f,.214f, .06f,.014f,.074f);
                Box(Ink.Fire, 0f,.098f,.201f, .043f,.034f,.008f);
            }

            void Rifle()
            {
                Plate(Ink.Blue, 0f,-.116f,.318f, .067f,.213f,.089f, -12f);
                Plate(Ink.Black, 0f,-.202f,.337f, .074f,.042f,.098f, -12f);
                Box(Ink.Orange, 0f,-.163f,.328f, .071f,.026f,.091f, -12f);
                Plate(Ink.Slate, 0f,0f,.495f, .092f,.117f,.284f);
                Box(Ink.Black, 0f,.065f,.478f, .053f,.019f,.261f);
                for (int i = 0; i < 5; ++i)
                {
                    Box(Ink.Black, 0f,.02f,.405f+i*.043f, .096f,.039f,.021f, -22f);
                    Box(Ink.Blue, 0f,.077f,.404f+i*.043f, .059f,.015f,.018f);
                }
                Plate(Ink.Orange, 0f,0f,.614f, .099f,.125f,.032f);
                Tube(Ink.Black, 0f,0f,.693f, .028f,.162f);
                Tube(Ink.Edge, 0f,0f,.669f, .037f,.042f);
                Tube(Ink.Blue, 0f,0f,.805f, .043f,.088f, 8);
                for (int i = 0; i < 3; ++i)
                    Box(Ink.Black, 0f,0f,.779f+i*.022f, .088f,.029f,.012f);
                Tube(Ink.Black, 0f,0f,RifleTip-.004f, .029f,.006f, 8);
                Tube(Ink.Fire, 0f,0f,RifleTip-.0025f, .015f,.005f, 8);
            }

            void Shotgun()
            {
                Tube(Ink.Slate, 0f,0f,.519f, .051f,.338f, 12);
                Tube(Ink.Black, 0f,-.079f,.47f, .038f,.382f);
                Tube(Ink.Orange, 0f,-.079f,.658f, .042f,.042f);
                Plate(Ink.Blue, 0f,-.067f,.456f, .116f,.117f,.222f);
                for (int i = 0; i < 6; ++i)
                    Plate(Ink.Rubber, 0f,-.067f,.382f+i*.031f, .126f,.127f,.016f);
                Box(Ink.Black, 0f,.051f,.502f, .046f,.023f,.289f);
                Box(Ink.Signal, 0f,.066f,.615f, .017f,.023f,.039f);
                for (int i = 0; i < 3; ++i)
                {
                    Tube(Ink.Red, -.065f,-.008f,.243f+i*.039f, .017f,.083f, 8,90f);
                    Tube(Ink.Brass, -.065f,.036f,.243f+i*.039f, .018f,.021f, 8,90f);
                }
                Tube(Ink.Blue, 0f,0f,.686f, .063f,.104f, 12);
                Tube(Ink.Orange, 0f,0f,.689f, .065f,.024f, 12);
                Tube(Ink.Black, 0f,0f,ShotgunTip-.005f, .047f,.008f, 12);
                Tube(Ink.Fire, 0f,0f,ShotgunTip-.0025f, .027f,.005f, 12);
            }

            void Compact(bool far)
            {
                // Swept magazine. A shared octagonal contour retains the curved
                // silhouette under the support glove even in the distant mesh.
                Shell(Ink.Blue, 0f,0f,.282f,
                    new Slice(-.242f,.057f,.069f,.072f),
                    new Slice(-.188f,.058f,.071f,.033f),
                    new Slice(-.121f,.06f,.074f,.009f),
                    new Slice(-.042f,.061f,.074f));
                Box(Ink.Teal, 0f,-.238f,.353f, .072f,.033f,.084f, -32f);
                if (far)
                {
                    Box(Ink.Teal, 0f,0f,.417f, .111f,.119f,.145f);
                    Tube(Ink.Teal, 0f,0f,CompactTip-.053f, .043f,.106f, 8);
                    return;
                }
                Box(Ink.Black, 0f,-.066f,.282f, .073f,.042f,.09f);
                for (int s = -1; s <= 1; s += 2)
                {
                    Box(Ink.Edge, s*.031f,-.137f,.299f, .007f,.094f,.023f, -16f);
                    Box(Ink.Edge, s*.031f,-.201f,.326f, .007f,.05f,.023f, -34f);
                }
                Plate(Ink.Teal, 0f,0f,.418f, .112f,.119f,.148f);
                Box(Ink.Black, 0f,.063f,.426f, .051f,.019f,.105f);
                for (int i = 0; i < 3; ++i)
                    Box(Ink.Blue, 0f,.02f,.382f+i*.033f, .116f,.043f,.015f, -25f);
                Tube(Ink.Rubber, 0f,0f,.496f, .04f,.063f, 8);
                Tube(Ink.Teal, 0f,0f,.535f, .046f,.064f, 10);
                Tube(Ink.Mint, 0f,0f,.552f, .048f,.009f, 10);
                Tube(Ink.Black, 0f,0f,CompactTip-.004f, .035f,.008f, 10);
            }

            void Marksman(bool far)
            {
                const float lensY = .14f;
                Box(Ink.Blue, 0f,-.102f,.302f, .081f,.15f,.111f, -5f);
                Box(Ink.Black, 0f,.082f,.348f, .064f,.058f,.21f);
                if (far)
                {
                    Box(Ink.Sand, 0f,0f,.536f, .105f,.119f,.383f);
                    Tube(Ink.Blue, 0f,0f,.805f, .03f,.178f, 6);
                    Tube(Ink.Rubber, 0f,0f,MarksmanTip-.128f, .048f,.256f, 8);
                    Tube(Ink.Rubber, 0f,lensY,.317f, .048f,.337f, 8);
                    Tube(Ink.Black, 0f,lensY,.479f, .064f,.117f, 8);
                    return;
                }

                Plate(Ink.Black, 0f,-.169f,.307f, .091f,.03f,.121f, -5f);
                Plate(Ink.Sand, 0f,0f,.536f, .106f,.122f,.385f);
                Box(Ink.Blue, 0f,.066f,.548f, .057f,.019f,.331f);
                Box(Ink.Brass, 0f,-.051f,.584f, .082f,.029f,.272f);
                for (int i = 0; i < 4; ++i)
                    Box(Ink.Rubber, 0f,.016f,.489f+i*.057f, .109f,.022f,.037f, -14f);
                Tube(Ink.Blue, 0f,0f,.81f, .029f,.203f, 10);
                Tube(Ink.Brass, 0f,0f,.743f, .044f,.042f, 10);
                Tube(Ink.Black, 0f,0f,.876f, .04f,.065f, 10);
                Tube(Ink.Rubber, 0f,0f,MarksmanTip-.13f, .048f,.252f, 12);
                Tube(Ink.Slate, 0f,0f,.904f, .05f,.029f, 12);
                Tube(Ink.Slate, 0f,0f,MarksmanTip-.021f, .05f,.03f, 12);
                Tube(Ink.Black, 0f,0f,MarksmanTip-.004f, .032f,.008f, 12);

                // Oversize objective bell, separate eyepiece, bridged rings and
                // a recessed blue-green lens. The scope stays on the same opaque mesh.
                Tube(Ink.Blue, 0f,lensY,.328f, .037f,.296f, 10);
                Tube(Ink.Black, 0f,lensY,.193f, .052f,.091f, 12);
                Tube(Ink.Slate, 0f,lensY,.167f, .054f,.019f, 12);
                for (int i = 0; i < 2; ++i)
                    Tube(Ink.Sand, 0f,lensY,.264f+i*.132f, .046f,.029f, 10);
                Tube(Ink.Black, 0f,.18f,.332f, .032f,.054f, 8,90f);
                Tube(Ink.Slate, .038f,lensY,.332f, .028f,.042f, 8,0f,90f);
                Tube(Ink.Rubber, 0f,lensY,.481f, .063f,.107f, 12);
                Tube(Ink.Brass, 0f,lensY,.505f, .065f,.013f, 12);
                Tube(Ink.Black, 0f,lensY,.535f, .054f,.012f, 12);
                Tube(Ink.Teal, 0f,lensY,.541f, .042f,.006f, 12);
            }

            void Gloves(float support)
            {
                Plate(Ink.Rubber, .017f,-.089f,.181f, .099f,.109f,.115f, 12f);
                Plate(Ink.Slate, .061f,-.086f,.167f, .026f,.077f,.083f, 12f);
                Box(Ink.Rubber, .039f,-.055f,.226f, .043f,.025f,.076f, -7f);
                Plate(Ink.Black, -.032f,-.075f,support, .115f,.103f,.118f, 0f,-12f);
                Plate(Ink.Slate, -.083f,-.056f,support, .033f,.082f,.11f, 0f,-12f,-21f);
                for (int i = 0; i < 4; ++i)
                {
                    Box(Ink.Blue, -.017f,-.063f-i*.022f,.224f-i*.005f, .074f,.019f,.029f, 12f);
                    Box(Ink.Rubber, .035f,-.069f,support-.042f+i*.028f, .068f,.077f,.024f, 0f,0f,-12f);
                }
            }

            internal static Mesh Ignition()
            {
                var f = new Forge();
                f.Tube(Ink.White, 0f,0f,.045f, .035f,.096f, 7);
                for (int i = 0; i < 6; ++i)
                {
                    float a = Cycle*i/6f;
                    Vector3 r = new Vector3(Mathf.Cos(a),Mathf.Sin(a),0f);
                    Vector3 t = new Vector3(-r.y,r.x,0f);
                    Vector3 tip = r * (i%3 == 0 ? .105f : .048f) + Vector3.forward * (i%2 == 0 ? .224f : .131f);
                    Vector3 l = r*.024f-t*.019f, h = r*.024f+t*.019f, mid = Vector3.forward*.119f;
                    f.Face(Ink.Amber,l,h,tip);
                    f.Face(Ink.White,l,tip,mid);
                    f.Face(Ink.Fire,tip,h,mid);
                    f.Face(Ink.Amber,h,l,mid);
                }
                return f.Finish("Plume");
            }

            internal static Mesh Shield()
            {
                // Spawn protection is painted onto the armour. Low, static
                // brackets keep it legible from behind cover without a face cage.
                var f = new Forge();
                for (int i = 0; i < 8; ++i)
                {
                    float a = i*45f + 22.5f;
                    float x = Mathf.Sin(a*Mathf.Deg2Rad), z = Mathf.Cos(a*Mathf.Deg2Rad);
                    f.Box(i%2 == 0 ? Ink.Mint : Ink.Teal, .393f*x,.058f,.393f*z, .192f,.021f,.013f, 0f,a);
                    if ((i & 1) == 0)
                        f.Box(Ink.Mint, .393f*x,.116f,.393f*z, .027f,.096f,.013f, 0f,a);
                }
                return f.Finish("Phase guard");
            }
        }
    }
}
