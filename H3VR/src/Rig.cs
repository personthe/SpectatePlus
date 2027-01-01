using FistVR;
using UnityEngine;

namespace SpectatePlus
{
    // How you had it set up, so it can be put back the same in the next level.
    internal class Setup
    {
        public readonly Vector3[] Pos = new Vector3[4];
        public readonly Quaternion[] Rot = new Quaternion[4];
        public bool Pinned, Clipped, TripodPlaced, CameraHidden, NoScenery, Bare;
        public Vector3 Facing;
    }

    // The camera handle, the preview screen and the desktop camera. Destroying it removes all three.
    internal class Rig : MonoBehaviour
    {
        private Handle _camHandle, _screenHandle, _mountHandle, _tripodHandle, _guideHandle;
        private Material _blue;
        private IconButton _pin, _eye;
        public bool Bare;              // everything but the eye button is hidden
        private Vector3 _facing;       // your front, in body space: the guide mirrors the camera across you
        private float _orbit;          // degrees of a 180 still to go
        private float _aspect = 16f / 9f, _shownWidth, _restWidth, _shift;
        private Transform _legs;
        private readonly Transform[] _leg = new Transform[3];
        private bool _tripodPlaced;
        private Transform _mountModel;
        private Menu _menu;
        private Backdrop _backdrop;
        private int _sceneMask;
        private Camera _spec;
        private Feed _feed;
        private Transform _quad;
        private Panel _frame;
        private BoxCollider _screenArea;
        private bool _shownOpen;
        private Material _screenMat, _dark, _red, _ink;
        private Texture2D _inkDot;
        private Mesh _mesh;
        private int _hidden;
        private Renderer[] _visuals;

        private Vector3 _smoothPos;
        private Quaternion _smoothRot;
        private ViewMode _lastMode;

        public void Build()
        {
            _hidden = LayerMask.NameToLayer("ExcludeFromSpecCam");
            // only use that layer if the headset camera draws it
            if (_hidden < 0 || (GM.CurrentPlayerBody.EyeCam.cullingMask & (1 << _hidden)) == 0) _hidden = 0;

            Transform head = GM.CurrentPlayerBody.Head;
            Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.ProjectOnPlane(head.up, Vector3.up);
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);

            // camera: just in front of you, looking back at you
            Vector3 camPos = head.position + fwd * 1.1f;
            _camHandle = MakeHandle("Camera", camPos, Quaternion.LookRotation(head.position - camPos), 0.07f);
            _camHandle.InHandOffset = new Vector3(0f, 0.03f, 0.03f);
            BuildBody(_camHandle.transform);

            // screen: straight ahead, put in its proper place once its size is known
            Vector3 screenPos = head.position + fwd * 0.6f;
            _screenHandle = MakeHandle("Screen", screenPos, Quaternion.LookRotation(screenPos - head.position), 0f);
            _screenHandle.InHandOffset = new Vector3(0f, 0.11f, 0.08f);
            BuildScreen(_screenHandle.transform);

            // attachment camera: starts in reach, ready to clip onto a rail
            Vector3 mountPos = head.position + fwd * 0.45f + right * 0.2f - Vector3.up * 0.3f;
            _mountHandle = MakeHandle("Mount", mountPos, Quaternion.LookRotation(fwd), 0.035f);
            _mountHandle.InHandOffset = new Vector3(0f, 0.02f, 0.02f);
            _mountHandle.Clips = true;
            _mountHandle.SetHome();
            _mountModel = new GameObject("Model").transform;
            _mountModel.SetParent(_mountHandle.transform, false);
            BuildMountBody(_mountModel);

            // tripod: stands on the floor and stays where you leave it
            _tripodHandle = MakeHandle("Tripod", camPos, _camHandle.transform.rotation, 0.07f);
            _tripodHandle.InHandOffset = new Vector3(0f, 0.03f, 0.03f);
            _tripodHandle.World = true;
            BuildBody(_tripodHandle.transform);
            BuildLegs();

