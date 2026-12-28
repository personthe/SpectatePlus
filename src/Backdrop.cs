using System;
using System.Collections.Generic;
using FistVR;
using HarmonyLib;
using UnityEngine;

namespace SpectatePlus
{
    // "Hide background": only you, your hands and items are drawn by the spectator camera, on a
    // solid colour that streaming software can key out. The scenery is switched off just while
    // that camera draws, and straight back on, so the headset view never changes.
    internal class Backdrop : MonoBehaviour
    {
        private Camera _cam;
        private Transform _rig;
        private bool _on, _fog, _fogOff;
        private CameraClearFlags _flags;
        private Color _color;
        private float _scanned;
        private readonly List<Renderer> _scenery = new List<Renderer>();
        private readonly List<Renderer> _off = new List<Renderer>();
        private readonly List<Terrain> _terrainOff = new List<Terrain>();
        private readonly List<Behaviour> _effects = new List<Behaviour>();

        public void Setup(Camera cam, Transform rig)
        {
            _cam = cam;
            _rig = rig;
            _flags = cam.clearFlags;
            _color = cam.backgroundColor;
            Camera.onPreCull += Before;
            Camera.onPostRender += After;
        }

        public bool On
        {
            get { return _on; }
            set
            {
                _on = value;
                _scanned = -10f;
                if (value)
                {
                    // bloom and colour grading would shift the key colour
                    foreach (Behaviour b in _cam.GetComponents<Behaviour>())
                        if (b.enabled && b.GetType().Name == "PostProcessLayer")
                        {
                            b.enabled = false;
                            _effects.Add(b);
                        }
                }
                else
                {
                    foreach (Behaviour b in _effects)
                        if (b != null) b.enabled = true;
                    _effects.Clear();
                    _cam.clearFlags = _flags;
                    _cam.backgroundColor = _color;
                }
            }
        }

        private void Scan()
        {
            _scanned = Time.time;
            _scenery.Clear();
            var keep = new List<Transform> { _rig };
            FVRPlayerBody body = GM.CurrentPlayerBody;
            keep.Add(body.transform);
            if (body.Head.parent != null) keep.Add(body.Head.parent);
            Type game = AccessTools.TypeByName("H3MP.GameManager");
            if (game != null)
            {
                var field = AccessTools.Field(game, "currentPlayerBody");
                var custom = field == null ? null : field.GetValue(null) as Component;
                if (custom != null) keep.Add(custom.transform);
            }

            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                if (!Keep(r, keep)) _scenery.Add(r);
        }

        private static bool Keep(Renderer r, List<Transform> roots)
        {
            Transform t = r.transform;
            for (int i = 0; i < roots.Count; i++)
                if (t.IsChildOf(roots[i])) return true;
            if (r.GetComponentInParent<FVRViveHand>() != null) return true;
            return r.GetComponentInParent<FVRPhysicalObject>() != null && r.GetComponentInParent<SosigLink>() == null;
        }

        private void Before(Camera cam)
        {
            Restore();
            if (cam != _cam || !_on || GM.CurrentPlayerBody == null) return;
            if (Time.time - _scanned > 1f) Scan();

            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = Plugin.KeyColor.Value;
            _fog = RenderSettings.fog;
            _fogOff = true;
            RenderSettings.fog = false;
            for (int i = 0; i < _scenery.Count; i++)
            {
                Renderer r = _scenery[i];
                if (r == null || !r.enabled) continue;
                r.enabled = false;
                _off.Add(r);
            }
            foreach (Terrain terrain in Terrain.activeTerrains)
                if (terrain.enabled)
                {
                    terrain.enabled = false;
                    _terrainOff.Add(terrain);
                }
        }

        private void After(Camera cam)
        {
            if (cam == _cam) Restore();
        }

        private void Restore()
        {
            for (int i = 0; i < _off.Count; i++)
                if (_off[i] != null) _off[i].enabled = true;
            _off.Clear();
            for (int i = 0; i < _terrainOff.Count; i++)
                if (_terrainOff[i] != null) _terrainOff[i].enabled = true;
            _terrainOff.Clear();
            if (_fogOff) RenderSettings.fog = _fog;
            _fogOff = false;
        }

        private void OnDestroy()
        {
            Camera.onPreCull -= Before;
            Camera.onPostRender -= After;
            Restore();
        }
    }
}
