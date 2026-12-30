using System;
using System.Collections.Generic;
using Footlong;
using UnityEngine;

namespace SpectatePlus
{
    // Something you can take hold of. It keeps its place relative to your body.
    internal class Handle : MonoBehaviour
    {
        public float Radius = 0.07f;
        public bool World;              // stays in the world instead of following you
        public bool Clips;              // can be put on a rail
        public Vector3 InHandOffset;
        public Transform Panel;         // when set, all of this flat rectangle can be taken hold of
        public Vector3 LocalPos;
        public Quaternion LocalRot;
        public Vector3 SetPos;          // where you last put it, relative to your body
        public Quaternion SetRot;
        private float _reclip;
        public Hands.Side Holder;
        public bool Held { get { return Holder != null; } }

        private Transform _rail, _near;
        private Vector3 _railPos, _nearPos;
        private Quaternion _railRot, _nearRot;
        private Vector3 _homePos;
        private Quaternion _homeRot;
        private bool _wasHeld;
        private AttachmentMount[] _mounts;
        private float _scanned = -10f;

        private static readonly HarmonyLib.AccessTools.FieldRef<AttachmentMount, AttachmentMount.Mount[]> Rails =
            HarmonyLib.AccessTools.FieldRefAccess<AttachmentMount, AttachmentMount.Mount[]>("mounts");

        public bool Under(Ray ray, float range, out float along)
        {
            along = 0f;
            float facing = Vector3.Dot(ray.direction, Panel.forward);
            if (Mathf.Abs(facing) < 0.02f) return false;
            along = Vector3.Dot(Panel.position - ray.origin, Panel.forward) / facing;
            return along > 0f && along <= range && Over(ray.GetPoint(along));
        }

        // the panel is a unit square stretched to size
        private bool Over(Vector3 point)
        {
            Vector3 p = Panel.InverseTransformPoint(point);
            return Mathf.Abs(p.x) <= 0.5f && Mathf.Abs(p.y) <= 0.5f;
        }

        public float Reach(Vector3 palm)
        {
            float d = Vector3.Distance(palm, transform.position);
            if (Panel != null && Over(palm)) d = Mathf.Min(d, Mathf.Abs(Vector3.Dot(palm - Panel.position, Panel.forward)));
            return d;
        }

        public bool Clipped { get { return _rail != null; } }

        public void Remember(bool placed = true)
        {
            Vector3 origin; Quaternion yaw;
            Body.Anchor(out origin, out yaw);
            Quaternion inv = Quaternion.Inverse(yaw);
            LocalPos = inv * (transform.position - origin);
            LocalRot = inv * transform.rotation;
            if (placed) { SetPos = LocalPos; SetRot = LocalRot; }
        }

        // the pose to take to the next level: one left standing in the world keeps where you set it
        public Pose Keep { get { return World ? new Pose(SetPos, SetRot) : new Pose(LocalPos, LocalRot); } }

        public void Restore(Pose pose, bool world, bool clipped)
        {
            World = world;
            LocalPos = SetPos = pose.position;
            LocalRot = SetRot = pose.rotation;
            Vector3 origin; Quaternion yaw;
            Body.Anchor(out origin, out yaw);
            transform.position = origin + yaw * LocalPos;
            transform.rotation = yaw * LocalRot;
            // your gear can load a moment after you do, so look for the rail for a while
            _reclip = clipped ? Time.time + 8f : 0f;
        }

        private void Clip()
        {
            _rail = _near;
            _railPos = _rail.InverseTransformPoint(_nearPos);
            _railRot = Quaternion.Inverse(_rail.rotation) * _nearRot;
            _near = null;
        }

        public void SetHome() { _homePos = LocalPos; _homeRot = LocalRot; }

        public void Return()
        {
            Holder = null;
            _rail = _near = null;
            _wasHeld = false;
            LocalPos = _homePos;
            LocalRot = _homeRot;
        }

        public void Flip()
        {
            Quaternion turned = Quaternion.AngleAxis(180f, transform.up) * transform.rotation;
            if (_rail != null) _railRot = Quaternion.Inverse(_rail.rotation) * turned;
            transform.rotation = turned;
            Remember();
        }