            // guide: a see-through copy of a camera behind you, mirrored to where you can reach it
            _guideHandle = MakeHandle("Guide", camPos, _camHandle.transform.rotation, 0.07f);
            _guideHandle.InHandOffset = _camHandle.InHandOffset;
            BuildGuide(_guideHandle.transform);
            FaceNow();

            int point = Menu.PointingLayer();
            _pin = IconButton.Make(_screenHandle.transform, "Pin", Icons.Tripod(), _hidden, point);
            _pin.Click = () => _screenHandle.World = !_screenHandle.World;
            _eye = IconButton.Make(_screenHandle.transform, "Eye", Icons.Eye(), _hidden, point);
            _eye.Click = () => Bare = !Bare;

            BuildCamera();
            _sceneMask = _spec.cullingMask;
            _menu = new GameObject("Menu").AddComponent<Menu>();
            _menu.transform.SetParent(_screenHandle.transform, false);
            _menu.BringTripod = PlaceTripod;
            _menu.ReturnMount = _mountHandle.Return;
            _menu.FlipMount = _mountHandle.Flip;
            _menu.Orbit = StartOrbit;
            _menu.Close = Plugin.Instance.TurnOff;
            _menu.Build(_hidden, _ink);
            _backdrop = _spec.gameObject.AddComponent<Backdrop>();
            _backdrop.Setup(_spec, transform);
            _menu.Background = _backdrop;
            SizeScreen(16f / 9f);
            _visuals = GetComponentsInChildren<Renderer>(true);
            PlaceScreen();
            PlaceCamera();
            _smoothPos = _camHandle.LocalPos;
            _smoothRot = _camHandle.LocalRot;
            Camera.onPreCull += OnAnyPreCull;
        }

        private Handle MakeHandle(string name, Vector3 pos, Quaternion rot, float radius)
        {
            var go = new GameObject("SpectatePlus " + name);
            go.transform.SetParent(transform, false);
            go.transform.position = pos;
            go.transform.rotation = rot;

            int layer = LayerMask.NameToLayer("Interactable");
            if (layer >= 0) go.layer = layer;
            // no radius: a flat box over the whole picture, sized along with it
            Collider grip;
            if (radius > 0f)
            {
                var sphere = go.AddComponent<SphereCollider>();
                sphere.radius = radius;
                grip = sphere;
            }
            else grip = _screenArea = go.AddComponent<BoxCollider>();
            grip.isTrigger = true;

            var handle = go.AddComponent<Handle>();
            handle.ControlType = FVRInteractionControlType.GrabHold;
            handle.Grip = grip;
            handle.Remember();
            return handle;
        }

