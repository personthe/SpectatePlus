using System;
using System.Collections.Generic;
using FistVR;
using UnityEngine;

namespace SpectatePlus
{
    // The menu half of the window. Point at a button and pull the trigger.
    internal class Menu : MonoBehaviour
    {
        // the window is measured for a picture this tall, and scaled as a whole from there
        public const float PictureHeight = 0.18f, Border = 0.006f, Height = PictureHeight + Border * 2f, Width = 0.160f, Corner = 0.006f;
        private const float Wide = 0.146f, Half = 0.0705f, Row = 0.0198f, Step = 0.0230f, Round = 0.004f;
        private const float LetterSize = 0.0102f, TitleSize = 0.0135f;
        private const int TextSize = 64;
        internal const int Ink = 0x14171d, Idle = 0x2a303b, Action = 0x3b4554, Dim = 0x1b1f27, Lit = 0x4a7672;
        private const int Words = 0xe3e7ee, Faint = 0x565e6b;

        public Backdrop Background;
        public bool CameraHidden;
        public Action BringTripod, ReturnMount, FlipMount, Orbit, Close;
        private float _slid = -1f;
        public bool Sizing { get { return Time.time - _slid < 0.2f; } }
        public bool Mounted;

        private readonly List<MenuButton> _buttons = new List<MenuButton>();
        private MenuButton _third, _first, _mount, _tripod, _camera, _turn, _return, _scenery, _fov, _size, _close, _record, _shot, _mic;
        private Lettering _title;
        private Transform _panel;
        private HotdogTab _tab;
        private Font _font;
        private Material _faces, _levels, _letters;
        private int _visualLayer, _pointLayer;

        public void Build(int visualLayer, Material ink)
        {
            _visualLayer = visualLayer;
            _pointLayer = PointingLayer();
            _font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            Shader flat = Shader.Find("Sprites/Default");
            _faces = new Material(flat) { renderQueue = 3002 };
            _levels = new Material(flat) { renderQueue = 3003 };
            _letters = new Material(_font.material.shader) { renderQueue = 3006 };
            _letters.mainTexture = _font.material.mainTexture;

            _tab = HotdogTab.Make(transform, _visualLayer, _pointLayer);

            // everything that folds away; the card runs a little way in under the preview's own border
            _panel = new GameObject("Panel").transform;
            _panel.SetParent(transform, false);
            var card = new Panel(_panel, "Card", _visualLayer, ink, 0.002f, true).Shape(Width + 0.002f, Height, Corner, false, true);
            card.transform.localPosition += new Vector3(-0.001f, 0f, 0f);

            float y = Height / 2f - 0.016f, side = (Wide - Half) / 2f;
            _title = new Lettering(this, _panel, TitleSize, new Vector3(0f, y, -0.0006f), Wide, 0);
            _title.Set("SPECTATE+");
            _close = Make("X", 0x835465, Width / 2f - 0.0155f, y, 0.019f, 0.019f);
            _close.Rest = 0x835465;
            _close.Click = () => Close();
            y -= 0.0232f;
            _third = Make("3rd person", Lit, -side, y, Half);
            _first = Make("FPS", 0x6a5f86, side, y, Half);
            y -= Step;
            _mount = Make("Mount", 0x8a6a4a, -side, y, Half);
            _tripod = Make("Tripod", 0x7d7754, side, y, Half);
            y -= Step;
            _camera = Make("Hide camera", 0x835465, -side, y, Half);
            _turn = Make("180", Action, side, y, Half);
            _return = Make("Return", Action, side, y, Half);
            y -= Step;
            _scenery = Make("Hide scenery", 0x52704f, -side, y, Half);
            _mic = Make("Mic: Off", Lit, side, y, Half);
            y -= Step;
            _fov = Make("FOV", Idle, 0f, y, Wide);
            y -= Step;
            _size = Make("Size", Idle, 0f, y, Wide);
            y -= Step;
            _record = Make("Record", 0xa33b45, -side, y, Half);
            _shot = Make("Screenshot", Lit, side, y, Half);
            _record.Rest = _shot.Rest = Action;
            _record.Click = () => Recorder.Main.Toggle();
            _shot.Click = () => Recorder.Main.Screenshot();
            _mic.Click = () => Plugin.RecordMic.Value = !Plugin.RecordMic.Value;
            _camera.Rest = _turn.Rest = _return.Rest = _scenery.Rest = Action;
            Bar(_fov);
            Bar(_size);

            _third.Click = () => Plugin.Mode.Value = ViewMode.ThirdPerson;
            _first.Click = () => Plugin.Mode.Value = ViewMode.FirstPerson;
            _mount.Click = () => Plugin.Mode.Value = ViewMode.Mount;
            // pressing Tripod again brings it back to you
            _tripod.Click = () =>
            {
                if (Plugin.Mode.Value == ViewMode.Tripod) BringTripod();
                else Plugin.Mode.Value = ViewMode.Tripod;
            };
            // in mount mode this button turns the mount camera round instead
            _camera.Click = () =>
            {
                if (Plugin.Mode.Value == ViewMode.Mount) FlipMount();
                else CameraHidden = !CameraHidden;
            };
            _turn.Click = () => Orbit();
            _return.Click = () => ReturnMount();
            _scenery.Click = () => Background.On = !Background.On;
            _fov.Slide = t => Plugin.Fov.Value = Mathf.Round(Mathf.Lerp(10f, 150f, t));
            _size.Slide = t =>
            {
                _slid = Time.time;
                Plugin.ScreenWidth.Value = Mathf.Round(Mathf.Lerp(SmallScreen, BigScreen, t) * 100f) / 100f;
            };
        }

