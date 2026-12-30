using System;
using TMPro;
using UnityEngine;

namespace SpectatePlus
{
    // Flat shapes and lettering, on materials the game is sure to have.
    internal static class Draw
    {
        public static Color Hex(int rgb, float a = 1f)
        {
            return new Color((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, a);
        }

        public static Material Flat(Color color, int queue, Texture texture = null)
        {
            var m = new Material(Canvas.GetDefaultCanvasMaterial());
            m.color = color;
            m.renderQueue = queue;
            if (texture != null) m.mainTexture = texture;
            return m;
        }

        // A solid backing that writes depth, so see-through things behind the window stay behind it.
        // Only made when the game has the shader loaded; the window looks the same without it.
        public static bool Back(Transform panel, float behind)
        {
            Shader solid = null;
            foreach (var s in Resources.FindObjectsOfTypeAll<Shader>())
                if (s.name == "Universal Render Pipeline/Unlit" && s.isSupported) { solid = s; break; }
            if (solid == null) return false;
            var go = new GameObject("Backing");
            go.transform.SetParent(panel, false);
            go.transform.localPosition = new Vector3(0f, 0f, behind);
            go.AddComponent<MeshFilter>().sharedMesh = panel.GetComponent<MeshFilter>().sharedMesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = new Material(solid) { color = Hex(0x14171d) };
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return true;
        }

        private static Mesh _quad;

        public static Transform Quad(Transform parent, string name, Material m, Vector3 pos, Vector2 size)
        {
            if (_quad == null)
            {
                _quad = new Mesh();
                _quad.vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f), new Vector3(0.5f, -0.5f) };
                _quad.uv = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) };
                _quad.colors = new[] { Color.white, Color.white, Color.white, Color.white };
                _quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            }
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = new Vector3(size.x, size.y, 1f);
            go.AddComponent<MeshFilter>().sharedMesh = _quad;
            go.AddComponent<MeshRenderer>().sharedMaterial = m;
            return go.transform;
        }

        // a panel with rounded corners; either side can be left square
        public static Transform Round(Transform parent, string name, Material m, Vector3 pos, Vector2 size, float radius)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var mesh = new Mesh();
            Shape(mesh, size, radius, true, true);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = m;
            return go.transform;
        }

        public static void Shape(Mesh mesh, Vector2 size, float radius, bool left, bool right)
        {
            const int n = 6;
            float x = size.x / 2f, y = size.y / 2f;
            radius = Mathf.Min(radius, Mathf.Min(x, y));
            var points = new Vector3[1 + 4 * (n + 1)];
            var colors = new Color[points.Length];
            var triangles = new int[4 * (n + 1) * 3];
            for (int c = 0, i = 1; c < 4; c++)
            {
                float sx = c < 2 ? -1f : 1f, sy = c == 1 || c == 2 ? 1f : -1f;
                float r = (c < 2 ? left : right) ? radius : 0f;
                for (int k = 0; k <= n; k++, i++)
                {
                    float a = (270f - 90f * c - 90f * k / n) * Mathf.Deg2Rad;
                    points[i] = new Vector3(sx * (x - r) + Mathf.Cos(a) * r, sy * (y - r) + Mathf.Sin(a) * r);
                }
            }
            for (int i = 0; i < points.Length; i++) colors[i] = Color.white;
            for (int i = 0; i < points.Length - 1; i++)
            {
                triangles[i * 3] = 0;
                triangles[i * 3 + 1] = i + 1;
                triangles[i * 3 + 2] = i + 2 < points.Length ? i + 2 : 1;
            }
            mesh.Clear();
            mesh.vertices = points;
            mesh.uv = new Vector2[points.Length];
            mesh.colors = colors;
            mesh.triangles = triangles;
        }

        public static TextMeshPro Text(Transform parent, string text, Vector3 pos, Vector2 size, float height)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshPro>();
            if (t.font == null)
            {
                var fonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
                if (fonts.Length > 0) t.font = fonts[0];
            }
            t.rectTransform.localPosition = pos;
            t.rectTransform.sizeDelta = size;
            t.fontSize = height * 10f;
            t.fontStyle = FontStyles.Bold;
            t.alignment = TextAlignmentOptions.Center;
            t.enableWordWrapping = false;
            t.color = Hex(0xd5dae3);
            t.text = text;
            return t;
        }

        private static bool Box(Vector2 p, float x, float y, float w, float h) { return Mathf.Abs(p.x - x) <= w && Mathf.Abs(p.y - y) <= h; }

        private static bool Line(Vector2 p, float ax, float ay, float bx, float by, float half)
        {
            Vector2 a = new Vector2(ax, ay), ab = new Vector2(bx, by) - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return Vector2.Distance(p, a + ab * t) <= half;
        }

        private static Texture2D Icon(Func<Vector2, bool> ink)
        {
            const int n = 64;
            var texture = new Texture2D(n, n, TextureFormat.ARGB32, true);
            var pixels = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int hits = 0;
                    for (int i = 0; i < 16; i++)
                        if (ink(new Vector2(x + (i % 4 + 0.5f) / 4f, y + (i / 4 + 0.5f) / 4f))) hits++;
                    pixels[y * n + x] = new Color(1f, 1f, 1f, hits / 16f);
                }
            texture.SetPixels(pixels);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.Apply();
            return texture;
        }

        public static Texture2D TripodIcon()
        {
            return Icon(p => Box(p, 32f, 47f, 13f, 8f) || Box(p, 47f, 47f, 4f, 5f) || Line(p, 32, 38, 32, 30, 2.5f)
                || Line(p, 32, 32, 16, 9, 2.5f) || Line(p, 32, 32, 48, 9, 2.5f) || Line(p, 32, 32, 32, 9, 2.5f));
        }

        public static Texture2D EyeIcon()
        {
            return Icon(p =>
            {
                float a = Vector2.Distance(p, new Vector2(32f, 10f)), b = Vector2.Distance(p, new Vector2(32f, 54f));
                return (a <= 34f && b <= 34f && !(a <= 29f && b <= 29f)) || Vector2.Distance(p, new Vector2(32f, 32f)) <= 7f;
            });
        }

        public static Texture2D Hotdog()
        {
            var texture = new Texture2D(2, 2, TextureFormat.ARGB32, true);
            using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("hotdog.png"))
            {
                var bytes = new byte[s.Length];
                for (int at = 0; at < bytes.Length;) at += s.Read(bytes, at, bytes.Length - at);
                ImageConversion.LoadImage(texture, bytes);
            }
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Trilinear;
            texture.anisoLevel = 8;
            return texture;
        }
    }
}
