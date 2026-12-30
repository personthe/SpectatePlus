using System;
using System.Collections.Generic;
using FistVR;
using UnityEngine;

namespace SpectatePlus
{
    // The two small square buttons on top of the preview screen.
    internal class IconButton : FVRPointable
    {
        public const float Size = 0.027f;
        public Action Click;

        private static readonly List<IconButton> All = new List<IconButton>();
        private BoxCollider _box;
        private Material _back, _front;
        private Mesh _mesh;
        private Panel _face;
        private Texture2D _picture;

        public static IconButton Make(Transform parent, string name, Texture2D picture, int visualLayer, int pointLayer)
        {
            var go = new GameObject(name + " button");
            go.layer = pointLayer;
            go.transform.SetParent(parent, false);
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(Size, Size, 0.006f);
            var button = go.AddComponent<IconButton>();
            button.MaxPointingRange = 8f;
            button._box = box;
            button.Build(picture, visualLayer);
            All.Add(button);
            return button;
        }

        // whether a laser is on one of the buttons
        public static bool Aimed(Ray ray, float range)
        {
            RaycastHit hit;
            foreach (IconButton b in All)
                if (b != null && b.gameObject.activeInHierarchy && b._box.Raycast(ray, out hit, range)) return true;
            return false;
        }

        private void Build(Texture2D picture, int layer)
        {
            _picture = picture;
            float h = Size * 0.43f;
            _mesh = new Mesh();
            _mesh.vertices = new[] { new Vector3(-h, -h), new Vector3(-h, h), new Vector3(h, h), new Vector3(h, -h) };
            _mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
            _mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            _mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            _back = new Material(Shader.Find("Sprites/Default"));
            _back.renderQueue = 3000;
            _face = new Panel(transform, "Back", layer, _back, 0.0004f).Shape(Size, Size, 0.004f);
            _front = Layer("Icon", layer, 3001, 0f);
            _front.mainTexture = _picture;
        }

        private Material Layer(string name, int layer, int queue, float z)
        {
            var go = new GameObject(name);
            go.layer = layer;
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 0f, z);
            go.AddComponent<MeshFilter>().sharedMesh = _mesh;
            var material = new Material(Shader.Find("Sprites/Default"));
            material.renderQueue = queue;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return material;
        }

        public void Place(Vector3 at, float scale)
        {
            transform.localPosition = at;
            transform.localScale = Vector3.one * scale;
        }

        public void Draw(bool on)
        {
            Color back = Menu.Hex(on ? Menu.Lit : Menu.Idle);
            if (m_isBeingPointedAt) back = Color.Lerp(back, Color.white, 0.15f);
            _face.Paint(back);
            _front.color = Menu.Show(Menu.Hex(0xd5dae3));
        }

        public override void OnPoint(FVRViveHand hand)
        {
            base.OnPoint(hand);
            if (hand.Input.TriggerDown && Click != null) Click();
        }

        public void Dispose()
        {
            All.Remove(this);
            Destroy(_mesh);
            Destroy(_face.Mesh);
            Destroy(_back);
            Destroy(_front);
            Destroy(_picture);
        }
    }

    // The icons are drawn here rather than shipped as pictures.
    internal static class Icons
    {
        private const int N = 64;

        public static Texture2D Tripod()
        {
            return Draw(p =>
                Box(p, 32f, 47f, 13f, 8f) || Box(p, 47f, 47f, 4f, 5f) || Line(p, 32, 38, 32, 30, 2.5f)
                || Line(p, 32, 32, 16, 9, 2.5f) || Line(p, 32, 32, 48, 9, 2.5f) || Line(p, 32, 32, 32, 9, 2.5f));
        }

        public static Texture2D Eye()
        {
            // two arcs that meet at the corners, and the pupil
            return Draw(p =>
            {
                Vector2 low = new Vector2(32f, 10f), high = new Vector2(32f, 54f);
                float a = Vector2.Distance(p, low), b = Vector2.Distance(p, high);
                bool inside = a <= 34f && b <= 34f, core = a <= 29f && b <= 29f;
                return (inside && !core) || Vector2.Distance(p, new Vector2(32f, 32f)) <= 7f;
            });
        }

        private static Texture2D Draw(Func<Vector2, bool> ink)
        {
            var texture = new Texture2D(N, N, TextureFormat.ARGB32, true);
            var pixels = new Color[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int hits = 0;
                    for (int i = 0; i < 16; i++)
                        if (ink(new Vector2(x + (i % 4 + 0.5f) / 4f, y + (i / 4 + 0.5f) / 4f))) hits++;
                    pixels[y * N + x] = new Color(1f, 1f, 1f, hits / 16f);
                }
            texture.SetPixels(pixels);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.Apply();
            return texture;
        }

        private static bool Box(Vector2 p, float x, float y, float halfWidth, float halfHeight)
        {
            return Mathf.Abs(p.x - x) <= halfWidth && Mathf.Abs(p.y - y) <= halfHeight;
        }

        private static bool Line(Vector2 p, float ax, float ay, float bx, float by, float half)
        {
            Vector2 a = new Vector2(ax, ay), ab = new Vector2(bx, by) - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return Vector2.Distance(p, a + ab * t) <= half;
        }
    }
}
