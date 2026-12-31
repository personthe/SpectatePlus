using FistVR;
using HarmonyLib;
using UnityEngine;

namespace SpectatePlus
{
    // A grabbable object that keeps its place relative to your body.
    internal class Handle : FVRInteractiveObject
    {
        public Collider Grip;
        public Vector3 InHandOffset;
        public Vector3 LocalPos;
        public Quaternion LocalRot;
        public Vector3 SetPos;          // where you last put it, relative to your body
        public Quaternion SetRot;
        private float _reclip;

        private bool _far, _inHand;
        private Vector3 _offset;
        private Quaternion _startRot, _rotOffset;
        // a laser hold: how far down the beam, and which spot on the object sits there
        private float _reach;
        private Vector3 _spot;
        private Quaternion _startAim;

        public static void Anchor(out Vector3 origin, out Quaternion yaw)
        {
            FVRPlayerBody body = GM.CurrentPlayerBody;
            Transform space = body.Head.parent != null ? body.Head.parent : body.transform;
            Transform torso = body.Torso != null ? body.Torso : body.Head;
            origin = new Vector3(torso.position.x, space.position.y, torso.position.z);
            Transform facing = Plugin.TurnWithBody.Value ? torso : space;
            yaw = Quaternion.Euler(0f, facing.eulerAngles.y, 0f);
        }

        // the tripod, and a pinned screen, stay in the world instead of following you
        public bool World;

        // the mount camera can be clipped onto a rail
        public bool Clips;
        private FVRFireArmAttachmentMount _rail, _near;
        private Vector3 _railPos, _nearPos;
        private Quaternion _railRot, _nearRot;
        private bool _wasHeld;
        private FVRFireArmAttachmentMount[] _rails;
        private float _scanned;

        private const float SnapDistance = 0.08f;

        private void FindRail()
        {
            _near = null;
            if (_rails == null || Time.time - _scanned > 0.5f)
            {
                _rails = Object.FindObjectsOfType<FVRFireArmAttachmentMount>();
                _scanned = Time.time;
            }
            float best = SnapDistance;
            Vector3 at = transform.position;
            foreach (FVRFireArmAttachmentMount m in _rails)
            {
                if (m == null || m.Type != FVRFireArmAttachementMountType.Picatinny ||
                    m.Point_Front == null || m.Point_Rear == null) continue;
                Vector3 a = m.Point_Rear.position, ab = m.Point_Front.position - a;
                float t = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector3.Dot(at - a, ab) / ab.sqrMagnitude) : 0f;
                Vector3 onRail = a + ab * t;
                float d = Vector3.Distance(at, onRail);
                if (d >= best) continue;
                best = d;
                _near = m;
                // look where the gun points, upright with the gun whichever side the rail is on
                Transform gun = m.MyObject != null ? m.MyObject.transform : m.transform;
                _nearPos = onRail + m.transform.up * 0.024f;
                // forwards or backwards, whichever way you are holding it
                Vector3 facing = m.transform.forward;
                if (Vector3.Dot(transform.forward, facing) < 0f) facing = -facing;
                _nearRot = Quaternion.LookRotation(facing, gun.up);
            }
        }

        // shows the small camera sitting on the rail while you are still holding it
        public void Preview(Transform model)
        {
            if (_near != null)
            {
                model.position = _nearPos;
                model.rotation = _nearRot;
            }
            else
            {
                model.localPosition = Vector3.zero;
                model.localRotation = Quaternion.identity;
            }
        }

        public bool Clipped { get { return _rail != null; } }

        private Vector3 _homePos;
        private Quaternion _homeRot;

        public void SetHome()
        {
            _homePos = LocalPos;
            _homeRot = LocalRot;
        }

        // comes off whatever it is clipped to and goes back to where it started
        public void Return()
        {
            ForceBreakInteraction();
            Puller = null;
            _rail = null;
            _near = null;
            _wasHeld = false;
            LocalPos = _homePos;
            LocalRot = _homeRot;
        }

        public void Remember()
        {
            Note();
            SetPos = LocalPos;
            SetRot = LocalRot;
        }

