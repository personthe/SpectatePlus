using System;
using System.Collections.Generic;
using FistVR;
using UnityEngine;

namespace SpectatePlus
{
    // The card beside the preview screen. Point at a button and pull the trigger.
    internal class Menu : MonoBehaviour
    {
        public const float Width = 0.160f;
        private const float ButtonWidth = 0.146f, HalfWidth = 0.071f, Row = 0.027f, Step = 0.032f, Height = 0.236f;
        private const float Px = 0.03f / 56f;   // a 56 px button is 3 cm tall
        private const int TextSize = 64;

        public Backdrop Background;
        public bool CameraHidden;
        public Action BringTripod, ReturnMount, FlipMount, Orbit;
        private float _slid = -1f;
        public bool Sizing { get { return Time.time - _slid < 0.2f; } }
        public bool Mounted;

        private readonly List<MenuButton> _buttons = new List<MenuButton>();
        private MenuButton _third, _first, _mount, _mountSplit, _return, _tripod, _camera, _cameraSplit, _turn, _scenery, _fov, _size;
        private FancyText _title;
        private Transform _panel;
        private HotdogTab _tab;
        private Pill _card, _edge;
        private Font _font;
        private Material[] _layers;
        private int _visualLayer, _pointLayer;

        public void Build(int visualLayer)
        {
            _visualLayer = visualLayer;
            _pointLayer = PointingLayer();
            _font = Resources.GetBuiltinResource<Font>("Arial.ttf");

            // back to front: card edge, card, button shadow, button rim, face, slider level, lettering
            Shader flat = Shader.Find("Sprites/Default");
            _layers = new Material[7];
            for (int i = 0; i < _layers.Length; i++)
            {
                _layers[i] = new Material(i == 6 ? _font.material.shader : flat);
                _layers[i].renderQueue = 3000 + i;
            }
            _layers[6].mainTexture = _font.material.mainTexture;

            _tab = HotdogTab.Make(transform, _visualLayer, _pointLayer);

            // everything that folds away
            _panel = new GameObject("Panel").transform;
            _panel.SetParent(transform, false);

            _edge = MakePill(_panel, "Edge", Width + 3f * Px, Height + 3f * Px, 17f * Px, 0, 0.0016f);
            _card = MakePill(_panel, "Card", Width, Height, 16f * Px, 1, 0.0012f);

            float y = Height / 2f - 0.019f;
            _title = new FancyText(this, _panel, 24f, new Vector3(0f, y, -0.0004f));
            _title.Set("SPECTATE+");

            y -= 0.030f;
            // the camera modes sit two to a line
            float side = (ButtonWidth - HalfWidth) / 2f;
            _third = Make("3rd person", Hex(0x3f7f79), -side, y, HalfWidth);
            _first = Make("FPS", Hex(0x6d5c93), side, y, HalfWidth);
            y -= Step;
            _mount = Make("Mount", Hex(0x9a6c42), -side, y, HalfWidth);
            _tripod = Make("Tripod", Hex(0x8a8250), side, y, HalfWidth);
            // while the mount camera is on a gun its button splits into Mount and Return
            const float quarter = 0.0345f, apart = (HalfWidth - quarter) / 2f;
            _mountSplit = Make("Mount", Hex(0x9a6c42), -side - apart, y, quarter);
            _return = Make("Return", Hex(0x92546a), -side + apart, y, quarter);
            _mountSplit.Label.Scale(0.78f);
            _return.Label.Scale(0.78f);
            _return.Click = () => ReturnMount();
            y -= Step;
            _camera = Make("Hide camera", Hex(0x92546a), 0f, y, ButtonWidth);
            // in 3rd person the row splits to make room for the 180
            _cameraSplit = Make("Hide camera", Hex(0x92546a), -side, y, HalfWidth);
            _cameraSplit.Label.Scale(0.8f);
            _turn = Make("180", Hex(0x44728c), side, y, HalfWidth);
            _turn.Click = () => Orbit();
            y -= Step;
            _scenery = Make("Hide scenery", Hex(0x52794f), 0f, y, ButtonWidth);
            y -= Step;
            _fov = Make("FOV", Hex(0x44728c), 0f, y, ButtonWidth);
            _fov.Sideways = true;
            y -= Step;
            _size = Make("Size", Hex(0x44728c), 0f, y, ButtonWidth);
            _size.Sideways = true;

            _third.Click = () => Plugin.Mode.Value = ViewMode.ThirdPerson;
            _first.Click = () => Plugin.Mode.Value = ViewMode.FirstPerson;
            _mount.Click = _mountSplit.Click = () => Plugin.Mode.Value = ViewMode.Mount;
            // pressing Tripod again brings it back to you
            _tripod.Click = () =>
            {
                if (Plugin.Mode.Value == ViewMode.Tripod) BringTripod();
                else Plugin.Mode.Value = ViewMode.Tripod;
            };
            // in mount mode this button turns the mount camera round instead
            _camera.Click = _cameraSplit.Click = () =>
            {
                if (Plugin.Mode.Value == ViewMode.Mount) FlipMount();
                else CameraHidden = !CameraHidden;
            };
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

        private MenuButton Make(string text, Color color, float x, float y, float width)
        {
            var go = new GameObject("Button " + text);
            go.layer = _pointLayer;
            go.transform.SetParent(_panel, false);
            go.transform.localPosition = new Vector3(x, y, 0f);

            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(width, Row, 0.006f);

            var button = go.AddComponent<MenuButton>();
            button.MaxPointingRange = 8f;
            button.Box = box;
            button.Text = text;
            button.Accent = color;

            var look = new GameObject("Look").transform;
            look.SetParent(go.transform, false);
            button.Look = look;
            button.Shadow = MakePill(look, "Shadow", width, Row, Row / 2f, 2, 0.0006f);
            button.Shadow.transform.localPosition += new Vector3(0f, -5f * Px, 0f);
            button.Rim = MakePill(look, "Rim", width, Row, Row / 2f, 3, 0.0003f);
            button.Face = MakePill(look, "Face", width - 4f * Px, Row - 4f * Px, Row / 2f - 2f * Px, 4, 0f);
            button.Level = MakePill(look, "Level", width - 4f * Px, Row - 4f * Px, Row / 2f - 2f * Px, 5, -0.0002f);
            button.Label = new FancyText(this, look, 22f, new Vector3(0f, 0f, -0.0006f));
            _buttons.Add(button);
            return button;
        }

        private Pill MakePill(Transform parent, string name, float w, float h, float r, int layer, float z)
        {
            var go = new GameObject(name);
            go.layer = _visualLayer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0f, z);
            var pill = new Pill(go.transform, w, h, r);
            go.AddComponent<MeshFilter>().sharedMesh = pill.Mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = _layers[layer];
            return pill;
        }