        private const float SmallScreen = 0.15f, BigScreen = 1.2f;

        internal static Color Hex(int rgb)
        {
            return new Color((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f);
        }

        // The game renders in linear colour and takes mesh colours as they are, so colours picked
        // on a normal screen have to be converted or they come out washed out.
        internal static Color Show(Color c)
        {
            return QualitySettings.activeColorSpace == ColorSpace.Linear ? c.linear : c;
        }

        // a layer the game's pointing laser can hit
        internal static int PointingLayer()
        {
            foreach (FVRViveHand hand in UnityEngine.Object.FindObjectsOfType<FVRViveHand>())
            {
                int mask = hand.PointingLayerMask.value;
                int ui = LayerMask.NameToLayer("UI");
                if (ui >= 0 && (mask & (1 << ui)) != 0) return ui;
                for (int i = 0; i < 32; i++)
                    if ((mask & (1 << i)) != 0) return i;
            }
            return 5;
        }

        private MenuButton Make(string text, int accent, float x, float y, float width, float height = Row)
        {
            var go = new GameObject("Button " + text);
            go.layer = _pointLayer;
            go.transform.SetParent(_panel, false);
            go.transform.localPosition = new Vector3(x, y, 0f);

            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(width, height, 0.006f);

            var button = go.AddComponent<MenuButton>();
            button.MaxPointingRange = 8f;
            button.Box = box;
            button.Text = text;
            button.Accent = accent;
            button.Face = new Panel(go.transform, "Face", _visualLayer, _faces, 0f).Shape(width, height, Round);
            button.Label = new Lettering(this, go.transform, LetterSize, new Vector3(0f, 0f, -0.0006f), width - 0.010f, 0);
            _buttons.Add(button);
            return button;
        }

        // a bar you drag: name on the left, value on the right
        private void Bar(MenuButton b)
        {
            float width = b.Box.size.x;
            b.Level = new Panel(b.transform, "Level", _visualLayer, _levels, -0.0002f).Shape(width, Row, Round);
            b.Level.Paint(Hex(0x457885));
            b.Label.Side = -1;
            b.Value = new Lettering(this, b.transform, LetterSize, new Vector3(0f, 0f, -0.0006f), width - 0.010f, 1);
        }

        internal TextMesh Letter(Transform parent, float size)
        {
            var go = new GameObject("Letter");
            go.layer = _visualLayer;
            go.transform.SetParent(parent, false);
            var mesh = go.AddComponent<TextMesh>();
            mesh.font = _font;
            mesh.fontStyle = FontStyle.Bold;
            mesh.fontSize = TextSize;
            mesh.characterSize = size * 10f / TextSize;
            mesh.anchor = TextAnchor.MiddleCenter;
            go.GetComponent<MeshRenderer>().sharedMaterial = _letters;
            return mesh;
        }

        internal float Advance(string text, int i, float size)
        {
            _font.RequestCharactersInTexture(text, TextSize, FontStyle.Bold);
            CharacterInfo info;
            _font.GetCharacterInfo(text[i], out info, TextSize, FontStyle.Bold);
            return info.advance * size / TextSize;
        }

        public void Refresh()
        {
            bool isOpen = Plugin.MenuOpen.Value;
            if (_panel.gameObject.activeSelf != isOpen) _panel.gameObject.SetActive(isOpen);
            // the hotdog sticks out of the screen when folded, and out of the menu when unfolded
            _tab.Draw(isOpen ? Width / 2f : -Width / 2f);
            _letters.mainTexture = _font.material.mainTexture;
            _title.Draw(Hex(Words));

            ViewMode mode = Plugin.Mode.Value;
            bool third = mode == ViewMode.ThirdPerson, mount = mode == ViewMode.Mount;
            _third.On = third;
            _first.On = mode == ViewMode.FirstPerson;
            _mount.On = mount;
            _tripod.On = mode == ViewMode.Tripod;
            // what a mode has no use for is dimmed rather than taken away, so the menu keeps its shape
            _camera.Disabled = !third && !mount;
            _camera.On = CameraHidden && third;
            _camera.Text = mount ? "Flip camera" : CameraHidden ? "Show camera" : "Hide camera";
            Active(_turn, !mount);
            Active(_return, mount);
            _turn.Disabled = !third;
            _return.Disabled = !Mounted;
            _scenery.On = Background.On;
            _scenery.Text = Background.On ? "Show scenery" : "Hide scenery";

            Recorder recorder = Recorder.Main;
            int seconds = (int)recorder.Seconds;
            _record.On = recorder.Recording || recorder.Failed;
            _record.Text = recorder.Failed ? "Failed" : recorder.Recording ? "Stop " + seconds / 60 + ":" + (seconds % 60).ToString("00") : "Record";
            _shot.On = recorder.ShotTaken;
            _shot.Text = recorder.ShotTaken ? "Saved" : "Screenshot";
            _mic.On = Plugin.RecordMic.Value;
            _mic.Text = Plugin.RecordMic.Value ? "Mic: On" : "Mic: Off";

            float fov = Plugin.Fov.Value, width = Plugin.ScreenWidth.Value;
            _fov.Reading = fov.ToString("0");
            _fov.Amount = Mathf.InverseLerp(10f, 150f, fov);
            _size.Reading = (width * 100f).ToString("0");
            _size.Amount = Mathf.InverseLerp(SmallScreen, BigScreen, width);

            for (int i = 0; i < _buttons.Count; i++)
                _buttons[i].Draw();
        }

        internal static Color LetterInk(bool disabled) { return Hex(disabled ? Faint : Words); }
        internal const float ButtonRow = Row, ButtonRound = Round;

        private static void Active(MenuButton button, bool on)
        {
            if (button.gameObject.activeSelf != on) button.gameObject.SetActive(on);
        }

        private void OnDestroy()
        {
            if (_tab != null) _tab.Dispose();
            foreach (MeshFilter filter in GetComponentsInChildren<MeshFilter>(true))
                if (filter.name != "Letter" && filter.name != "Hotdog") Destroy(filter.sharedMesh);
            if (_faces != null) Destroy(_faces);
            if (_levels != null) Destroy(_levels);
            if (_letters != null) Destroy(_letters);
        }
    }

