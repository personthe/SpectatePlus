using UnityEngine;

namespace SpectatePlus
{
    // A flat shape with rounded corners. Either side can be left square, where two of them meet.
    internal class Panel
    {
        public readonly Mesh Mesh = new Mesh();
        public readonly Transform transform;
        private const int Arc = 6, Points = 1 + 4 * (Arc + 1);
        private readonly bool _solid;
        private Color[] _colors;
        private Color _color = Color.white;
        private Vector2 _size;
        private bool _left, _right;

        // solid: seen from behind too
        public Panel(Transform parent, string name, int layer, Material material, float z, bool solid = false)
        {
            var go = new GameObject(name);
            go.layer = layer;
            transform = go.transform;
            transform.SetParent(parent, false);
            transform.localPosition = new Vector3(0f, 0f, z);
            _solid = solid;
            Mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = Mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        public Panel Shape(float width, float height, float radius, bool left = true, bool right = true)
        {
            var size = new Vector2(width, height);
            if (_colors != null && size == _size && left == _left && right == _right) return this;
            _size = size;
            _left = left;
            _right = right;
            float x = width / 2f, y = height / 2f;
            radius = Mathf.Min(radius, Mathf.Min(x, y));
            var points = new Vector3[Points];
            int n = 1;
            for (int c = 0; c < 4; c++)
            {
                float sx = c < 2 ? -1f : 1f, sy = c == 1 || c == 2 ? 1f : -1f;
                float r = (c < 2 ? left : right) ? radius : 0f;
                for (int k = 0; k <= Arc; k++)
                {
                    float a = (270f - 90f * c - 90f * k / Arc) * Mathf.Deg2Rad;
                    points[n++] = new Vector3(sx * (x - r) + Mathf.Cos(a) * r, sy * (y - r) + Mathf.Sin(a) * r, 0f);
                }
            }
            var triangles = new int[(Points - 1) * (_solid ? 6 : 3)];
            for (int i = 0, t = 0; i < Points - 1; i++)
            {
                int a = i + 1, b = i + 2 < Points ? i + 2 : 1;
                triangles[t++] = 0; triangles[t++] = a; triangles[t++] = b;
                if (_solid) { triangles[t++] = 0; triangles[t++] = b; triangles[t++] = a; }
            }
            Mesh.Clear();
            Mesh.vertices = points;
            Mesh.uv = new Vector2[Points];
            Mesh.triangles = triangles;
            Mesh.RecalculateBounds();
            _colors = new Color[Points];
            Fill();
            return this;
        }

        public void Paint(Color color)
        {
            if (color == _color) return;
            _color = color;
            Fill();
        }

        private void Fill()
        {
            Color c = Menu.Show(_color);
            for (int i = 0; i < _colors.Length; i++) _colors[i] = c;
            Mesh.colors = _colors;
        }
    }
}