        // rails run along z with the attaching side up
        private void FindRail()
        {
            _near = null;
            if (_mounts == null || Time.time - _scanned > 0.5f)
            {
                _mounts = UnityEngine.Object.FindObjectsByType<AttachmentMount>(FindObjectsSortMode.None);
                _scanned = Time.time;
            }
            float best = 0.08f;
            Vector3 at = transform.position;
            foreach (var m in _mounts)
            {
                if (m == null) continue;
                var rails = Rails(m);
                if (rails == null) continue;
                foreach (var r in rails)
                {
                    float half = r.HalfRailLength;
                    if (half <= 0f) continue;
                    Vector3 centre = r.Point.WorldPosition(m.transform);
                    Quaternion rot = r.Point.WorldRotation(m.transform);
                    Vector3 along = rot * Vector3.forward, up = rot * Vector3.up;
                    Vector3 onRail = centre + along * Mathf.Clamp(Vector3.Dot(at - centre, along), -half, half);
                    float d = Vector3.Distance(at, onRail);
                    if (d >= best) continue;
                    best = d;
                    _near = m.transform;
                    _nearPos = onRail + up * 0.024f;
                    _nearRot = Quaternion.LookRotation(Vector3.Dot(transform.forward, along) < 0f ? -along : along, up);
                }
            }
        }

        // the small camera sits on the rail while you are still holding it
        public void Preview(Transform model)
        {
            if (_near != null) { model.position = _nearPos; model.rotation = _nearRot; }
            else { model.localPosition = Vector3.zero; model.localRotation = Quaternion.identity; }
        }

