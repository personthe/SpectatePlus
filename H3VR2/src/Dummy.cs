using System.Collections.Generic;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace SpectatePlus
{
    // Your body and clothes. The game only has them behind mirrors, so this is a copy of the mirror's
    // body, stood where you are and drawn by the spectator camera alone.
    internal class Dummy
    {
        private static GameObject _kept;        // a bare copy, so scenes without a mirror have one too
        private PlayerMirrorBody _body;
        private GameObject _go;
        private float _retry;
        private Renderer[] _renderers = new Renderer[0];
        private SosigSkinner[] _skinners = new SosigSkinner[0];
        private static readonly System.Reflection.MethodInfo Skin = AccessTools.Method(typeof(SosigSkinner), "ApplySkinning");
        private float _listed = -10f;
        private bool _usingMirror;

        private static bool _fromMirror;
        private static PlayerMirrorBody _ours;

        // a body one of our mods has already put together: its segments are plain, with no physics to copy
        private static bool Made(PlayerMirrorBody b)
        {
            var bone = b.skeleton != null ? b.skeleton.Bone0 : null;
            return bone == null || bone.name.StartsWith("SpectatePlus");
        }

        // picks up a mirror's body whenever the scene has one; the small one on the wrist will do until then
        public static void Remember()
        {
            if (_kept != null && _fromMirror) return;
            PlayerMirrorBody best = null;
            foreach (var b in Object.FindObjectsByType<PlayerMirrorBody>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (b == _ours || b.transform.root.name.StartsWith("SpectatePlus") || Made(b)) continue;
                if (best == null || b.orientation == PlayerMirrorBody.Orientation.Mirror) best = b;
            }
            if (best == null) return;
            bool mirror = best.orientation == PlayerMirrorBody.Orientation.Mirror;
            if (_kept != null && !mirror) return;
            if (_kept != null) Object.Destroy(_kept.transform.parent.gameObject);
            var holder = new GameObject("SpectatePlus body template");
            holder.SetActive(false);
            Object.DontDestroyOnLoad(holder);
            _kept = Copy(best, holder.transform);
            Vector3 size = best.transform.lossyScale;
            // the wrist one is shrunk to fit the menu, so it goes back to life size
            _kept.transform.localScale = mirror ? new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z)) : Vector3.one;
            _fromMirror = mirror;
            string path = best.name;
            for (Transform t = best.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
            Plugin.Log.LogInfo("Body source: " + path + ", " + best.orientation + ", scale " + size.ToString("F3") + ", own " + best.transform.localScale.ToString("F3"));
        }

        // a copy of the body without the clothes the source is wearing, which its own setup adds again
        private static GameObject Copy(PlayerMirrorBody source, Transform inactiveParent)
        {
            var copy = Object.Instantiate(source.gameObject, inactiveParent);
            var renderers = Traverse.Create(source).Field("wearableRenderers").GetValue() as System.Array;
            if (renderers != null)
            {
                var worn = new List<Transform>();
                foreach (object r in renderers)
                {
                    var objects = r == null ? null : Traverse.Create(r).Field("gameObjects").GetValue() as System.Collections.IEnumerable;
                    if (objects == null) continue;
                    foreach (object o in objects)
                    {
                        var go = o as GameObject;
                        if (go == null || !go.transform.IsChildOf(source.transform)) continue;
                        var path = new Stack<int>();
                        for (Transform t = go.transform; t != source.transform; t = t.parent) path.Push(t.GetSiblingIndex());
                        Transform at = copy.transform;
                        foreach (int i in path) at = at != null && i < at.childCount ? at.GetChild(i) : null;
                        if (at != null) worn.Add(at);
                    }
                }
                foreach (var t in worn) Object.DestroyImmediate(t.gameObject);
            }
            return copy;
        }

        private void Spawn()
        {
            Remember();
            if (_kept == null) return;
            var holder = new GameObject("SpectatePlus body");
            holder.SetActive(false);
            _go = Object.Instantiate(_kept, holder.transform);
            _go.name = "SpectatePlus body";
            _body = _go.GetComponent<PlayerMirrorBody>();
            _body.enabled = false;              // stepped from Pose, once it has been moved
            _body.orientation = PlayerMirrorBody.Orientation.Mirror;
            _ours = _body;
            _headOffset = Traverse.Create(_body).Field("headRefOffset").GetValue<Vector3>();
            Strip();
            OwnBones();
            foreach (string name in new[] { "leftHand", "rightHand" })
            {
                // your real gloves are already in the picture
                var hand = Traverse.Create(_body).Field(name).GetValue() as Transform;
                if (hand != null) hand.gameObject.SetActive(false);
            }
            holder.SetActive(true);
            _go.SetActive(true);
            _go.transform.SetParent(null, true);
            Object.Destroy(holder);
            _listed = -10f; _usingMirror = _fromMirror;
            Plugin.Log.LogInfo("Body copied, " + _go.GetComponentsInChildren<SosigSkinner>(true).Length + " skins.");
        }

        // The copied segments belong to the game's physics, which keeps them where they were copied
        // from. The skin gets four plain ones instead, which nothing but this mod can move.
        private void OwnBones()
        {
            var skeleton = _body.skeleton;
            var bones = new List<SosigSkeleton.Bone>();
            for (int i = 0; i < 4; i++) bones.Add(Traverse.Create(skeleton).Field("bone" + i).GetValue<SosigSkeleton.Bone>());
            var old = new List<Transform>();
            foreach (var b in bones) old.Add(b.transform);
            string was = "";
            for (int i = 0; i < 4; i++)
            {
                bool inside = old[i] != null && old[i].IsChildOf(_go.transform);
                _bone[i] = new GameObject("SpectatePlus bone " + i).transform;
                _bone[i].SetParent(_go.transform, false);
                if (inside)
                {
                    // anything drawn on a segment comes across with it
                    var carried = new List<Transform>();
                    foreach (Transform child in old[i])
                        if (!old.Contains(child) && child.GetComponentInChildren<Renderer>(true) != null) carried.Add(child);
                    foreach (var child in carried) child.SetParent(_bone[i], false);
                }
                was += " " + (old[i] == null ? "none" : old[i].name + (inside ? "" : " (outside the copy)"));
                bones[i].transform = _bone[i];
            }
            Plugin.Log.LogInfo("Body segments replaced:" + was);
        }

        // nothing of it can be touched, shot or simulated
        private void Strip()
        {
            foreach (var j in _go.GetComponentsInChildren<VirtualJoint>(true)) Object.DestroyImmediate(j);
            foreach (var r in _go.GetComponentsInChildren<VirtualRigidbody>(true)) Object.DestroyImmediate(r);
            foreach (var r in _go.GetComponentsInChildren<CompoundRigidbody>(true)) Object.DestroyImmediate(r);
            foreach (var j in _go.GetComponentsInChildren<Joint>(true)) Object.DestroyImmediate(j);
            foreach (var r in _go.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(r);
            foreach (var c in _go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
        }

        // a problem with the body must never stop the camera
        public void Pose()
        {
            if (_broken) return;
            try { Follow(); }
            catch (System.Exception e)
            {
                _broken = true;
                Plugin.Log.LogError("The body is off until it is next switched on: " + e);
                Show(false, false);
            }
        }

        private void Follow()
        {
            if (_go != null && _fromMirror && !_usingMirror)
            {
                Object.Destroy(_go); _go = null; _renderers = new Renderer[0];
                if (_driver != null) { Object.Destroy(_driver); _driver = null; _lead = null; }
            }
            if (_driver != null && Time.time - _listed > 1f) Conceal();    // its clothes load late too
            if (_go == null)
            {
                if (Time.time < _retry) return;
                _retry = Time.time + 2f;
                Spawn();
                if (_go == null) return;
            }
            Hang();
            if (Time.time - _listed > 1f)       // clothes load a moment later, and can be changed
            {
                Strip();
                _renderers = _go.GetComponentsInChildren<Renderer>(true);
                _skinners = _go.GetComponentsInChildren<SosigSkinner>(true);
                // hats, glasses and the like, fixed to the head
                _onHead = new bool[_renderers.Length];
                for (int i = 0; i < _renderers.Length; i++)
                    _onHead[i] = _renderers[i].transform.IsChildOf(_bone[3]) && _renderers[i].GetComponent<SosigSkinner>() == null;
                _listed = Time.time;
            }
        }

        // The motion is the game's own: a second, untouched mirror body runs the game's mirror code and
        // physics with its mirror far off to one side. What it does is flipped back and copied here.
        private GameObject _driver, _ground;
        private PlayerMirrorBody _mirror;
        private readonly Transform[] _from = new Transform[4];
        private Rigidbody _lead;
        private Renderer[] _unseen = new Renderer[0];
        private const float Away = 200f;

        private Vector3 Neck { get { return Body.Head.position - Body.Head.rotation * _headOffset; } }

        private void Drive()
        {
            if (_ground != null) Object.Destroy(_ground);
            var plane = Body.Forward;
            float floor = Body.Floor;
            Vector3 neck = Neck;
            var holder = new GameObject("SpectatePlus driver holder");
            holder.SetActive(false);
            _driver = Object.Instantiate(_kept, holder.transform);
            _driver.SetActive(false);
            _driver.transform.SetParent(null, false);
            Object.Destroy(holder);
            _driver.name = "SpectatePlus driver";
            _driver.transform.SetPositionAndRotation(new Vector3(neck.x, floor, neck.z) + plane * Away, Quaternion.LookRotation(-plane));      // the mirror faces you, so the image faces its front
            _mirror = _driver.GetComponent<PlayerMirrorBody>();
            var skeleton = _mirror.skeleton;
            _from[0] = skeleton.Bone0; _from[1] = skeleton.Bone1; _from[2] = skeleton.Bone2; _from[3] = skeleton.Bone3;
            if (!_fromMirror || _from[0].GetComponent<Rigidbody>() == null) AddPhysics();
            // Joints take the pose they start in as straight, and the copy may have been made mid-bend. So it is
            // straightened before it wakes, as the mirror does each time you step up to it.
            string joined = "";
            Vector3 at = Flip(neck);
            _from[3].SetPositionAndRotation(at, _driver.transform.rotation);
            for (int i = 2; i >= 0; i--)
            {
                var joint = _from[i].GetComponent<Joint>();
                Vector3 up = Vector3.up * 0.4f;
                if (joint != null && !joint.autoConfigureConnectedAnchor) up = _driver.transform.rotation * (joint.anchor - joint.connectedAnchor);
                at -= up;
                _from[i].SetPositionAndRotation(at, _driver.transform.rotation);
                joined += " " + up.ToString("F2");
            }
            // the ground, for this body alone: nothing of the level can touch it over there
            int own = 31;
            for (int i = 31; i > 7; i--) if (string.IsNullOrEmpty(LayerMask.LayerToName(i))) { own = i; break; }
            _ground = new GameObject("SpectatePlus floor");
            _ground.layer = own;
            _ground.AddComponent<BoxCollider>().size = new Vector3(60f, 1f, 60f);
            _ground.transform.position = new Vector3(_from[3].position.x, floor - 0.5f, _from[3].position.z);
            _driver.SetActive(true);
            _lead = _from[3].GetComponent<Rigidbody>();
            foreach (var t in _from)
            {
                var rb = t.GetComponent<Rigidbody>();
                if (rb != null) { rb.useGravity = true; rb.detectCollisions = true; rb.sleepThreshold = 0f; rb.interpolation = RigidbodyInterpolation.Interpolate; }
                var c = t.GetComponent<Collider>();
                if (c == null) continue;
                t.gameObject.layer = own;
                c.enabled = true;
                c.isTrigger = false;
                c.includeLayers = 1 << own;
                c.excludeLayers = ~(1 << own);
                c.layerOverridePriority = 100;
            }
            Plugin.Log.LogInfo("Body at start, eyes " + _headOffset.ToString("F2") + " from the head: " + State());
            foreach (string name in new[] { "leftHand", "rightHand" })
            {
                var hand = Traverse.Create(_mirror).Field(name).GetValue() as Transform;
                if (hand != null) hand.gameObject.SetActive(false);
            }
            Conceal();
            Plugin.Log.LogInfo("Body driver: bending " + _mirror.bending + ", layer " + own + ", spacing" + joined + ", play space " + (Body.Playspace.position.y - floor).ToString("F2") + " above the ground");
        }

        // The little body on the wrist has the mirror body's bones but none of its physics, so a level
        // entered without passing a mirror gets the mirror's own settings put on here.
        private void AddPhysics()
        {
            _mirror.enabled = true;
            _mirror.orientation = PlayerMirrorBody.Orientation.Mirror;
            _mirror.bending = PlayerMirrorBody.Bending.Physics;
            for (int i = 0; i < 4; i++)
            {
                var go = _from[i].gameObject;
                var rb = go.GetComponent<Rigidbody>();
                if (rb == null) rb = go.AddComponent<Rigidbody>();
                rb.mass = 20f;
                rb.linearDamping = i == 3 ? 0.2f : 0.4f;
                rb.angularDamping = i == 3 ? 0.3f : 0.6f;
                rb.isKinematic = i == 3;
                var capsule = go.GetComponent<CapsuleCollider>();
                if (capsule == null) capsule = go.AddComponent<CapsuleCollider>();
                capsule.radius = 0.15f;
                capsule.height = 0.6f;
                capsule.direction = 1;
                capsule.center = Vector3.zero;
            }
            for (int i = 0; i < 3; i++)
            {
                var j = _from[i].gameObject.GetComponent<ConfigurableJoint>();
                if (j == null) j = _from[i].gameObject.AddComponent<ConfigurableJoint>();
                j.connectedBody = _from[i + 1].GetComponent<Rigidbody>();
                j.anchor = Vector3.up * 0.2f;
                j.autoConfigureConnectedAnchor = false;
                j.connectedAnchor = Vector3.down * 0.2f;
                j.axis = Vector3.up;
                j.secondaryAxis = Vector3.right;
                j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Locked;
                j.angularXMotion = ConfigurableJointMotion.Locked;
                j.angularYMotion = j.angularZMotion = ConfigurableJointMotion.Limited;
                j.angularYZLimitSpring = new SoftJointLimitSpring { spring = 250f, damper = 60f };
                j.angularYLimit = new SoftJointLimit { limit = 10f };
                j.angularZLimit = new SoftJointLimit { limit = 10f };
                j.rotationDriveMode = RotationDriveMode.Slerp;
                j.slerpDrive = new JointDrive { positionSpring = 5f, positionDamper = 80f, maximumForce = float.MaxValue, useAcceleration = true };
            }
        }

        private void Conceal()
        {
            _unseen = _driver.GetComponentsInChildren<Renderer>(true);
            foreach (var r in _unseen) r.forceRenderingOff = true;
        }

        // the same reflection the game's mirror code makes; doing it twice gives you back
        private Vector3 Flip(Vector3 p)
        {
            Vector3 l = _driver.transform.InverseTransformPoint(p);
            l.z = -l.z;
            return _driver.transform.TransformPoint(l);
        }

        private Quaternion Flip(Quaternion q)
        {
            Quaternion plane = _driver.transform.rotation, l = Quaternion.Inverse(plane) * q;
            Vector3 f = l * Vector3.forward, u = l * Vector3.up;
            f.z = -f.z;
            u.z = -u.z;
            return plane * Quaternion.LookRotation(f, u);
        }

        private string State()
        {
            string text = "gravity " + Physics.gravity.y.ToString("F1") + ", floor " + (_ground.transform.position.y + 0.5f).ToString("F2");
            for (int i = 0; i < 4; i++)
            {
                var t = _from[i];
                var rb = t.GetComponent<Rigidbody>();
                text += "; " + i + " at " + (Flip(t.position) - Neck).ToString("F2") + " y " + t.position.y.ToString("F2");
                if (rb == null) { text += " no body"; continue; }
                text += (rb.useGravity ? " falls" : " weightless") + (rb.isKinematic ? " kinematic" : "") + (rb.IsSleeping() ? " asleep" : "")
                    + (rb.detectCollisions ? "" : " no-collide") + " speed " + rb.linearVelocity.magnitude.ToString("F2") + " drag " + rb.linearDamping.ToString("F1")
                    + "/" + rb.angularDamping.ToString("F1") + (rb.constraints == RigidbodyConstraints.None ? "" : " " + rb.constraints);
                var j = t.GetComponent<ConfigurableJoint>();
                if (j != null) text += " spring " + j.slerpDrive.positionSpring.ToString("F0") + "/" + j.angularXDrive.positionSpring.ToString("F0");
                foreach (var c in t.GetComponentsInChildren<Collider>(true)) text += " " + c.GetType().Name + (c.enabled ? "" : " off") + (c.isTrigger ? " trigger" : "");
            }
            return text;
        }

        // each physics step: keep its floor under it, and carry it along when you teleport
        public void Step()
        {
            if (_broken || _driver == null) return;
            try
            {
                float floor = Body.Floor;
                Vector3 target = Flip(Neck), ground = _ground.transform.position;
                if (Mathf.Abs(ground.y - (floor - 0.5f)) > 0.001f || new Vector2(ground.x - target.x, ground.z - target.z).sqrMagnitude > 100f)
                    _ground.transform.position = new Vector3(target.x, floor - 0.5f, target.z);
                if (_lead == null) return;
                for (int i = 0; i < 3; i++)
                {
                    var rb = _from[i].GetComponent<Rigidbody>();
                    if (rb == null) continue;
                    rb.WakeUp();
                    // some levels, or the game itself, may leave these without weight
                    if (!rb.useGravity || Physics.gravity.y > -1f) rb.AddForce(Vector3.down * 9.81f, ForceMode.Acceleration);
                }
                Give();
                Vector3 moved = target - _lead.position;
                if (moved.sqrMagnitude < 1f) return;
                foreach (var t in _from)
                {
                    var rb = t.GetComponent<Rigidbody>();
                    if (rb == null) continue;
                    rb.position += moved;
                    t.position += moved;
                    if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                }
            }
            catch (System.Exception e) { Break(e); }
        }

        private float LookingDown
        {
            get { return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(15f, 65f, Mathf.Asin(Mathf.Clamp(-Body.Head.forward.y, -1f, 1f)) * Mathf.Rad2Deg)); }
        }

        // The top joint will only bend a little, so the body follows your head's tilt and swings out behind
        // you. Looking down, it is let go, and the weight of the chain hangs it straight.
        private void Give()
        {
            var j = _from[2].GetComponent<ConfigurableJoint>();
            if (j == null) return;
            float t = LookingDown;
            var limit = new SoftJointLimit { limit = Mathf.Lerp(10f, 100f, t) };
            j.angularYLimit = limit;
            j.angularZLimit = limit;
            var drive = j.slerpDrive;
            drive.positionSpring = Mathf.Lerp(5f, 0f, t);
            j.slerpDrive = drive;
        }

        private void Hang()
        {
            Vector3 neck = Neck;
            float floor = Body.Floor;
            Quaternion yaw = Quaternion.LookRotation(Body.Forward);
            _go.transform.SetPositionAndRotation(new Vector3(neck.x, floor, neck.z), yaw);
            if (_driver == null) Drive();
            // physics runs a little behind, so the whole body is carried onto where your head is right now
            Vector3 late = neck - Flip(_from[3].position);
            for (int i = 0; i < 3; i++) _bone[i].SetPositionAndRotation(Flip(_from[i].position) + late, Flip(_from[i].rotation));
            _bone[3].SetPositionAndRotation(neck, Body.Head.rotation);
        }

        private readonly Transform[] _bone = new Transform[4];
        private Vector3 _headOffset;
        private bool _broken;

        private void Break(System.Exception e)
        {
            _broken = true;
            Plugin.Log.LogError("The body is off until it is next switched on: " + e);
            Show(false, false);
        }

        private bool[] _onHead = new bool[0];
        private static readonly AccessTools.FieldRef<SosigSkeleton, int> Cached = AccessTools.FieldRefAccess<SosigSkeleton, int>("frameMatricesFrame");
        private static readonly int HeadMatrix = (int)AccessTools.Field(typeof(SosigSkeleton), "prop_bone3").GetValue(null);
        private static readonly int ChestMatrix = (int)AccessTools.Field(typeof(SosigSkeleton), "prop_bone2").GetValue(null);
        private MaterialPropertyBlock _block;

        // called for every camera just before it draws: whether it gets the body, and whether without the head
        public void Show(bool on, bool headless)
        {
            for (int i = 0; i < _renderers.Length; i++)
                if (_renderers[i] != null) _renderers[i].forceRenderingOff = !on || (headless && i < _onHead.Length && _onHead[i]);
            if (!on || _broken || _go == null || _bone[3] == null) return;
            try
            {
                Hang();
                foreach (var s in _skinners)
                    if (s != null && s.isActiveAndEnabled && s.skeleton != null) Dress(s, headless);
            }
            catch (System.Exception e) { Break(e); }
        }

        private void Dress(SosigSkinner s, bool headless)
        {
            Cached(s.skeleton) = -1;            // it would hand out the last camera's shape again
            Skin.Invoke(s, null);
            if (!headless) return;
            // the head goes on straight from the chest, pressed down to a low round end, so the body
            // stays closed and its full width whichever way you look
            var r = s.Renderer;
            bool block = RenderUtils.ShouldUsePropertyBlock(s.gameObject);
            if (_block == null) _block = new MaterialPropertyBlock();
            if (block) r.GetPropertyBlock(_block);
            Matrix4x4 chest = block ? _block.GetMatrix(ChestMatrix) : r.material.GetMatrix(ChestMatrix);
            Transform space = s.skeleton.transform;
            Vector3 joint = space.InverseTransformPoint(_bone[2].position + _bone[2].up * 0.2f), up = space.InverseTransformDirection(_bone[2].up);
            const float less = 0.25f - 1f;
            Matrix4x4 press = Matrix4x4.identity;
            for (int a = 0; a < 3; a++)
                for (int b = 0; b < 3; b++) press[a, b] += less * up[a] * up[b];
            Vector3 stay = joint - press.MultiplyVector(joint);
            press.SetColumn(3, new Vector4(stay.x, stay.y, stay.z, 1f));
            if (block)
            {
                _block.SetMatrix(HeadMatrix, press * chest);
                r.SetPropertyBlock(_block);
            }
            else r.material.SetMatrix(HeadMatrix, press * chest);
        }

        public void Destroy()
        {
            if (_go != null) Object.Destroy(_go);
            if (_driver != null) Object.Destroy(_driver);
            if (_ground != null) Object.Destroy(_ground);
        }
    }
}