    // One line of text, letter by letter so it can be placed exactly. Shrinks when it has no room.
    internal class Lettering
    {
        public int Side;                // -1 left, 0 middle, 1 right

        private readonly Menu _menu;
        private readonly Transform _root;
        private readonly float _size, _room;
        private readonly List<TextMesh> _letters = new List<TextMesh>();
        private string _text;
        private Color _color = Color.clear;

        public Lettering(Menu menu, Transform parent, float size, Vector3 at, float room, int side)
        {
            _menu = menu;
            _size = size;
            _room = room;
            Side = side;
            _root = new GameObject("Text").transform;
            _root.SetParent(parent, false);
            _root.localPosition = at;
            // made up front, so the rig can keep every letter out of the spectator window
            for (int i = 0; i < 14; i++) _letters.Add(_menu.Letter(_root, _size));
        }

        public void Set(string text)
        {
            if (text == _text) return;
            _text = text;
            float width = 0f;
            var at = new float[_letters.Count];
            for (int i = 0; i < _letters.Count; i++)
            {
                bool used = i < text.Length;
                _letters[i].text = used ? text[i].ToString() : "";
                if (!used) continue;
                float w = _menu.Advance(text, i, _size);
                at[i] = width + w / 2f;
                width += w;
            }
            float k = width > _room ? _room / width : 1f;
            float left = Side < 0 ? -_room / 2f : Side > 0 ? _room / 2f - width * k : -width * k / 2f;
            _root.localScale = new Vector3(k, k, 1f);
            for (int i = 0; i < text.Length && i < _letters.Count; i++)
                _letters[i].transform.localPosition = new Vector3(left / k + at[i], 0f, 0f);
        }

        public void Draw(Color ink)
        {
            if (ink == _color) return;
            _color = ink;
            foreach (TextMesh letter in _letters) letter.color = Menu.Show(ink);
        }
    }

    // Half a hotdog poking out of an edge. Point at it and pull the trigger to fold or unfold the menu.
    internal class HotdogTab : FVRPointable
    {
        private const float Wide = 0.054f, High = 0.0464f;
        private const float Tuck = 0.008f;              // always this far in under the window's edge
        private const float Length = Wide - Tuck;

        private Material _mat;
        private Texture2D _picture;
        private Mesh _mesh;
        private Transform _look;