        internal TextMesh Letter(Transform parent, char c, float pixels)
        {
            var go = new GameObject("Letter");
            go.layer = _visualLayer;
            go.transform.SetParent(parent, false);
            var mesh = go.AddComponent<TextMesh>();
            mesh.font = _font;
            mesh.fontStyle = FontStyle.Bold;
            mesh.fontSize = TextSize;
            mesh.characterSize = pixels * Px * 10f / TextSize;
            mesh.anchor = TextAnchor.MiddleCenter;
            mesh.text = c.ToString();
            go.GetComponent<MeshRenderer>().sharedMaterial = _layers[6];
            return mesh;
        }

        internal float Advance(string text, int i, float pixels)
        {
            _font.RequestCharactersInTexture(text, TextSize, FontStyle.Bold);
            CharacterInfo info;
            _font.GetCharacterInfo(text[i], out info, TextSize, FontStyle.Bold);
            return info.advance * pixels * Px / TextSize;
        }

        public void Refresh()
        {
            float t = Time.time;
            bool isOpen = Plugin.MenuOpen.Value;
            if (_panel.gameObject.activeSelf != isOpen) _panel.gameObject.SetActive(isOpen);
            // the hotdog sticks out of the screen when folded, and out of the menu when unfolded
            float edge = isOpen ? Width / 2f : -Width / 2f;
            _tab.transform.localPosition = new Vector3(edge + HotdogTab.Length / 2f, 0f, 0.0008f);
            _tab.Draw();
            ViewMode mode = Plugin.Mode.Value;
            _layers[6].mainTexture = _font.material.mainTexture;

            Color panel = Hex(0x0e1117), border = Hex(0x2a303b);
            panel.a = 0.94f;   // any lower and bright rooms show through as grey
            border.a = 0.95f;
            _edge.Paint(border);
            _card.Paint(panel);
            _title.Draw(t, 0f, 2.5f * Px, Hex(0xd5dae3), 0.5f);

            _third.On = mode == ViewMode.ThirdPerson;
            _first.On = mode == ViewMode.FirstPerson;
            _mount.On = _mountSplit.On = mode == ViewMode.Mount;
            Active(_mount, !Mounted);
            Active(_mountSplit, Mounted);
            Active(_return, Mounted);
            _tripod.On = mode == ViewMode.Tripod;
            bool mount = mode == ViewMode.Mount;
            _camera.Disabled = mode != ViewMode.ThirdPerson && !mount;
            _camera.On = CameraHidden && mode == ViewMode.ThirdPerson;
            _camera.Text = mount ? "Flip camera" : CameraHidden ? "Show camera" : "Hide camera";
            bool third = mode == ViewMode.ThirdPerson;
            _cameraSplit.On = _camera.On;
            _cameraSplit.Text = _camera.Text;
            Active(_camera, !third);
            Active(_cameraSplit, third);
            Active(_turn, third);
            _scenery.On = Background.On;
            _scenery.Text = Background.On ? "Show scenery" : "Hide scenery";

            float fov = Plugin.Fov.Value;
            _fov.Text = "FOV " + fov.ToString("0");
            _fov.Amount = Mathf.InverseLerp(10f, 150f, fov);

            float width = Plugin.ScreenWidth.Value;
            _size.Text = "Size " + (width * 100f).ToString("0");
            _size.Amount = Mathf.InverseLerp(SmallScreen, BigScreen, width);

            for (int i = 0; i < _buttons.Count; i++)
                _buttons[i].Draw();
        }

