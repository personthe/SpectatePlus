using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SpectatePlus
{
    // How you had it set up, so it can be put back the same in the next level.
    internal class Setup
    {
        public Pose Camera, Screen, Mount, Tripod;
        public bool Pinned, Clipped, TripodPlaced, CameraHidden, Bare;
        public Vector3 Facing;
    }

    // The camera, the preview screen with its menu, and the desktop window. Destroying it removes all of it.
    internal class Rig : MonoBehaviour
    {
        public bool Bare;               // everything but the eye button is hidden

        private Hands _hands;
        private readonly List<Renderer> _parts = new List<Renderer>();
        private Handle _cam, _screen, _mount, _tripod, _guide;
        private Transform _mountModel, _legs, _quad, _frame, _panel;
        private Camera _spec, _window;
        private RenderTexture _rt;
        private Material _picture, _shown, _dark, _red, _blue;
        private Button _pin, _eye, _fold, _third, _first, _clip, _trip, _camera, _turn, _ret, _fov, _size, _close, _record, _shot, _mic;
        private Transform _dog;
        private float _out = 0.5f;
        private readonly List<Renderer> _visuals = new List<Renderer>();
        private Vector3 _facing, _smoothPos;
        private Quaternion _smoothRot;
        private ViewMode _lastMode;
        private float _orbit, _shownWidth, _aspect = 16f / 9f, _slid = -10f, _restWidth, _shift;
        private bool _cameraHidden, _tripodPlaced;
        private int _windowLayer;
        private Vector2 _framed;
        private bool _framedOpen;

        private const float W = 0.146f, Half = 0.0705f, Row = 0.020f, Step = 0.0225f, CardW = 0.160f, CardH = 0.192f;
        private const float PicH = 0.18f, Edge = 0.006f, Corner = 0.006f, Tuck = 0.008f, DogW = 0.054f, DogH = 0.0464f;
        private const int Ink = 0x14171d, Idle = 0x2a303b, Action = 0x3b4554, Dim = 0x1b1f27, Lit = 0x4a7672, Fill = 0x457885;
        private const float Small = 0.15f, Big = 1.2f;
        private static readonly Vector3 WindowAt = new Vector3(0f, -7000f, 0f);

        public void Build()
        {
            if (!Body.Ready) throw new InvalidOperationException("No player in this scene.");
            _hands = new Hands(transform);
            _dark = Draw.Flat(new Color(0.08f, 0.08f, 0.09f), 2890);
            _red = Draw.Flat(new Color(0.9f, 0.05f, 0.05f), 2891);
            _blue = Draw.Flat(Draw.Hex(0x4099ff, 0.4f), 3005);

            Transform head = Body.Head;
            Vector3 fwd = Body.Forward, right = Vector3.Cross(Vector3.up, fwd);

            Vector3 camPos = head.position + fwd * 1.1f;
            _cam = Make("Camera", camPos, Quaternion.LookRotation(head.position - camPos), 0.07f, new Vector3(0f, 0.03f, 0.03f));
            Model(_cam.transform, _dark, _red);
            _screen = Make("Screen", Vector3.zero, Quaternion.identity, 0.09f, new Vector3(0f, 0.11f, 0.08f));
            _mount = Make("Mount", head.position + fwd * 0.45f + right * 0.2f - Vector3.up * 0.3f, Quaternion.LookRotation(fwd), 0.035f, new Vector3(0f, 0.02f, 0.02f));
            _mount.Clips = true;
            _mount.SetHome();
            _mountModel = new GameObject("Model").transform;
            _mountModel.SetParent(_mount.transform, false);
            Model(_mountModel, _dark, _red, 0.4f);
            _tripod = Make("Tripod", camPos, _cam.transform.rotation, 0.07f, _cam.InHandOffset);
            _tripod.World = true;
            Model(_tripod.transform, _dark, _red);
            _legs = new GameObject("Legs").transform;
            _legs.SetParent(transform, false);
            for (int i = 0; i < 3; i++) Part(PrimitiveType.Cylinder, _legs, Vector3.zero, Vector3.one, _dark);
            _guide = Make("Guide", camPos, _cam.transform.rotation, 0.07f, _cam.InHandOffset);
            Model(_guide.transform, _blue, _blue);
            _facing = Quaternion.Inverse(Yaw()) * fwd;

            BuildCameras();
            BuildScreen(_screen.transform);
            GetComponentsInChildren(true, _visuals);
            _visuals.RemoveAll(r => r.gameObject.layer == _windowLayer && r.transform.IsChildOf(_window.transform));
            PlaceScreen();
            PlaceCamera();
            _smoothPos = _cam.LocalPos;
            _smoothRot = _cam.LocalRot;
            RenderPipelineManager.beginCameraRendering += Hide;
            Plugin.Log.LogInfo("Spawned. Eye camera " + (Body.Eyes != null ? Body.Eyes.name : "none")
                + ", window layer " + _windowLayer + ", shaders " + _dark.shader.name + ", " + _picture.shader.name);
        }

        // never draw the camera models or the screen into the spectator picture
        private void Hide(ScriptableRenderContext context, Camera cam)
        {
            bool hide = cam == _spec;
            for (int i = 0; i < _visuals.Count; i++)
                if (_visuals[i] != null) _visuals[i].forceRenderingOff = hide;
        }

        private static Quaternion Yaw()
        {
            Vector3 origin; Quaternion yaw;
            Body.Anchor(out origin, out yaw);
            return yaw;
        }

        private Handle Make(string name, Vector3 pos, Quaternion rot, float radius, Vector3 inHand)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.position = pos;
            go.transform.rotation = rot;
            var h = go.AddComponent<Handle>();
            h.Radius = radius;
            h.InHandOffset = inHand;
            h.Remember();
            _hands.Handles.Add(h);
            return h;
        }

        private static Transform Part(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material m)
        {
            var go = GameObject.CreatePrimitive(type);
            DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = m;
            return go.transform;
        }

        private static void Model(Transform t, Material body, Material light, float k = 1f)
        {
            Part(PrimitiveType.Cube, t, new Vector3(0f, 0f, -0.01f) * k, new Vector3(0.09f, 0.06f, 0.07f) * k, body);
            Part(PrimitiveType.Cylinder, t, new Vector3(0f, 0f, 0.038f) * k, new Vector3(0.045f, 0.014f, 0.045f) * k, body)
                .localRotation = Quaternion.Euler(90f, 0f, 0f);
            Part(PrimitiveType.Sphere, t, new Vector3(0.03f, 0.036f, 0.01f) * k, Vector3.one * 0.012f * k, light);
        }

        private void BuildCameras()
        {
            _windowLayer = 31;
            for (int i = 30; i >= 8; i--)
                if (string.IsNullOrEmpty(LayerMask.LayerToName(i))) { _windowLayer = i; break; }

            Camera eyes = Body.Eyes;
            var go = new GameObject("View");
            go.transform.SetParent(transform, false);
            _spec = go.AddComponent<Camera>();
            if (eyes != null) _spec.CopyFrom(eyes);
            _spec.stereoTargetEye = StereoTargetEyeMask.None;
            _spec.depth = 110f;
            _spec.rect = new Rect(0f, 0f, 1f, 1f);
            _spec.cullingMask &= ~(1 << _windowLayer);
            var data = _spec.GetUniversalAdditionalCameraData();
            data.renderType = CameraRenderType.Base;
            data.allowXRRendering = false;
            if (eyes != null)
            {
                // the same renderer as your eyes, so whatever it draws for you is drawn here too
                var mine = eyes.GetUniversalAdditionalCameraData();
                var index = HarmonyLib.AccessTools.Field(typeof(UniversalAdditionalCameraData), "m_RendererIndex");
                if (index != null) data.SetRenderer((int)index.GetValue(mine));
                data.volumeLayerMask = mine.volumeLayerMask;
                data.volumeTrigger = mine.volumeTrigger != null ? mine.volumeTrigger : eyes.transform;
            }
            if (eyes != null) data.renderPostProcessing = eyes.GetUniversalAdditionalCameraData().renderPostProcessing;

            var w = new GameObject("Window");
            w.transform.SetParent(transform, false);
            w.transform.position = WindowAt;
            _window = w.AddComponent<Camera>();
            _window.orthographic = true;
            _window.orthographicSize = 0.5f;
            _window.nearClipPlane = 0.1f;
            _window.farClipPlane = 2f;
            _window.cullingMask = 1 << _windowLayer;
            _window.clearFlags = CameraClearFlags.SolidColor;
            _window.backgroundColor = Color.black;
            _window.stereoTargetEye = StereoTargetEyeMask.None;
            _window.depth = 120f;
            var wd = _window.GetUniversalAdditionalCameraData();
            wd.allowXRRendering = false;
            wd.renderPostProcessing = false;
            wd.renderShadows = false;
            _shown = Draw.Flat(Color.white, 3000);
            var q = Draw.Quad(w.transform, "Shown", _shown, new Vector3(0f, 0f, 1f), Vector2.one);
            q.gameObject.layer = _windowLayer;
            _picture = Draw.Flat(Color.white, 2901);
            Fit();
        }

        // the picture is the size of the desktop window
        private void Fit()
        {
            int w = Mathf.Max(640, Screen.width), h = Mathf.Max(360, Screen.height);
            if (_rt != null && _rt.width == w && _rt.height == h) return;
            if (_rt != null) { _spec.targetTexture = null; _rt.Release(); Destroy(_rt); }
            _rt = new RenderTexture(w, h, 24);
            _rt.antiAliasing = 4;
            _spec.targetTexture = _rt;
            _shown.mainTexture = _picture.mainTexture = _rt;
            _aspect = (float)w / h;
            _window.transform.GetChild(0).localScale = new Vector3(_aspect, 1f, 1f);
            _shownWidth = 0f;
        }

        private Button Btn(Transform parent, string name, Vector3 pos, Vector2 size, Texture icon = null)
        {
            var go = new GameObject("Button " + name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var b = go.AddComponent<Button>();
            b.Size = size;
            Draw.Round(go.transform, "Face", Draw.Flat(Draw.Hex(Idle), 2902), Vector3.zero, size, 0.004f);
            if (icon != null) Draw.Quad(go.transform, "Icon", Draw.Flat(Draw.Hex(0xd5dae3), 2904, icon), new Vector3(0f, 0f, -0.001f), size * 0.86f);
            else Label(go.transform, name, size, TextAlignmentOptions.Center);
            _hands.Buttons.Add(b);
            return b;
        }

        // one lettering size for every button, shrunk only if a word would touch the edge
        private static TextMeshPro Label(Transform t, string text, Vector2 size, TextAlignmentOptions side)
        {
            var label = Draw.Text(t, text, new Vector3(0f, 0f, -0.0015f), new Vector2(size.x - 0.010f, size.y), 0.0102f);
            label.alignment = side;
            Write(label, text, size.x - 0.008f);
            return label;
        }

        private static void Write(TextMeshPro label, string text, float room)
        {
            label.text = text;
            label.fontSize = 0.102f;
            if (text.Length == 0) return;
            float wide = label.GetPreferredValues(text).x;
            if (wide > room) label.fontSize *= room / wide;
        }

        // a bar you drag: name on the left, value on the right
        private Button Bar(string name, Vector3 pos, Vector2 size)
        {
            var b = Btn(_panel, name, pos, size);
            b.GetComponentInChildren<TextMeshPro>(true).alignment = TextAlignmentOptions.Left;
            Label(b.transform, "", size, TextAlignmentOptions.Right).name = "Value";
            Draw.Round(b.transform, "Level", Draw.Flat(Draw.Hex(Fill), 2903), new Vector3(0f, 0f, -0.0004f), size, 0.004f);
            return b;
        }

        private void BuildScreen(Transform t)
        {
            _frame = Draw.Round(t, "Frame", Draw.Flat(Draw.Hex(Ink), 2900), new Vector3(0f, 0f, 0.002f), Vector2.one, Corner);
            _quad = Draw.Quad(t, "Picture", _picture, Vector3.zero, Vector2.one);
            _screen.Panel = _quad;
            var icon = new Vector2(0.027f, 0.027f);
            _pin = Btn(t, "Pin", Vector3.zero, icon, Draw.TripodIcon());
            _pin.Click = () => _screen.World = !_screen.World;
            _eye = Btn(t, "Eye", Vector3.zero, icon, Draw.EyeIcon());
            _eye.Click = () => Bare = !Bare;

            // the hotdog is drawn before the window and runs in under its edge, so there is never a gap
            var dog = new GameObject("Button Fold");
            dog.transform.SetParent(t, false);
            _fold = dog.AddComponent<Button>();
            _fold.Size = new Vector2(DogW - Tuck, DogH);
            _dog = Draw.Quad(dog.transform, "Icon", Draw.Flat(Color.white, 2895, Draw.Hotdog()), new Vector3(-Tuck / 2f, 0f, 0.006f), new Vector2(DogW, DogH));
            _fold.Click = () => Plugin.MenuOpen.Value = !Plugin.MenuOpen.Value;
            _hands.Buttons.Add(_fold);

            _panel = new GameObject("Menu").transform;
            _panel.SetParent(t, false);
            var card = Draw.Round(_panel, "Card", Draw.Flat(Draw.Hex(Ink), 2901), new Vector3(-0.001f, 0f, 0.002f), new Vector2(CardW + 0.002f, CardH), Corner);
            Draw.Shape(card.GetComponent<MeshFilter>().sharedMesh, new Vector2(CardW + 0.002f, CardH), Corner, false, true);
            bool backed = Draw.Back(_frame, 0.002f) && Draw.Back(card, 0.002f);
            Plugin.Log.LogInfo("Window backing " + (backed ? "on" : "not available"));
            float y = CardH / 2f - 0.016f;
            Draw.Text(_panel, "SPECTATE+", new Vector3(0f, y, 0f), new Vector2(W, Row), 0.0135f);
            _close = Btn(_panel, "X", new Vector3(CardW / 2f - 0.0155f, y), new Vector2(0.019f, 0.019f));
            _close.Click = Plugin.TurnOff;
            y -= 0.024f;
            float side = (W - Half) / 2f;
            var half = new Vector2(Half, Row);
            var wide = new Vector2(W, Row);
            _third = Btn(_panel, "3rd person", new Vector3(-side, y), half);
            _first = Btn(_panel, "FPS", new Vector3(side, y), half);
            y -= Step;
            _clip = Btn(_panel, "Mount", new Vector3(-side, y), half);
            _trip = Btn(_panel, "Tripod", new Vector3(side, y), half);
            y -= Step;
            _camera = Btn(_panel, "Hide camera", new Vector3(-side, y), half);
            _turn = Btn(_panel, "180", new Vector3(side, y), half);
            _ret = Btn(_panel, "Return", new Vector3(side, y), half);
            y -= Step;
            _fov = Bar("FOV", new Vector3(0f, y), wide);
            y -= Step;
            _size = Bar("Size", new Vector3(0f, y), wide);
            y -= Step;
            _record = Btn(_panel, "Record", new Vector3(-side, y), half);
            _shot = Btn(_panel, "Screenshot", new Vector3(side, y), half);
            _record.Click = () => Recorder.Main.Toggle();
            _shot.Click = () => Recorder.Main.Screenshot();
            y -= Step;
            _mic = Btn(_panel, "Mic audio", new Vector3(0f, y), wide);
            _mic.Click = () => Plugin.RecordMic.Value = !Plugin.RecordMic.Value;

            _third.Click = () => Plugin.Mode.Value = ViewMode.ThirdPerson;
            _first.Click = () => Plugin.Mode.Value = ViewMode.FirstPerson;
            _clip.Click = () => Plugin.Mode.Value = ViewMode.Mount;
            // pressing Tripod again brings it back to you
            _trip.Click = () =>
            {
                if (Plugin.Mode.Value == ViewMode.Tripod) PlaceTripod();
                else Plugin.Mode.Value = ViewMode.Tripod;
            };
            _camera.Click = () =>
            {
                if (Plugin.Mode.Value == ViewMode.Mount) _mount.Flip();
                else _cameraHidden = !_cameraHidden;
            };
            _turn.Click = () =>
            {
                if (_orbit > 0f) return;
                _facing = Quaternion.Inverse(Yaw()) * Body.Forward;
                _orbit = 180f;
            };
            _ret.Click = () => _mount.Return();
            _fov.Slide = v => Plugin.Fov.Value = Mathf.Round(Mathf.Lerp(10f, 150f, v));
            _size.Slide = v =>
            {
                _slid = Time.time;
                Plugin.Width.Value = Mathf.Round(Mathf.Lerp(Small, Big, v) * 100f) / 100f;
            };
        }

        // straight ahead of you, a touch below eye level, further off the bigger it is
        private void PlaceScreen()
        {
            Transform head = Body.Head;
            Vector3 fwd = Body.Forward;
            float w = Plugin.Width.Value, away = Mathf.Clamp(w * 1.25f, 0.6f, 1.5f);
            // not inside a wall
            foreach (var hit in Physics.RaycastAll(head.position, fwd, away + 0.1f, ~0, QueryTriggerInteraction.Ignore))
                if (!hit.transform.IsChildOf(Body.Player.transform) && hit.rigidbody == null) away = Mathf.Min(away, Mathf.Max(0.45f, hit.distance - 0.1f));
            Vector3 pos = head.position + fwd * away - Vector3.up * 0.12f * away;
            _screen.World = false;
            _screen.transform.position = pos;
            _screen.transform.rotation = Quaternion.LookRotation(pos - head.position);
            _screen.Remember();
            _shift = 0f;
            _slid = -10f;
        }

        // a spot straight ahead, high enough to be seen over the preview when that is in the way
        private Vector3 OverPreview(float distance)
        {
            Transform head = Body.Head;
            Vector3 fwd = Body.Forward, to = _screen.transform.position - head.position;
            float away = Vector3.Dot(to, fwd), up = 0f;
            float aside = Mathf.Abs(Vector3.Dot(to, Vector3.Cross(Vector3.up, fwd)));
            if (away > 0.2f && aside < Plugin.Width.Value / 2f + 0.1f)
                up = Mathf.Clamp((to.y + Plugin.Width.Value / _aspect / 2f) / away * distance + 0.09f, 0f, 0.6f);
            return head.position + fwd * distance + Vector3.up * up;
        }

        // the camera looks at you from just over the top of the preview
        private void PlaceCamera()
        {
            Transform head = Body.Head;
            Vector3 fwd = Body.Forward, pos = OverPreview(1.1f);
            _cam.transform.position = pos;
            _cam.transform.rotation = Quaternion.LookRotation(head.position - pos);
            _cam.Remember();
            _facing = Quaternion.Inverse(Yaw()) * fwd;
        }

        public void Save(Setup s)
        {
            s.Camera = _cam.Keep;
            s.Screen = _screen.Keep;
            s.Mount = _mount.Keep;
            s.Tripod = _tripod.Keep;
            s.Pinned = _screen.World;
            s.Clipped = _mount.Clipped;
            s.TripodPlaced = _tripodPlaced;
            s.CameraHidden = _cameraHidden;
            s.Bare = Bare;
            s.Facing = _facing;
        }

        public void Load(Setup s)
        {
            _cam.Restore(s.Camera, false, false);
            _screen.Restore(s.Screen, s.Pinned, false);
            _mount.Restore(s.Mount, false, s.Clipped);
            if (s.TripodPlaced) _tripod.Restore(s.Tripod, true, false);
            _tripodPlaced = s.TripodPlaced;
            _cameraHidden = s.CameraHidden;
            Bare = s.Bare;
            _facing = s.Facing;
            _smoothPos = _cam.LocalPos;
            _smoothRot = _cam.LocalRot;
        }

        // only half of the hotdog peeks out until you point at it
        private void Peek()
        {
            const float length = DogW - Tuck;
            _out = Mathf.MoveTowards(_out, _fold.Hover ? 1f : 0.5f, Mathf.Min(Time.deltaTime, 0.033f) * 0.5f / 0.12f);
            _dog.localPosition = new Vector3(length * _out - length / 2f - DogW / 2f, 0f, 0.006f);
            _dog.GetComponent<Renderer>().sharedMaterial.color = _fold.Hover ? Color.white : new Color(0.88f, 0.88f, 0.88f, 1f);
        }

        // brings a hidden preview back in front of you
        public void ResetWindow()
        {
            Bare = false;
            _hands.Release(_screen);
            PlaceScreen();
        }

        private void PlaceTripod()
        {
            Transform head = Body.Head;
            Vector3 pos = OverPreview(1.3f);
            _hands.Release(_tripod);
            _tripod.transform.position = pos;
            _tripod.transform.rotation = Quaternion.LookRotation(head.position - Vector3.up * 0.2f - pos);
            _tripod.Remember();
            _tripodPlaced = true;
        }

        private void StandLegs()
        {
            Transform t = _tripod.transform;
            Vector3 top = t.position - Vector3.up * 0.04f;
            float floor = Body.Floor;
            RaycastHit hit;
            if (Physics.Raycast(top, Vector3.down, out hit, 3f, ~0, QueryTriggerInteraction.Ignore)) floor = hit.point.y;
            float height = Mathf.Max(0.05f, top.y - floor), spread = Mathf.Min(0.35f, height * 0.25f);
            Vector3 flat = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            if (flat.sqrMagnitude < 0.01f) flat = Vector3.ProjectOnPlane(t.up, Vector3.up);
            for (int i = 0; i < 3; i++)
            {
                Vector3 foot = top + Quaternion.Euler(0f, 180f + i * 120f, 0f) * flat.normalized * spread - Vector3.up * height;
                Transform leg = _legs.GetChild(i);
                leg.position = (top + foot) / 2f;
                leg.rotation = Quaternion.FromToRotation(Vector3.up, top - foot);
                leg.localScale = new Vector3(0.014f, Vector3.Distance(top, foot) / 2f, 0.014f);
            }
        }

        // the same place and aim on the other side of you
        private void Mirror(Handle from, Handle to)
        {
            to.LocalPos = Vector3.Reflect(from.LocalPos, _facing);
            to.LocalRot = Quaternion.LookRotation(Vector3.Reflect(from.LocalRot * Vector3.forward, _facing),
                Vector3.Reflect(from.LocalRot * Vector3.up, _facing));
        }

        private void FollowCamera(bool third)
        {
            if (_cam.Held || _guide.Held || !third) _orbit = 0f;
            if (_orbit > 0f)
            {
                float step = Mathf.Min(_orbit, Time.deltaTime * 225f);
                _orbit -= step;
                Quaternion turn = Quaternion.Euler(0f, step, 0f);
                _cam.LocalPos = turn * _cam.LocalPos;
                _cam.LocalRot = turn * _cam.LocalRot;
            }
            if (_guide.Held && !_cam.Held) { _guide.Follow(); Mirror(_guide, _cam); _cam.Follow(); }
            else { _cam.Follow(); Mirror(_cam, _guide); _guide.Follow(); }
        }

        private void Show(Handle h, bool on)
        {
            if (h.gameObject.activeSelf == on) return;
            if (!on) _hands.Release(h);
            h.gameObject.SetActive(on);
        }

        private void LayScreen()
        {
            float w = Plugin.Width.Value;
            bool sizing = Time.time - _slid < 0.2f && _restWidth > 0f;
            if (!sizing)
            {
                if (_shift != 0f)
                {
                    _screen.transform.position += _screen.transform.right * _shift;
                    _screen.Remember(!_screen.World);
                    _shift = 0f;
                    _shownWidth = 0f;
                }
                _restWidth = w;
            }
            float h = w / _aspect, m = h / PicH;
            // while the slider is held the right-hand edge stays put, so the menu does not move away
            _shift = sizing ? (_restWidth - w) / 2f : 0f;
            _quad.localScale = new Vector3(w, h, 1f);
            _quad.localPosition = new Vector3(_shift, 0f, 0f);
            bool open = Plugin.MenuOpen.Value;
            var frame = new Vector2(PicH * _aspect + Edge * 2f, CardH);
            if (frame != _framed || open != _framedOpen)
            {
                // with the menu out the two are one window, so only the outer corners are round
                Draw.Shape(_frame.GetComponent<MeshFilter>().sharedMesh, frame, Corner, true, !open);
                _framed = frame;
                _framedOpen = open;
            }
            _frame.localScale = new Vector3(m, m, 1f);
            _frame.localPosition = new Vector3(_shift, 0f, 0.002f);
            _screen.Radius = Mathf.Clamp(h * 0.45f, 0.03f, 0.09f);
            float k = Mathf.Clamp(m, 0.8f, 2.5f), size = 0.027f * k;
            float x = _shift - w / 2f - Edge * m + size / 2f, y = CardH * m / 2f + 0.005f * k + size / 2f;
            _pin.transform.localPosition = new Vector3(x, y, 0f);
            _eye.transform.localPosition = new Vector3(x + size + 0.005f * k, y, 0f);
            _pin.transform.localScale = _eye.transform.localScale = new Vector3(k, k, 1f);
            _shownWidth = w;
            if (sizing) return;
            float edge = w / 2f + Edge * m;
            _panel.localScale = new Vector3(m, m, 1f);
            _panel.localPosition = new Vector3(edge + CardW * m / 2f, 0f, 0f);
            // the hotdog sits at the outer edge: of the menu when open, of the screen when folded
            _fold.transform.localScale = new Vector3(m, m, 1f);
            _fold.transform.localPosition = new Vector3(edge + ((open ? CardW : 0f) + (DogW - Tuck) / 2f) * m, 0f, 0f);
        }

        private static readonly Color TextOn = Draw.Hex(0xe3e7ee), TextOff = Draw.Hex(0x565e6b);

        private static void Paint(Button b, int color, bool usable = true)
        {
            b.Off = !usable;
            Color c = Draw.Hex(usable ? color : Dim);
            if (b.Hover) c = Color.Lerp(c, Color.white, 0.15f);
            b.transform.Find("Face").GetComponent<Renderer>().sharedMaterial.color = c;
            var text = b.GetComponentInChildren<TextMeshPro>(true);
            if (text != null) text.color = usable ? TextOn : TextOff;
        }

        private static void Caption(Button b, string want)
        {
            var label = b.GetComponentInChildren<TextMeshPro>(true);
            if (label.text != want) Write(label, want, Half - 0.008f);
        }

        private static void Level(Button b, string value, float amount)
        {
            b.transform.Find("Value").GetComponent<TextMeshPro>().text = value;
            var level = b.transform.Find("Level");
            float w = Mathf.Max(0.008f, b.Size.x * amount), x = (w - b.Size.x) / 2f;
            if (Mathf.Approximately(level.localPosition.x, x) && b.Drawn) return;
            b.Drawn = true;
            level.localPosition = new Vector3(x, 0f, -0.0004f);
            Draw.Shape(level.GetComponent<MeshFilter>().sharedMesh, new Vector2(w, b.Size.y), 0.004f, true, true);
        }

        private static void Active(Component c, bool on)
        {
            if (c.gameObject.activeSelf != on) c.gameObject.SetActive(on);
        }

        private void Refresh(ViewMode mode)
        {
            bool third = mode == ViewMode.ThirdPerson, mounted = mode == ViewMode.Mount;
            Paint(_pin, _screen.World ? Lit : Idle);
            Paint(_eye, Bare ? Lit : Idle);
            Paint(_third, third ? Lit : Idle);
            Paint(_first, mode == ViewMode.FirstPerson ? 0x6a5f86 : Idle);
            Paint(_clip, mounted ? 0x8a6a4a : Idle);
            Paint(_trip, mode == ViewMode.Tripod ? 0x7d7754 : Idle);
            // what a mode has no use for is dimmed rather than taken away, so the menu keeps its shape
            Active(_turn, !mounted);
            Active(_ret, mounted);
            Paint(_camera, third && _cameraHidden ? 0x835465 : Action, third || mounted);
            var label = _camera.GetComponentInChildren<TextMeshPro>(true);
            string want = mounted ? "Flip camera" : _cameraHidden ? "Show camera" : "Hide camera";
            if (label.text != want) Write(label, want, Half - 0.008f);
            Paint(_turn, Action, third);
            Paint(_ret, Action, _mount.Clipped);
            Paint(_fov, Idle);
            Paint(_size, Idle);
            Paint(_close, 0x835465);
            var recorder = Recorder.Main;
            Paint(_record, recorder.Failed ? 0x835465 : recorder.Recording ? 0xa33b45 : Action);
            Paint(_shot, recorder.ShotTaken ? Lit : Action);
            bool mic = Plugin.RecordMic.Value;
            Paint(_mic, mic ? Lit : Idle);
            var heard = _mic.GetComponentInChildren<TextMeshPro>(true);
            string words = mic ? "Mic audio: On" : "Mic audio: Off";
            if (heard.text != words) Write(heard, words, W - 0.008f);
            int seconds = (int)recorder.Seconds;
            Caption(_record, recorder.Failed ? "Failed" : recorder.Recording ? "Stop " + seconds / 60 + ":" + (seconds % 60).ToString("00") : "Record");
            Caption(_shot, recorder.ShotTaken ? "Saved" : "Screenshot");
            float fov = Plugin.Fov.Value, width = Plugin.Width.Value;
            Level(_fov, fov.ToString("0"), Mathf.InverseLerp(10f, 150f, fov));
            Level(_size, (width * 100f).ToString("0"), Mathf.InverseLerp(Small, Big, width));
        }

        // These materials don't write depth, so each camera model is drawn after the preview when it is
        // on your side of it, and before it when it is behind.
        private void Order(Transform model, Vector3 centre)
        {
            Transform s = _screen.transform;
            float side = Vector3.Dot(centre - s.position, s.forward), eye = Vector3.Dot(Body.Head.position - s.position, s.forward);
            int order = side * eye > 0f ? 10 : -10;
            model.GetComponentsInChildren(_parts);
            foreach (var r in _parts) r.sortingOrder = order;
        }

        private void LateUpdate()
        {
            if (!Body.Ready || _spec == null) { Destroy(gameObject); return; }
            _hands.Tick();
            Fit();
            Recorder.Source = _rt;
            ViewMode mode = Plugin.Mode.Value;
            // in first person your own head would be in the way
            BodyView.Spectator = _spec;
            BodyView.SpectatorWants = mode != ViewMode.FirstPerson;
            bool third = mode == ViewMode.ThirdPerson, seen = !Bare;
            FollowCamera(third);
            _screen.Follow();
            _mount.Follow();
            _mount.Preview(_mountModel);
            if (mode == ViewMode.Tripod && !_tripodPlaced) PlaceTripod();
            _tripod.Follow();

            Show(_cam, seen && third && !_cameraHidden);
            bool behind = Vector3.Dot(_cam.LocalPos, _facing) < 0f;
            Show(_guide, seen && third && !_cameraHidden && _orbit <= 0f && (behind || _guide.Held));
            Show(_mount, seen && mode == ViewMode.Mount);
            Show(_tripod, seen && mode == ViewMode.Tripod);
            Active(_legs, seen && mode == ViewMode.Tripod);
            if (mode == ViewMode.Tripod) StandLegs();

            if (!seen) _hands.Release(_screen);
            Active(_quad, seen);
            Active(_frame, seen);
            Active(_pin, seen);
            Active(_fold, seen);
            Active(_panel, seen && Plugin.MenuOpen.Value);
            LayScreen();
            Peek();
            Refresh(mode);

            Vector3 origin; Quaternion yaw;
            Body.Anchor(out origin, out yaw);
            Handle source = mode == ViewMode.Mount ? _mount : mode == ViewMode.Tripod ? _tripod : _cam;
            Vector3 wantPos = source.LocalPos;
            Quaternion wantRot = source.LocalRot;
            if (mode == ViewMode.FirstPerson)
            {
                Transform head = Body.Head;
                Quaternion inv = Quaternion.Inverse(yaw);
                Vector3 up = Mathf.Abs(head.forward.y) < 0.9f ? Vector3.up : head.up;
                wantPos = inv * (head.position + head.forward * 0.08f - origin);
                wantRot = inv * Quaternion.LookRotation(head.forward, up);
            }
            // smoothing is relative to the body, so walking and teleporting don't lag
            float s = Plugin.Smoothing.Value;
            bool rigid = s <= 0f || mode != _lastMode || (mode == ViewMode.Mount && _mount.Clipped)
                || (mode == ViewMode.Tripod && !_tripod.Held);
            float k = rigid ? 1f : 1f - Mathf.Exp(-Time.deltaTime / s);
            _lastMode = mode;
            _smoothPos = Vector3.Lerp(_smoothPos, wantPos, k);
            _smoothRot = Quaternion.Slerp(_smoothRot, wantRot, k);

            Quaternion rot = yaw * _smoothRot;
            float lens = mode == ViewMode.ThirdPerson || mode == ViewMode.Tripod ? 0.055f : mode == ViewMode.Mount ? 0.03f : 0f;
            _spec.transform.rotation = rot;
            _spec.transform.position = origin + yaw * _smoothPos + rot * new Vector3(0f, 0f, lens);
            _spec.fieldOfView = Plugin.Fov.Value;
            _spec.nearClipPlane = mode == ViewMode.Mount ? 0.02f : 0.05f;
            Order(_cam.transform, _cam.transform.position);
            Order(_guide.transform, _guide.transform.position);
            Order(_mountModel, _mountModel.position);
            Order(_tripod.transform, _tripod.transform.position);
            for (int i = 0; i < _legs.childCount; i++) Order(_legs.GetChild(i), _legs.GetChild(i).position);
        }

        private void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= Hide;
            if (BodyView.Spectator == _spec) BodyView.Spectator = null;
            if (_spec != null) _spec.targetTexture = null;
            if (Recorder.Source == _rt) Recorder.Source = null;
            if (_rt != null) { _rt.Release(); Destroy(_rt); }
        }
    }
}