        // the pose to take to the next level: one left standing in the world keeps where you set it
        public Vector3 KeepPos { get { return World ? SetPos : LocalPos; } }
        public Quaternion KeepRot { get { return World ? SetRot : LocalRot; } }

        public void Restore(Vector3 pos, Quaternion rot, bool world, bool clipped)
        {
            World = world;
            LocalPos = SetPos = pos;
            LocalRot = SetRot = rot;
            Vector3 origin;
            Quaternion yaw;
            Anchor(out origin, out yaw);
            transform.position = origin + yaw * LocalPos;
            transform.rotation = yaw * LocalRot;
            // your gear can load a moment after you do, so look for the rail for a while
            _reclip = clipped ? Time.time + 8f : 0f;
        }

        private void Clip()
        {
            _rail = _near;
            _railPos = _rail.transform.InverseTransformPoint(_nearPos);
            _railRot = Quaternion.Inverse(_rail.transform.rotation) * _nearRot;
            _near = null;
        }

        // follows where it is now, without counting as you placing it
        private void Note()
        {
            Vector3 origin;
            Quaternion yaw;
            Anchor(out origin, out yaw);
            Quaternion inv = Quaternion.Inverse(yaw);
            LocalPos = inv * (transform.position - origin);
            LocalRot = inv * transform.rotation;
        }

        // while held the hand decides where it is, otherwise the rail or the body does
        public void Follow()
        {
            if (Puller != null)
            {
                bool holding = Puller.Input.GripPressed || Puller.Input.TriggerPressed;
                if (holding && Puller.CurrentInteractable == null) Move(Puller);
                else Puller = null;
            }
            if (IsHeld || Puller != null)
            {
                _wasHeld = true;
                _rail = null;
                _reclip = 0f;
                if (Clips) FindRail();
                Remember();
                return;
            }
            if (_wasHeld)
            {
                _wasHeld = false;
                if (_near != null) Clip();
            }
            else if (_reclip > Time.time && _rail == null)
            {
                FindRail();
                if (_near != null) Clip();
            }
            if (_rail != null)
            {
                transform.position = _rail.transform.TransformPoint(_railPos);
                transform.rotation = _rail.transform.rotation * _railRot;
                Note();
                return;
            }
            if (World)
            {
                Note();
                return;
            }
            Vector3 origin;
            Quaternion yaw;
            Anchor(out origin, out yaw);
            transform.position = origin + yaw * LocalPos;
            transform.rotation = yaw * LocalRot;
        }

        // A laser hold is tracked here, not by the game's hand, so it works with grip or trigger
        // whatever grab button the controller mode uses.
        public FVRViveHand Puller;

        public void LaserPickUp(FVRViveHand hand, Vector3 point)
        {
            Grab(hand);
            _far = true;
            Puller = hand;
            _reach = Vector3.Distance(hand.Input.OneEuroPointingPos, point);
            _spot = Quaternion.Inverse(transform.rotation) * (point - transform.position);
            _startAim = hand.Input.OneEuroPointRotation;
        }

        // keeps the beam drawn out to the spot being held
        public void DrawBeam(FVRViveHand hand)
        {
            if (_inHand || hand.GrabLaser == null) return;
            GameObject beam = hand.GrabLaser.gameObject;
            if (!beam.activeSelf) beam.SetActive(true);
            hand.GrabLaser.position = hand.Input.OneEuroPointingPos;
            hand.GrabLaser.rotation = hand.Input.OneEuroPointRotation;
            hand.GrabLaser.localScale = new Vector3(0.004f, 0.004f, _reach);
            if (hand.BlueLaser != null) hand.BlueLaser.SetActive(true);
            if (hand.RedLaser != null) hand.RedLaser.SetActive(false);
        }

        // turns the mount camera to look the other way
        public void Flip()
        {
            Quaternion turned = Quaternion.AngleAxis(180f, transform.up) * transform.rotation;
            if (_rail != null) _railRot = Quaternion.Inverse(_rail.transform.rotation) * turned;
            transform.rotation = turned;
            Remember();
        }