        private GameObject Part(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            DestroyImmediate(go.GetComponent<Collider>());
            go.layer = _hidden;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        private void BuildLegs()
        {
            _legs = new GameObject("Legs").transform;
            _legs.SetParent(transform, false);
            for (int i = 0; i < 3; i++)
                _leg[i] = Part(PrimitiveType.Cylinder, _legs, Vector3.zero, Vector3.one, _dark).transform;
        }

        // stands the tripod in front of you, facing you
        private void PlaceTripod()
        {
            Transform head = GM.CurrentPlayerBody.Head;
            Vector3 pos = OverPreview(1.3f);
            _tripodHandle.ForceBreakInteraction();
            _tripodHandle.Puller = null;
            _tripodHandle.transform.position = pos;
            _tripodHandle.transform.rotation = Quaternion.LookRotation(head.position - Vector3.up * 0.2f - pos);
            _tripodHandle.Remember();
            _tripodPlaced = true;
        }

        // three legs from under the camera down to whatever it is standing over
        private void StandLegs()
        {
            Transform t = _tripodHandle.transform;
            Vector3 top = t.position - Vector3.up * 0.04f;
            Transform space = GM.CurrentPlayerBody.Head.parent;
            float floor = space != null ? space.position.y : top.y - 1.3f;
            RaycastHit hit;
            if (Physics.Raycast(top, Vector3.down, out hit, 3f, ~0, QueryTriggerInteraction.Ignore))
                floor = hit.point.y;
            float height = Mathf.Max(0.05f, top.y - floor);
            float spread = Mathf.Min(0.35f, height * 0.25f);
            // pointing straight up or down, the legs take their direction from the top of the camera
            Vector3 flat = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            if (flat.sqrMagnitude < 0.01f) flat = Vector3.ProjectOnPlane(t.up, Vector3.up);
            Vector3 fwd = flat.normalized;
            for (int i = 0; i < 3; i++)
            {
                Vector3 foot = top + Quaternion.Euler(0f, 180f + i * 120f, 0f) * fwd * spread - Vector3.up * height;
                _leg[i].position = (top + foot) / 2f;
                _leg[i].rotation = Quaternion.FromToRotation(Vector3.up, top - foot);
                _leg[i].localScale = new Vector3(0.014f, Vector3.Distance(top, foot) / 2f, 0.014f);
            }
        }

        private void BuildBody(Transform t)
        {
            GameObject body = Part(PrimitiveType.Cube, t, new Vector3(0f, 0f, -0.01f), new Vector3(0.09f, 0.06f, 0.07f), null);
            _dark = new Material(body.GetComponent<Renderer>().sharedMaterial);
            _dark.color = new Color(0.08f, 0.08f, 0.09f);
            body.GetComponent<Renderer>().sharedMaterial = _dark;
            _red = new Material(_dark);
            _red.color = new Color(0.9f, 0.05f, 0.05f);

            GameObject lens = Part(PrimitiveType.Cylinder, t, new Vector3(0f, 0f, 0.038f), new Vector3(0.045f, 0.014f, 0.045f), _dark);
            lens.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            Part(PrimitiveType.Sphere, t, new Vector3(0.03f, 0.036f, 0.01f), Vector3.one * 0.012f, _red);
        }

        private void BuildMountBody(Transform t)
        {
            Part(PrimitiveType.Cube, t, Vector3.zero, new Vector3(0.028f, 0.028f, 0.04f), _dark);
            Part(PrimitiveType.Cube, t, new Vector3(0f, -0.018f, 0f), new Vector3(0.022f, 0.008f, 0.03f), _dark);
            GameObject lens = Part(PrimitiveType.Cylinder, t, new Vector3(0f, 0f, 0.023f), new Vector3(0.018f, 0.004f, 0.018f), _dark);
            lens.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            Part(PrimitiveType.Sphere, t, new Vector3(0f, 0.016f, -0.012f), Vector3.one * 0.007f, _red);
        }

        private void BuildScreen(Transform t)
        {
            _mesh = new Mesh();
            _mesh.vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f), new Vector3(0.5f, -0.5f) };
            _mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
            _mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            _mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };

            Shader shader = Shader.Find("Unlit/Texture");
            if (shader == null) shader = Shader.Find("UI/Default");
            _screenMat = new Material(shader);
            // the window itself is solid, so what is behind it stays behind it
            _inkDot = new Texture2D(1, 1);
            _inkDot.SetPixel(0, 0, Menu.Hex(Menu.Ink));
            _inkDot.Apply();
            _ink = new Material(shader);
            _ink.mainTexture = _inkDot;
            _frame = new Panel(t, "Frame", _hidden, _ink, 0.002f, true);

            var quad = new GameObject("Picture");
            quad.layer = _hidden;
            quad.AddComponent<MeshFilter>().sharedMesh = _mesh;
            quad.AddComponent<MeshRenderer>().sharedMaterial = _screenMat;
            quad.transform.SetParent(t, false);
            _quad = quad.transform;
        }

        private void SizeScreen(float aspect)
        {
            _aspect = aspect;
            _shownWidth = 0f;
            LayScreen();
        }

        private void LayScreen()
        {
            float w = Plugin.ScreenWidth.Value;
            bool sizing = _menu != null && _menu.Sizing && _restWidth > 0f;
            if (!sizing)
            {
                // the slider was let go: leave the picture where it is and bring the handle back to its middle
                if (_shift != 0f)
                {
                    _screenHandle.transform.position += _screenHandle.transform.right * _shift;
                    _screenHandle.Remember();
                    _shift = 0f;
                    _shownWidth = 0f;
                }
                _restWidth = w;
            }
            bool open = Plugin.MenuOpen.Value;
            if (w == _shownWidth && open == _shownOpen) return;
            _shownWidth = w;
            _shownOpen = open;
            float h = w / _aspect, m = h / Menu.PictureHeight, border = Menu.Border * m;
            // while the slider is held the right-hand edge stays put, so the menu does not move from under the laser
            _shift = sizing ? (_restWidth - w) / 2f : 0f;
            _quad.localScale = new Vector3(w, h, 1f);
            _quad.localPosition = new Vector3(_shift, 0f, 0f);
            // with the menu out the two are one window, so only the outer corners are round
            _frame.Shape(Menu.PictureHeight * _aspect + Menu.Border * 2f, Menu.Height, Menu.Corner, true, !open);
            _frame.transform.localScale = new Vector3(m, m, 1f);
            _frame.transform.localPosition = new Vector3(_shift, 0f, 0.002f);
            // the picture can be taken hold of anywhere, corner to corner
            _screenArea.size = new Vector3(w, h, 0.04f);
            _screenArea.center = new Vector3(_shift, 0f, 0f);

            // two icons along the top, from the left corner
            float k = Mathf.Clamp(m, 0.8f, 2.5f), size = IconButton.Size * k;
            float x = _shift - w / 2f - border + size / 2f, y = h / 2f + border + 0.005f * k + size / 2f;
            _pin.Place(new Vector3(x, y, 0f), k);
            _eye.Place(new Vector3(x + size + 0.005f * k, y, 0f), k);

            if (_menu == null || sizing) return;
            // the menu hangs off the right-hand edge and grows with the screen
            _menu.transform.localScale = new Vector3(m, m, 1f);
            _menu.transform.localPosition = new Vector3(w / 2f + border + Menu.Width * m / 2f, 0f, 0f);   // flush with the frame
        }

        private void BuildGuide(Transform t)
        {
            _blue = new Material(Shader.Find("Sprites/Default"));
            Color c = Menu.Show(new Color(0.25f, 0.6f, 1f));
            c.a = 0.4f;
            _blue.color = c;
            Part(PrimitiveType.Cube, t, new Vector3(0f, 0f, -0.01f), new Vector3(0.09f, 0.06f, 0.07f), _blue);
            GameObject lens = Part(PrimitiveType.Cylinder, t, new Vector3(0f, 0f, 0.038f), new Vector3(0.045f, 0.014f, 0.045f), _blue);
            lens.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            Part(PrimitiveType.Sphere, t, new Vector3(0.03f, 0.036f, 0.01f), Vector3.one * 0.012f, _blue);
        }

        // which way you are facing now, kept relative to the body so stick turns carry it along
        private void FaceNow()
        {
            Transform head = GM.CurrentPlayerBody.Head;
            Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.ProjectOnPlane(head.up, Vector3.up);
            Vector3 origin;
            Quaternion yaw;
            Handle.Anchor(out origin, out yaw);
            _facing = Quaternion.Inverse(yaw) * fwd.normalized;
        }

        private void StartOrbit()
        {
            if (_orbit > 0f) return;
            FaceNow();
            _orbit = 180f;
        }

        // the same place and aim on the other side of you
        private void Mirror(Handle from, Handle to)
        {
            to.LocalPos = Vector3.Reflect(from.LocalPos, _facing);
            to.LocalRot = Quaternion.LookRotation(
                Vector3.Reflect(from.LocalRot * Vector3.forward, _facing),
                Vector3.Reflect(from.LocalRot * Vector3.up, _facing));
        }

        private void FollowCamera(bool third)
        {
            bool camHeld = _camHandle.IsHeld || _camHandle.Puller != null;
            bool guideHeld = _guideHandle.IsHeld || _guideHandle.Puller != null;
            if (camHeld || guideHeld || !third) _orbit = 0f;
            if (_orbit > 0f)
            {
                float step = Mathf.Min(_orbit, Time.deltaTime * 225f);
                _orbit -= step;
                Quaternion turn = Quaternion.Euler(0f, step, 0f);
                _camHandle.LocalPos = turn * _camHandle.LocalPos;
                _camHandle.LocalRot = turn * _camHandle.LocalRot;
            }
            if (guideHeld && !camHeld)
            {
                _guideHandle.Follow();
                Mirror(_guideHandle, _camHandle);
                _camHandle.Follow();
            }
            else
            {
                _camHandle.Follow();
                Mirror(_camHandle, _guideHandle);
                _guideHandle.Follow();
            }
        }

        private Handle[] Kept { get { return new[] { _camHandle, _screenHandle, _mountHandle, _tripodHandle }; } }

        public void Save(Setup s)
        {
            Handle[] kept = Kept;
            for (int i = 0; i < kept.Length; i++)
            {
                s.Pos[i] = kept[i].KeepPos;
                s.Rot[i] = kept[i].KeepRot;
            }
            s.Pinned = _screenHandle.World;
            s.Clipped = _mountHandle.Clipped;
            s.TripodPlaced = _tripodPlaced;
            s.CameraHidden = _menu.CameraHidden;
            s.NoScenery = _backdrop.On;
            s.Bare = Bare;
            s.Facing = _facing;
        }

        public void Load(Setup s)
        {
            _camHandle.Restore(s.Pos[0], s.Rot[0], false, false);
            _screenHandle.Restore(s.Pos[1], s.Rot[1], s.Pinned, false);
            _mountHandle.Restore(s.Pos[2], s.Rot[2], false, s.Clipped);
            if (s.TripodPlaced) _tripodHandle.Restore(s.Pos[3], s.Rot[3], true, false);
            _tripodPlaced = s.TripodPlaced;
            _menu.CameraHidden = s.CameraHidden;
            _backdrop.On = s.NoScenery;
            Bare = s.Bare;
            _facing = s.Facing;
            _smoothPos = _camHandle.LocalPos;
            _smoothRot = _camHandle.LocalRot;
        }

        // brings a hidden preview back in front of you
        public void ResetWindow()
        {
            Bare = false;
            PlaceScreen();
        }

        // your heading, flat
        private static Vector3 Ahead()
        {
            Transform head = GM.CurrentPlayerBody.Head;
            Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.ProjectOnPlane(head.up, Vector3.up);
            return fwd.normalized;
        }

        // straight ahead of you, a touch below eye level, further off the bigger it is
        private void PlaceScreen()
        {
            FVRPlayerBody body = GM.CurrentPlayerBody;
            Transform head = body.Head, space = head.parent != null ? head.parent : body.transform;
            Vector3 fwd = Ahead();
            float away = Mathf.Clamp(Plugin.ScreenWidth.Value * 1.25f, 0.6f, 1.5f);
            // not inside a wall
            foreach (RaycastHit hit in Physics.RaycastAll(head.position, fwd, away + 0.1f, ~0, QueryTriggerInteraction.Ignore))
                if (hit.rigidbody == null && !hit.transform.IsChildOf(body.transform) && !hit.transform.IsChildOf(space))
                    away = Mathf.Min(away, Mathf.Max(0.45f, hit.distance - 0.1f));
            Vector3 pos = head.position + fwd * away - Vector3.up * 0.12f * away;
            _screenHandle.ForceBreakInteraction();
            _screenHandle.Puller = null;
            _screenHandle.World = false;
            _screenHandle.transform.position = pos;
            _screenHandle.transform.rotation = Quaternion.LookRotation(pos - head.position);
            _screenHandle.Remember();
            _shift = 0f;
            _shownWidth = 0f;
        }

        // the camera looks at you from just over the top of the preview
        private void PlaceCamera()
        {
            Vector3 pos = OverPreview(1.1f);
            _camHandle.transform.position = pos;
            _camHandle.transform.rotation = Quaternion.LookRotation(GM.CurrentPlayerBody.Head.position - pos);
            _camHandle.Remember();
            FaceNow();
        }

        // a spot straight ahead, high enough to be seen over the preview when that is in the way
        private Vector3 OverPreview(float distance)
        {
            Transform head = GM.CurrentPlayerBody.Head;
            Vector3 fwd = Ahead(), to = _screenHandle.transform.position - head.position;
            float w = Plugin.ScreenWidth.Value, away = Vector3.Dot(to, fwd), up = 0f;
            float aside = Mathf.Abs(Vector3.Dot(to, Vector3.Cross(Vector3.up, fwd)));
            if (away > 0.2f && aside < w / 2f + 0.1f)
                up = Mathf.Clamp((to.y + w / _aspect / 2f) / away * distance + 0.09f, 0f, 0.6f);
            return head.position + fwd * distance + Vector3.up * up;
        }

        private void BuildCamera()
        {
            GameObject prefab = ManagerSingleton<GM>.Instance.SpectatorCamPrefab;
            GameObject go;
            if (prefab != null)
            {
                go = Instantiate(prefab);
            }
            else
            {
                go = new GameObject("Camera");
                go.AddComponent<Camera>().CopyFrom(GM.CurrentPlayerBody.EyeCam);
            }
            go.name = "SpectatePlus View";
            go.transform.SetParent(transform, false);
            go.SetActive(true);
            var ears = go.GetComponent<AudioListener>();
            if (ears != null) ears.enabled = false;

            _spec = go.GetComponent<Camera>();
            _spec.enabled = true;
            _spec.targetTexture = null;
            _spec.stereoTargetEye = StereoTargetEyeMask.None;
            _spec.rect = new Rect(0f, 0f, 1f, 1f);
            _spec.depth = 100f;
            _spec.nearClipPlane = 0.05f;
            _spec.fieldOfView = Plugin.Fov.Value;
            if (_hidden > 0) _spec.cullingMask &= ~(1 << _hidden);

            _feed = go.AddComponent<Feed>();
            _feed.Screen = _screenMat;
            _feed.Resized = SizeScreen;
            Recorder.Main.Watch(_spec);         // after the feed, so it sees the finished picture
        }

        // never draw the camera model or the screen into the spectator window
        private void OnAnyPreCull(Camera cam)
        {
            bool visible = cam != _spec;
            for (int i = 0; i < _visuals.Length; i++)
                if (_visuals[i] != null) _visuals[i].enabled = visible;
        }

        private void LateUpdate()
        {
            if (GM.CurrentPlayerBody == null || _spec == null) return;
            ViewMode mode = Plugin.Mode.Value;
            FollowCamera(mode == ViewMode.ThirdPerson);
            _screenHandle.Follow();
            _mountHandle.Follow();
            _mountHandle.Preview(_mountModel);
            if (mode == ViewMode.Tripod && !_tripodPlaced) PlaceTripod();
            _tripodHandle.Follow();

            bool seen = !Bare;
            Show(_camHandle, seen && mode == ViewMode.ThirdPerson && !_menu.CameraHidden);
            // the guide is for a camera behind you; one in front is already in reach
            bool behind = Vector3.Dot(_camHandle.LocalPos, _facing) < 0f;
            Show(_guideHandle, seen && mode == ViewMode.ThirdPerson && !_menu.CameraHidden && _orbit <= 0f
                && (behind || _guideHandle.IsHeld || _guideHandle.Puller != null));
            Show(_mountHandle, mode == ViewMode.Mount && seen);
            Show(_tripodHandle, mode == ViewMode.Tripod && seen);
            _legs.gameObject.SetActive(mode == ViewMode.Tripod && seen);
            if (mode == ViewMode.Tripod) StandLegs();

            bool screen = Plugin.ShowScreen.Value;
            Show(_screenHandle, screen);
            _screenHandle.Grip.enabled = seen;
            _quad.gameObject.SetActive(seen);
            _frame.transform.gameObject.SetActive(seen);
            _pin.gameObject.SetActive(seen);
            _menu.gameObject.SetActive(seen);
            _feed.enabled = screen && seen;
            LayScreen();
            _pin.Draw(_screenHandle.World);
            _eye.Draw(Bare);
            _menu.Mounted = _mountHandle.Clipped;
            if (seen) _menu.Refresh();

            Vector3 origin;
            Quaternion yaw;
            Handle.Anchor(out origin, out yaw);
            Handle source = mode == ViewMode.Mount ? _mountHandle : mode == ViewMode.Tripod ? _tripodHandle : _camHandle;
            Vector3 wantPos = source.LocalPos;
            Quaternion wantRot = source.LocalRot;
            if (mode == ViewMode.FirstPerson)
            {
                Transform head = GM.CurrentPlayerBody.Head;
                Quaternion inv = Quaternion.Inverse(yaw);
                // keep the horizon level, except when looking almost straight up or down
                Vector3 up = Mathf.Abs(head.forward.y) < 0.9f ? Vector3.up : head.up;
                wantPos = inv * (head.position + head.forward * 0.08f - origin);
                wantRot = inv * Quaternion.LookRotation(head.forward, up);
            }

            // smoothing is done relative to the body, so walking and teleporting don't lag;
            // a camera clipped to a gun must stay rigid, or the gun drifts out of view
            float s = Plugin.Smoothing.Value;
            bool rigid = s <= 0f || mode != _lastMode || (mode == ViewMode.Mount && _mountHandle.Clipped)
                || (mode == ViewMode.Tripod && !_tripodHandle.IsHeld && _tripodHandle.Puller == null);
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
            // first person sees what your own eyes see, so your head doesn't block the view
            int mask = mode == ViewMode.FirstPerson ? GM.CurrentPlayerBody.EyeCam.cullingMask : _sceneMask;
            if (_hidden > 0) mask &= ~(1 << _hidden);
            _spec.cullingMask = mask;
        }

        private static void Show(Handle handle, bool on)
        {
            if (handle.gameObject.activeSelf == on) return;
            if (!on)
            {
                handle.ForceBreakInteraction();
                handle.Puller = null;
            }
            handle.gameObject.SetActive(on);
        }

        private void OnDestroy()
        {
            Camera.onPreCull -= OnAnyPreCull;
            if (_camHandle != null) _camHandle.ForceBreakInteraction();
            if (_screenHandle != null) _screenHandle.ForceBreakInteraction();
            if (_mountHandle != null) _mountHandle.ForceBreakInteraction();
            if (_tripodHandle != null) _tripodHandle.ForceBreakInteraction();
            if (_guideHandle != null) _guideHandle.ForceBreakInteraction();
            if (_pin != null) _pin.Dispose();
            if (_eye != null) _eye.Dispose();
            if (_blue != null) Destroy(_blue);
            if (_screenMat != null) Destroy(_screenMat);
            if (_ink != null) Destroy(_ink);
            if (_inkDot != null) Destroy(_inkDot);
            if (_frame != null) Destroy(_frame.Mesh);
            if (_dark != null) Destroy(_dark);
            if (_red != null) Destroy(_red);
            if (_mesh != null) Destroy(_mesh);
        }
    }

    // Copies what the spectator camera drew onto the preview screen, so nothing is rendered twice.
    internal class Feed : MonoBehaviour
    {
        public Material Screen;
        public System.Action<float> Resized;
        private RenderTexture _rt;

        private void OnRenderImage(RenderTexture src, RenderTexture dest)
        {
            if (_rt == null)
            {
                float aspect = (float)src.width / src.height;
                _rt = new RenderTexture(640, Mathf.Max(1, Mathf.RoundToInt(640 / aspect)), 0);
                Screen.mainTexture = _rt;
                Resized(aspect);
            }
            Graphics.Blit(src, _rt);
            Graphics.Blit(src, dest);
        }

        private void OnDestroy()
        {
            if (_rt == null) return;
            _rt.Release();
            Destroy(_rt);
        }
    }
}
