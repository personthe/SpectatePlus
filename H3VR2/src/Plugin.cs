using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Retubed;
using UnityEngine;

namespace SpectatePlus
{
    internal enum ViewMode { ThirdPerson, FirstPerson, Mount, Tripod }

    [BepInPlugin("glasshead.spectateplus2", "SPECTATE+", "0.7.0")]
    public class Plugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        internal static ConfigEntry<ViewMode> Mode;
        internal static ConfigEntry<float> Fov, Width, Smoothing;
        internal static ConfigEntry<bool> TurnWithBody, MenuOpen, ShowBody, RecordMic;
        private static Rig _rig;
        private static bool _on;                // you switched it on and have not switched it off
        private static Setup _setup;
        private float _readySince;
        private int _failed;
        private bool _split;

        void Awake()
        {
            Log = Logger;
            Mode = Config.Bind("Camera", "Mode", ViewMode.ThirdPerson, "Last mode picked on the screen menu.");
            Fov = Config.Bind("Camera", "FieldOfView", 70f, "10 to 150.");
            Smoothing = Config.Bind("Camera", "Smoothing", 0.1f, "Seconds. 0 is none.");
            TurnWithBody = Config.Bind("Camera", "TurnWithBody", false, "The camera swings round when your body turns.");
            Width = Config.Bind("Screen", "Width", 0.32f, "Preview width in metres.");
            MenuOpen = Config.Bind("Screen", "MenuOpen", true, "Whether the screen menu is unfolded.");
            ShowBody = Config.Bind("Body", "ShowBody", false, "Your body is there for you too, not only for the camera.");
            RecordMic = Config.Bind("Record", "Microphone", false, "Videos include your microphone.");
            gameObject.AddComponent<BodyView>();
            gameObject.AddComponent<Recorder>();
            try { _split = WristRow.Patch(); }
            catch (System.Exception e) { Log.LogWarning(e); }
            WristMenu.PortPagesRequested += AddButton;
            foreach (var menu in WristMenu.PortMenus) AddButton(menu);
            Log.LogInfo("SPECTATE+ for H3VR2 loaded.");
        }

        private void AddButton(WristMenu.Menu menu)
        {
            menu.PortAddButton("glasshead_spectateplus", "SPECTATE+", Toggle);
            // should a later RETUBED build its list another way, the second button gets a line of its own
            if (!_split) menu.PortAddButton("glasshead_spectateplus_body", "Show body", () => ShowBody.Value = !ShowBody.Value);
        }

        private float _looked;

        // a mirror's body is kept for scenes that have no mirror
        void Update()
        {
            Return();
            if (Time.time < _looked) return;
            _looked = Time.time + 3f;
            try { Dummy.Remember(); }
            catch (System.Exception e) { Log.LogWarning(e); _looked = float.MaxValue; }
        }

        // a new level takes the camera with it, so it is put back as you had it
        private void Return()
        {
            if (!_on || _rig != null || !Body.Ready) { _readySince = 0f; return; }
            if (_readySince == 0f) _readySince = Time.unscaledTime;
            if (Time.unscaledTime - _readySince < 0.5f) return;
            _readySince = 0f;
            if (Spawn()) _failed = 0;
            else if (++_failed >= 5) { _failed = 0; TurnOff(); }
        }

        private static bool Spawn()
        {
            var rig = new GameObject("SpectatePlus").AddComponent<Rig>();
            try
            {
                rig.Build();
                if (_setup != null) rig.Load(_setup);
                _rig = rig;
                return true;
            }
            catch (System.Exception e) { Log.LogError(e); Destroy(rig.gameObject); return false; }
        }

        internal static void TurnOff()
        {
            _on = false;
            _setup = null;
            if (Recorder.Main != null) Recorder.Main.Stop();
            if (_rig != null) Destroy(_rig.gameObject);
            _rig = null;
        }

        // kept every frame, since a level can be gone without warning
        void LateUpdate()
        {
            if (!_on || _rig == null || !Body.Ready) return;
            if (_setup == null) _setup = new Setup();
            _rig.Save(_setup);
        }

        // spawns it, brings a hidden preview back, or removes it
        internal static void Toggle()
        {
            if (_rig != null && _rig.Bare) { _rig.ResetWindow(); return; }
            if (_on) { TurnOff(); return; }
            _on = Spawn();
        }
    }
}