        private void Grab(FVRViveHand hand)
        {
            _far = false;
            _inHand = false;
            Transform h = hand.transform;
            _startRot = transform.rotation;
            _offset = Quaternion.Inverse(h.rotation) * (transform.position - h.position);
            _rotOffset = Quaternion.Inverse(h.rotation) * transform.rotation;
        }

        public override void BeginInteraction(FVRViveHand hand)
        {
            base.BeginInteraction(hand);
            Puller = null;
            Grab(hand);
        }

        public override void UpdateInteraction(FVRViveHand hand)
        {
            base.UpdateInteraction(hand);
            Move(hand);
        }

        private void Move(FVRViveHand hand)
        {
            if (hand.Input.GripPressed && hand.Input.TriggerPressed) _inHand = true;

            Transform h = hand.transform;
            if (_inHand)
            {
                Quaternion aim = hand.Input.OneEuroPointRotation;
                transform.rotation = aim;
                transform.position = h.position + aim * InHandOffset;
            }
            else if (_far)
            {
                // rigid on the end of the beam: the spot you grabbed stays exactly on the tip
                Quaternion aim = hand.Input.OneEuroPointRotation;
                Vector3 tip = hand.Input.OneEuroPointingPos + aim * Vector3.forward * _reach;
                Quaternion rot = aim * Quaternion.Inverse(_startAim) * _startRot;
                transform.rotation = rot;
                transform.position = tip - rot * _spot;
            }
            else
            {
                transform.position = h.position + h.rotation * _offset;
                transform.rotation = h.rotation * _rotOffset;
            }
        }
    }

    // The game's laser only picks up physics items, so the handles are added to it here.
    internal static class LaserGrab
    {
        private const float Range = 8f;
        private static readonly float[] LaserSeen = { -1f, -1f };

        [HarmonyPatch(typeof(FVRViveHand), "Update")]
        [HarmonyPostfix]
        private static void AfterHandUpdate(FVRViveHand __instance)
        {
            FVRViveHand hand = __instance;
            if (hand.CurrentInteractable != null || hand.GrabLaser == null) return;
            // the laser may drop out on the frame you squeeze, so allow a moment after it was last shown
            int side = hand.IsThisTheRightHand ? 1 : 0;
            if (hand.GrabLaser.gameObject.activeSelf) LaserSeen[side] = Time.time;
            else if (Time.time - LaserSeen[side] > 0.3f) return;

            var ray = new Ray(hand.Input.OneEuroPointingPos,
                hand.Input.OneEuroPointRotation * Vector3.forward);
            foreach (FVRInteractiveObject obj in All)
            {
                var held = obj as Handle;
                if (held == null || held.Puller != hand) continue;
                held.DrawBeam(hand);
                return;
            }
            // an icon on the screen gets the trigger, not the screen behind it
            if (IconButton.Aimed(ray, Range)) return;
            Handle target = null;
            Vector3 point = Vector3.zero;
            float best = Range;
            foreach (FVRInteractiveObject obj in All)
            {
                var handle = obj as Handle;
                if (handle == null || handle.IsHeld || handle.Puller != null || !handle.gameObject.activeInHierarchy) continue;
                RaycastHit hit;
                if (!handle.Grip.Raycast(ray, out hit, best)) continue;
                best = hit.distance;
                point = hit.point;
                target = handle;
            }
            if (target == null) return;

            hand.GrabLaser.localScale = new Vector3(0.004f, 0.004f, best);
            if (hand.BlueLaser != null) hand.BlueLaser.SetActive(true);
            if (hand.RedLaser != null) hand.RedLaser.SetActive(false);
            if (hand.Input.GripDown || hand.Input.TriggerDown || hand.Input.IsGrabDown)
            {
                target.LaserPickUp(hand, point);
                UnityEngine.Debug.Log("SPECTATE+: laser grabbed " + target.name);
            }
        }

        private static System.Collections.Generic.List<FVRInteractiveObject> All
        {
            get { return FVRInteractiveObject.All; }
        }
    }
}
