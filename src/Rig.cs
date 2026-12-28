using FistVR;
using UnityEngine;

namespace SpectatePlus
{
    // The camera handle, the preview screen and the desktop camera. Destroying it removes all three.
    internal class Rig : MonoBehaviour
    {
        private Handle _camHandle, _screenHandle, _mountHandle, _tripodHandle;
        private Transform _legs;
        private readonly Transform[] _leg = new Transform[3];
        private bool _tripodPlaced;
        private Transform _mountModel;
        private Menu _menu;
        private Backdrop _backdrop;
        private int _sceneMask;
        private Camera _spec;
        private Feed _feed;
        private Transform _quad, _frame;
        private Material _screenMat, _dark, _red;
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

            // screen: low and to the left, facing you
            Vector3 screenPos = head.position + fwd * 0.6f - right * 0.35f - Vector3.up * 0.3f;
            _screenHandle = MakeHandle("Screen", screenPos, Quaternion.LookRotation(screenPos - head.position), 0.09f);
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

            BuildCamera();
            _sceneMask = _spec.cullingMask;
            _menu = new GameObject("Menu").AddComponent<Menu>();
            _menu.transform.SetParent(_screenHandle.transform, false);
            _menu.BringTripod = PlaceTripod;
            _menu.ReturnMount = _mountHandle.Return;
            _menu.FlipMount = _mountHandle.Flip;
            _menu.Build(_hidden);
            _backdrop = _spec.gameObject.AddComponent<Backdrop>();
            _backdrop.Setup(_spec, transform);
            _menu.Background = _backdrop;
            SizeScreen(16f / 9f);
            _visuals = GetComponentsInChildren<Renderer>(true);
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
            var sphere = go.AddComponent<SphereCollider>();
            sphere.isTrigger = true;
            sphere.radius = radius;

            var handle = go.AddComponent<Handle>();
            handle.ControlType = FVRInteractionControlType.GrabHold;
            handle.Grip = sphere;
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
            Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.ProjectOnPlane(head.up, Vector3.up);
            Vector3 pos = head.position + fwd.normalized * 1.3f;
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
            Vector3 fwd = Vector3.ProjectOnPlane(t.forward, Vector3.up).normalized;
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
            _frame = Part(PrimitiveType.Cube, t, new Vector3(0f, 0f, 0.008f), Vector3.one, _dark).transform;

            _mesh = new Mesh();
            _mesh.vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f), new Vector3(0.5f, -0.5f) };
            _mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
            _mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            _mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };

            Shader shader = Shader.Find("Unlit/Texture");
            if (shader == null) shader = Shader.Find("UI/Default");
            _screenMat = new Material(shader);

            var quad = new GameObject("Picture");
            quad.layer = _hidden;
            quad.AddComponent<MeshFilter>().sharedMesh = _mesh;
            quad.AddComponent<MeshRenderer>().sharedMaterial = _screenMat;
            quad.transform.SetParent(t, false);
            _quad = quad.transform;
        }

        private void SizeScreen(float aspect)
        {
            float w = Plugin.ScreenWidth.Value, h = w / aspect;
            _quad.localScale = new Vector3(w, h, 1f);
            _frame.localScale = new Vector3(w + 0.012f, h + 0.012f, 0.01f);
            if (_menu == null) return;
            // the menu hangs off the right-hand edge and grows with the screen
            float k = w / 0.32f;
            _menu.transform.localScale = Vector3.one * k;
            _menu.transform.localPosition = new Vector3(w / 2f + 0.006f + Menu.Width * k / 2f, 0f, 0f);   // flush with the frame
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
            _camHandle.Follow();
            _screenHandle.Follow();
            _mountHandle.Follow();
            _mountHandle.Preview(_mountModel);
            if (mode == ViewMode.Tripod && !_tripodPlaced) PlaceTripod();
            _tripodHandle.Follow();

            Show(_camHandle, mode == ViewMode.ThirdPerson && !_menu.CameraHidden);
            Show(_mountHandle, mode == ViewMode.Mount);
            Show(_tripodHandle, mode == ViewMode.Tripod);
            _legs.gameObject.SetActive(mode == ViewMode.Tripod);
            if (mode == ViewMode.Tripod) StandLegs();
            Show(_screenHandle, Plugin.ShowScreen.Value);
            _feed.enabled = Plugin.ShowScreen.Value;
            _menu.Mounted = _mountHandle.Clipped;
            _menu.Refresh();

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
            if (_screenMat != null) Destroy(_screenMat);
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