        private static void Active(MenuButton button, bool on)
        {
            if (button.gameObject.activeSelf != on) button.gameObject.SetActive(on);
        }

        private void OnDestroy()
        {
            if (_tab != null) _tab.Dispose();
            foreach (MeshFilter filter in GetComponentsInChildren<MeshFilter>(true))
                if (filter.name != "Letter" && filter.name != "Hotdog") Destroy(filter.sharedMesh);
            if (_layers == null) return;
            foreach (Material m in _layers) Destroy(m);
        }
    }

    // A flat rectangle, drawn as columns so the slider can fill part of it.
    internal class Pill
    {
        public readonly Mesh Mesh = new Mesh();
        public readonly Transform transform;

        private const int Corner = 6, Middle = 16, Columns = Corner * 2 + Middle + 1;
        private readonly float _width, _height;
        private readonly float[] _x = new float[Columns], _half = new float[Columns];
        private readonly Vector3[] _points = new Vector3[Columns * 3];
        private readonly Color[] _colors = new Color[Columns * 3];

        public Pill(Transform at, float width, float height, float radius)
        {
            transform = at;
            _width = width;
            _height = height;
            float r = 0f;   // sharp corners
            for (int i = 0; i < Columns; i++)
            {
                float x;
                if (i < Corner) x = -width / 2f + r * (1f - Mathf.Cos(i * Mathf.PI / 2f / Corner));
                else if (i > Corner + Middle) x = width / 2f - r * (1f - Mathf.Cos((Columns - 1 - i) * Mathf.PI / 2f / Corner));
                else x = Mathf.Lerp(-width / 2f + r, width / 2f - r, (i - Corner) / (float)Middle);
                float into = Mathf.Max(0f, Mathf.Abs(x) - (width / 2f - r));
                _x[i] = x;
                _half[i] = height / 2f - r + Mathf.Sqrt(Mathf.Max(0f, r * r - into * into));
            }

            var triangles = new int[(Columns - 1) * 12];
            int n = 0;
            for (int i = 0; i < Columns - 1; i++)
                for (int row = 0; row < 2; row++)
                {
                    int a = i * 3 + row, b = a + 3;
                    triangles[n++] = a; triangles[n++] = a + 1; triangles[n++] = b + 1;
                    triangles[n++] = a; triangles[n++] = b + 1; triangles[n++] = b;
                }
            for (int i = 0; i < Columns; i++)
                for (int row = 0; row < 3; row++)
                    _points[i * 3 + row] = new Vector3(_x[i], (row - 1) * _half[i], 0f);
            Mesh.MarkDynamic();
            Mesh.vertices = _points;
            Mesh.triangles = triangles;
            Mesh.RecalculateBounds();
            Paint(Color.white);
        }