        public void Follow()
        {
            if (Held)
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
                transform.position = _rail.TransformPoint(_railPos);
                transform.rotation = _rail.rotation * _railRot;
                Remember(false);
                return;
            }
            if (World) { Remember(false); return; }
            Vector3 origin; Quaternion yaw;
            Body.Anchor(out origin, out yaw);
            transform.position = origin + yaw * LocalPos;
            transform.rotation = yaw * LocalRot;
        }
    }

    // A flat button on the screen or its menu.
    internal class Button : MonoBehaviour
    {
        public Vector2 Size;
        public Action Click;
        public Action<float> Slide;
        public bool Hover;
        public bool Drawn;
        public bool Off;                // shown dimmed, does nothing

        public bool Hit(Ray ray, float range, out float distance, out float across)
        {
            across = 0f;
            Vector3 normal = transform.forward;
            float facing = Vector3.Dot(ray.direction, normal);
            distance = 0f;
            if (facing <= 0.05f) return false;     // the card faces away along +z, so you look along it
            distance = Vector3.Dot(transform.position - ray.origin, normal) / facing;
            if (distance < 0f || distance > range) return false;
            Vector3 p = transform.InverseTransformPoint(ray.GetPoint(distance));
            across = Mathf.Clamp01(p.x / Size.x + 0.5f);
            return Mathf.Abs(p.x) <= Size.x / 2f && Mathf.Abs(p.y) <= Size.y / 2f;
        }
    }

    // Both hands: near grabs, laser grabs from a distance, and pressing buttons.
    internal class Hands
    {
        internal class Side
        {
            public InteractionHand Hand;
            public LineRenderer Beam;
            public bool Grip, Trigger;
            public Handle Holding;
            public Button Sliding;
            public bool Far, InHand;
            public Vector3 Offset, Spot;
            public Quaternion RotOffset, StartAim, StartRot;
            public float Reach;
        }

        private readonly Side[] _sides = { new Side(), new Side() };
        public readonly List<Handle> Handles = new List<Handle>();
        public readonly List<Button> Buttons = new List<Button>();
        private Material _beam;
        private const float Range = 8f;

        public Hands(Transform rig)
        {
            _beam = Draw.Flat(Draw.Hex(0x4db8ff), 3010);
            foreach (var s in _sides)
            {
                var go = new GameObject("Beam");
                go.transform.SetParent(rig, false);
                s.Beam = go.AddComponent<LineRenderer>();
                s.Beam.sharedMaterial = _beam;
                s.Beam.widthMultiplier = 0.003f;
                s.Beam.positionCount = 2;
                s.Beam.sortingOrder = 20;
                s.Beam.enabled = false;
            }
        }

        public void Release(Handle h)
        {
            foreach (var s in _sides) if (s.Holding == h) s.Holding = null;
            h.Holder = null;
        }

        public void Tick()
        {
            foreach (var b in Buttons) b.Hover = false;
            _sides[0].Hand = Body.Player.LeftInteractionHand;
            _sides[1].Hand = Body.Player.RightInteractionHand;
            foreach (var s in _sides) Tick(s);
        }

        private void Tick(Side s)
        {
            s.Beam.enabled = false;
            InteractionHand hand = s.Hand;
            if (hand == null) return;
            bool grip = hand.GripInput, trigger = hand.TriggerInputRaw;
            bool gripDown = grip && !s.Grip, triggerDown = trigger && !s.Trigger;
            s.Grip = grip;
            s.Trigger = trigger;

            // the game's own laser, so this one lies exactly on it
            Transform aim = hand.distanceGrabLine != null ? hand.distanceGrabLine.transform
                : hand.ControllerRefTransform(InteractionHand.ReferenceTransform.Tip);
            Transform body = hand.transform;

            if (s.Holding != null)
            {
                if ((grip || trigger) && s.Holding.Holder == s && s.Holding.gameObject.activeInHierarchy) Move(s, aim, body);
                else { if (s.Holding.Holder == s) s.Holding.Holder = null; s.Holding = null; }
                hand.doNotGrab.Set(0.2f);
                return;
            }
            if (s.Sliding != null)
            {
                float d, across;
                if (trigger && s.Sliding.gameObject.activeInHierarchy)
                {
                    s.Sliding.Hit(new Ray(aim.position, aim.forward), Range, out d, out across);
                    s.Sliding.Hover = true;
                    s.Sliding.Slide(across);
                    hand.doNotGrab.Set(0.2f);
                    return;
                }
                s.Sliding = null;
            }
            if (hand.IsHoldingSomething) return;

            var ray = new Ray(aim.position, aim.forward);
            // buttons come first: they sit on top of the screen's own grab area
            Button button = null;
            float near = Range, at = 0f;
            foreach (var b in Buttons)
            {
                float d, across;
                if (b.Off || !b.gameObject.activeInHierarchy || !b.Hit(ray, near, out d, out across)) continue;
                near = d; at = across; button = b;
            }
            if (button != null)
            {
                button.Hover = true;
                hand.doNotGrab.Set(0.2f);
                Beam(s, ray, near);
                if (!triggerDown) return;
                if (button.Slide != null) { s.Sliding = button; button.Slide(at); }
                else if (button.Click != null) button.Click();
                return;
            }

            Vector3 palm = hand.HoverPosition;
            Handle target = null;
            float best = float.MaxValue;
            bool far = false;
            foreach (var h in Handles)
            {
                if (h.Held || !h.gameObject.activeInHierarchy) continue;
                float d = h.Reach(palm);
                if (d <= h.Radius && d < best) { best = d; target = h; }
            }
            if (target == null)
                foreach (var h in Handles)
                {
                    if (h.Held || !h.gameObject.activeInHierarchy) continue;
                    float flat;
                    if (h.Panel != null)
                    {
                        if (h.Under(ray, Range, out flat) && flat < best) { best = flat; target = h; far = true; }
                        continue;
                    }
                    Vector3 to = h.transform.position - ray.origin;
                    float along = Vector3.Dot(to, ray.direction);
                    if (along <= 0f || along > Range || along >= best) continue;
                    if ((to - ray.direction * along).magnitude > h.Radius) continue;
                    best = along; target = h; far = true;
                }
            if (target == null) return;

            hand.doNotGrab.Set(0.2f);
            if (far) Beam(s, ray, best);
            if (!gripDown && !(far && triggerDown)) return;
            s.Holding = target;
            target.Holder = s;
            s.Far = far;
            s.InHand = false;
            s.StartRot = target.transform.rotation;
            s.Offset = Quaternion.Inverse(body.rotation) * (target.transform.position - body.position);
            s.RotOffset = Quaternion.Inverse(body.rotation) * target.transform.rotation;
            if (far)
            {
                s.Reach = best;
                s.Spot = Quaternion.Inverse(target.transform.rotation) * (ray.GetPoint(best) - target.transform.position);
                s.StartAim = aim.rotation;
            }
        }

        private static void Beam(Side s, Ray ray, float length)
        {
            s.Beam.enabled = true;
            s.Beam.SetPosition(0, ray.origin);
            s.Beam.SetPosition(1, ray.GetPoint(length));
        }

        private static void Move(Side s, Transform aim, Transform body)
        {
            Transform t = s.Holding.transform;
            if (s.Hand.GripInput && s.Hand.TriggerInputRaw) s.InHand = true;
            if (s.InHand)
            {
                t.rotation = aim.rotation;
                t.position = body.position + aim.rotation * s.Holding.InHandOffset;
            }
            else if (s.Far)
            {
                // rigid on the end of the beam: the spot you grabbed stays on the tip
                Quaternion rot = aim.rotation * Quaternion.Inverse(s.StartAim) * s.StartRot;
                Vector3 tip = aim.position + aim.forward * s.Reach;
                t.rotation = rot;
                t.position = tip - rot * s.Spot;
                Beam(s, new Ray(aim.position, aim.forward), s.Reach);
            }
            else
            {
                t.position = body.position + body.rotation * s.Offset;
                t.rotation = body.rotation * s.RotOffset;
            }
        }
    }
}
