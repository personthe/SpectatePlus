using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace SpectatePlus
{
    // Decides who sees your body: the spectator camera, and with Show body on, everyone, you included.
    // A camera sitting in your head gets it without the head.
    internal class BodyView : MonoBehaviour
    {
        public static Camera Spectator;
        public static bool SpectatorWants;
        private Dummy _dummy;

        private void OnEnable() { RenderPipelineManager.beginCameraRendering += Draw; }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= Draw;
            Drop();
        }

        private void Drop()
        {
            if (_dummy != null) _dummy.Destroy();
            _dummy = null;
        }

        private void FixedUpdate()
        {
            if (_dummy != null && Body.Ready) _dummy.Step();
        }

        private void LateUpdate()
        {
            if (!(Plugin.ShowBody.Value || (Spectator != null && SpectatorWants)) || !Body.Ready) { Drop(); return; }
            if (_dummy == null) _dummy = new Dummy();
            _dummy.Pose();
        }

        private void Draw(ScriptableRenderContext context, Camera cam)
        {
            if (_dummy == null || !Body.Ready) return;
            bool on = Plugin.ShowBody.Value || (cam == Spectator && SpectatorWants);
            _dummy.Show(on, (cam.transform.position - Body.Head.position).sqrMagnitude < 0.09f);
        }
    }
}