        // shine is the position of a slanted bright band, in widths from the left edge
        public void Paint(Color color, float shine = -9f, float strength = 0f)
        {
            color = Menu.Show(color);
            for (int i = 0; i < Columns; i++)
                for (int row = 0; row < 3; row++)
                {
                    int k = i * 3 + row;
                    float along = (_points[k].x + _points[k].y * 0.6f) / _width + 0.5f;
                    float lit = Mathf.Clamp01(1f - Mathf.Abs(along - shine) / 0.14f) * strength;
                    Color c = Color.Lerp(color, Color.white, lit);
                    c.a = color.a;
                    _colors[k] = c;
                }
            Mesh.colors = _colors;
        }

        // fills from the left up to an amount, for the slider
        public void Fill(float amount)
        {
            float edge = -_width / 2f + _width * amount;
            for (int i = 0; i < Columns; i++)
            {
                float x = Mathf.Min(_x[i], edge);
                _points[i * 3] = new Vector3(x, -_half[i], 0f);
                _points[i * 3 + 1] = new Vector3(x, 0f, 0f);
                _points[i * 3 + 2] = new Vector3(x, _half[i], 0f);
            }
            Mesh.vertices = _points;
            Mesh.RecalculateBounds();
        }
    }

    // Lettering that never sits still: each letter rides a wave, a sheen sweeps the word,
    // and each has a soft shadow.
    internal class FancyText
    {
        private readonly Menu _menu;
        private readonly Transform _root;
        private readonly float _pixels;
        private readonly List<TextMesh> _letters = new List<TextMesh>(), _shadows = new List<TextMesh>();
        private readonly List<float> _at = new List<float>();
        private string _text;
        private float _width;

        private const float Px = 0.03f / 56f;

        public FancyText(Menu menu, Transform parent, float pixels, Vector3 at)
        {
            _menu = menu;
            _pixels = pixels;
            _root = new GameObject("Text").transform;
            _root.SetParent(parent, false);
            _root.localPosition = at;
            // made up front, so the rig can keep every letter out of the spectator window
            for (int i = 0; i < 14; i++)
            {
                _shadows.Add(_menu.Letter(_root, ' ', _pixels));
                _letters.Add(_menu.Letter(_root, ' ', _pixels));
            }
        }

        public void Scale(float k)
        {
            _root.localScale = new Vector3(k, k, 1f);
        }

        public void Set(string text)
        {
            if (text == _text) return;
            _text = text;
            _width = 0f;
            _at.Clear();
            for (int i = 0; i < text.Length; i++)
            {
                float w = _menu.Advance(text, i, _pixels);
                _at.Add(_width + w / 2f);
                _width += w;
            }
            // letters are kept and reused; the extra ones are just left blank
            while (_letters.Count < text.Length)
            {
                _shadows.Add(_menu.Letter(_root, ' ', _pixels));
                _letters.Add(_menu.Letter(_root, ' ', _pixels));
            }
            for (int i = 0; i < _letters.Count; i++)
            {
                string c = i < text.Length ? text[i].ToString() : "";
                _letters[i].text = c;
                _shadows[i].text = c;
            }
        }