        public static HotdogTab Make(Transform parent, int visualLayer, int pointLayer)
        {
            var go = new GameObject("Hotdog tab");
            go.layer = pointLayer;
            go.transform.SetParent(parent, false);
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(Length, High, 0.006f);
            var tab = go.AddComponent<HotdogTab>();
            tab.MaxPointingRange = 8f;
            tab.Build(visualLayer);
            return tab;
        }

        private void Build(int layer)
        {
            _picture = new Texture2D(2, 2, TextureFormat.ARGB32, true);
            using (var stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("hotdog.png"))
            {
                var bytes = new byte[stream.Length];
                int read = 0;
                while (read < bytes.Length) read += stream.Read(bytes, read, bytes.Length - read);
                _picture.LoadImage(bytes);
            }
            _picture.wrapMode = TextureWrapMode.Clamp;
            _picture.filterMode = FilterMode.Trilinear;
            _picture.anisoLevel = 8;

            _mat = new Material(Shader.Find("Sprites/Default"));
            _mat.mainTexture = _picture;
            _mat.renderQueue = 2995;       // before the window, which covers the rest of it

            float x = Wide / 2f, y = High / 2f;
            _mesh = new Mesh();
            _mesh.vertices = new[] { new Vector3(-x, -y), new Vector3(-x, y), new Vector3(x, y), new Vector3(x, -y) };
            _mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
            _mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            _mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };

            var picture = new GameObject("Hotdog");
            picture.layer = layer;
            picture.transform.SetParent(transform, false);
            picture.AddComponent<MeshFilter>().sharedMesh = _mesh;
            picture.AddComponent<MeshRenderer>().sharedMaterial = _mat;
            _look = picture.transform;
        }

        private float _out = Tucked;
        private const float Tucked = 0.5f;

        // only half of it peeks out until you point at it; the rest is behind the window
        public void Draw(float edge)
        {
            transform.localPosition = new Vector3(edge + Length / 2f, 0f, 0f);
            float dt = Mathf.Min(Time.deltaTime, 0.033f);
            _out = Mathf.MoveTowards(_out, m_isBeingPointedAt ? 1f : Tucked, dt * (1f - Tucked) / 0.12f);
            _look.localPosition = new Vector3(Length * _out - Length / 2f - Wide / 2f, 0f, 0.006f);

            Color c = Menu.Show(Color.white * (m_isBeingPointedAt ? 1f : 0.88f));
            c.a = 1f;
            _mesh.colors = new[] { c, c, c, c };
        }

        public override void OnPoint(FVRViveHand hand)
        {
            base.OnPoint(hand);
            if (hand.Input.TriggerDown) Plugin.MenuOpen.Value = !Plugin.MenuOpen.Value;
        }

        public void Dispose()
        {
            Destroy(_mesh);
            Destroy(_mat);
            Destroy(_picture);
        }
    }

    internal class MenuButton : FVRPointable
    {
        public BoxCollider Box;
        public Panel Face, Level;
        public Lettering Label, Value;
        public int Accent, Rest = Menu.Idle;
        public string Text, Reading;
        public bool On, Disabled;
        public float Amount;
        public Action Click;
        public Action<float> Slide;

        private float _fill;

        public void Draw()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.033f);
            _fill = Mathf.MoveTowards(_fill, On ? 1f : 0f, dt / 0.15f);
            Color face = Color.Lerp(Menu.Hex(Rest), Menu.Hex(Accent), _fill);
            if (Disabled) face = Menu.Hex(Menu.Dim);
            else if (m_isBeingPointedAt) face = Color.Lerp(face, Color.white, 0.15f);
            Face.Paint(face);

            Color ink = Menu.LetterInk(Disabled);
            Label.Set(Text);
            Label.Draw(ink);
            if (Level == null) return;
            Value.Set(Reading);
            Value.Draw(ink);
            float w = Mathf.Max(0.008f, Box.size.x * Amount);
            Level.Shape(w, Menu.ButtonRow, Menu.ButtonRound);
            Level.transform.localPosition = new Vector3((w - Box.size.x) / 2f, 0f, -0.0002f);
        }

        public override void OnPoint(FVRViveHand hand)
        {
            base.OnPoint(hand);
            if (Disabled) return;
            if (Slide != null)
            {
                if (!hand.Input.TriggerPressed) return;
                var ray = new Ray(hand.Input.OneEuroPointingPos, hand.Input.OneEuroPointRotation * Vector3.forward);
                RaycastHit hit;
                if (!Box.Raycast(ray, out hit, 10f)) return;
                float x = transform.InverseTransformPoint(hit.point).x;
                Slide(Mathf.Clamp01(x / Box.size.x + 0.5f));
            }
            else if (hand.Input.TriggerDown && Click != null)
            {
                Click();
            }
        }
    }
}