        public void Draw(float t, float phase, float amplitude, Color ink, float sheen)
        {
            float band = Mathf.Repeat(t * 0.55f + phase * 0.1f, 1.6f) - 0.3f;
            for (int i = 0; i < _at.Count; i++)
            {
                float x = _at[i] - _width / 2f;
                float y = Mathf.Sin(t * 2.6f + i * 0.55f + phase) * amplitude;
                _letters[i].transform.localPosition = new Vector3(x, y, -0.0002f);
                _shadows[i].transform.localPosition = new Vector3(x + 1.5f * Px, y - 2.5f * Px, 0f);
                float lit = Mathf.Clamp01(1f - Mathf.Abs(_at[i] / _width - band) / 0.14f) * sheen;
                _letters[i].color = Menu.Show(Color.Lerp(ink, Color.white, lit));
                _shadows[i].color = new Color(0f, 0f, 0f, 0.16f);
            }
        }
    }

    // Half a hotdog poking out of an edge. Point at it and pull the trigger to fold or unfold the menu.
    internal class HotdogTab : FVRPointable
    {
        private const float Thickness = 0.032f;
        public const float Length = Thickness * 157f / 128f;

        private Material _mat;
        private Texture2D _picture;
        private Mesh _mesh;

        public static HotdogTab Make(Transform parent, int visualLayer, int pointLayer)
        {
            var go = new GameObject("Hotdog tab");
            go.layer = pointLayer;
            go.transform.SetParent(parent, false);
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(Length, Thickness, 0.006f);
            var tab = go.AddComponent<HotdogTab>();
            tab.MaxPointingRange = 8f;
            tab.Build(visualLayer);
            return tab;
        }

        private void Build(int layer)
        {
            _picture = new Texture2D(2, 2);
            using (var stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("hotdog.png"))
            {
                var bytes = new byte[stream.Length];
                int read = 0;
                while (read < bytes.Length) read += stream.Read(bytes, read, bytes.Length - read);
                _picture.LoadImage(bytes);
            }
            _picture.wrapMode = TextureWrapMode.Clamp;

            _mat = new Material(Shader.Find("Sprites/Default"));
            _mat.mainTexture = _picture;
            _mat.renderQueue = 3002;

            float x = Length / 2f, y = Thickness / 2f;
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
        }

        private float _out = Tucked;
        private const float Tucked = 0.5f;

        // only half of it peeks out until you point at it
        public void Draw()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.033f);
            _out = Mathf.MoveTowards(_out, m_isBeingPointedAt ? 1f : Tucked, dt * (1f - Tucked) / 0.12f);
            // the tip stays in the picture and the rest slides back behind the edge
            float left = -Length / 2f, right = left + Length * _out, y = Thickness / 2f;
            _mesh.vertices = new[] { new Vector3(left, -y), new Vector3(left, y), new Vector3(right, y), new Vector3(right, -y) };
            float u = 1f - _out;
            _mesh.uv = new[] { new Vector2(u, 0f), new Vector2(u, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
            _mesh.RecalculateBounds();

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
        public Transform Look;
        public Pill Shadow, Rim, Face, Level;
        public FancyText Label;
        public Color Accent;
        public string Text;
        public bool On, Disabled, Sideways;
        public float Amount;
        public Action Click;
        public Action<float> Slide;

        private float _fill;
        private const float Px = 0.03f / 56f;

        public void Draw()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.033f);
            bool hover = m_isBeingPointedAt && !Disabled;

            _fill = Mathf.MoveTowards(_fill, On ? 1f : 0f, dt / 0.2f);
            Color off = Menu.Hex(0x232830);
            Color body = Sideways ? off : Color.Lerp(off, Color.Lerp(off, Accent, 0.75f), _fill);
            if (hover) body = Color.Lerp(body, Color.white, 0.08f);
            if (Disabled) { body = off; body.a = 0.5f; }
            Color rim = Color.Lerp(off, Accent, hover ? 1f : 0.7f);
            if (Disabled) rim = Menu.Hex(0x343a44);

            Shadow.Paint(new Color(0f, 0f, 0f, 0.3f));
            Rim.Paint(rim);
            Face.Paint(body);
            Level.Fill(Sideways ? Amount : 0f);
            Level.Paint(Color.Lerp(off, Accent, 0.75f));

            Label.Set(Text);
            Label.Draw(0f, 0f, 0f, Disabled ? Menu.Hex(0x5f6673) : Menu.Hex(0xd5dae3), 0f);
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
