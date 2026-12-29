using System;
using BepInEx;
using BepInEx.Configuration;
using FistVR;
using HarmonyLib;
using Sodalite.Api;
using UnityEngine;

namespace SpectatePlus
{
    internal enum ViewMode { ThirdPerson, FirstPerson, Mount, Tripod }

    [BepInPlugin(Guid, "SPECTATE+", "1.11.0")]
    [BepInDependency("nrgill28.Sodalite", BepInDependency.DependencyFlags.HardDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "h3vr.spectateplus";

        internal static ConfigEntry<float> Fov, Smoothing, ScreenWidth;
        internal static ConfigEntry<bool> TurnWithBody, ShowScreen;
        internal static ConfigEntry<ViewMode> Mode;
        internal static ConfigEntry<Color> KeyColor;
        internal static ConfigEntry<bool> MenuOpen;
        internal static Plugin Instance;

        private Rig _rig;

        private void Awake()
        {
            Instance = this;
            Fov = Config.Bind("Camera", "FieldOfView", 70f,
                new ConfigDescription("Field of view of the spectator camera.", new AcceptableValueRange<float>(10f, 150f)));
            Smoothing = Config.Bind("Camera", "Smoothing", 0.1f,
                new ConfigDescription("Seconds of smoothing on the spectator view. 0 is off.", new AcceptableValueRange<float>(0f, 0.5f)));
            TurnWithBody = Config.Bind("Camera", "TurnWithBody", false,
                "False: the camera turns only when you stick/snap turn. True: it also swings around with your torso.");
            ShowScreen = Config.Bind("Screen", "ShowScreen", true, "Show the preview screen.");
            ScreenWidth = Config.Bind("Screen", "Width", 0.32f,
                new ConfigDescription("Preview screen width in metres.", new AcceptableValueRange<float>(0.1f, 1.5f)));

            Mode = Config.Bind("Camera", "Mode", ViewMode.ThirdPerson, "Last mode picked on the screen menu.");
            KeyColor = Config.Bind("Background", "Color", new Color(0f, 1f, 0f, 1f),
                "Colour behind you when the background is hidden. Key it out in your streaming software.");

            MenuOpen = Config.Bind("Screen", "MenuOpen", true, "Whether the screen menu is unfolded.");

            Harmony.CreateAndPatchAll(typeof(LaserGrab), Guid);
            WristMenuAPI.SpawnSection.Buttons.Add(new WristMenuButton("SPECTATE+", (sender, args) => Toggle()));
        }

        private void Toggle()
        {
            // hidden with the eye button: the wrist button brings the preview back instead of putting everything away
            if (_rig != null && _rig.Bare)
            {
                _rig.ResetWindow();
                return;
            }
            if (_rig != null)
            {
                Destroy(_rig.gameObject);
                _rig = null;
                return;
            }
            if (GM.CurrentPlayerBody == null) return;
            try
            {
                _rig = new GameObject("SpectatePlus").AddComponent<Rig>();
                _rig.Build();
            }
            catch (Exception e)
            {
                Logger.LogError("Could not spawn the camera: " + e);
                if (_rig != null) Destroy(_rig.gameObject);
                _rig = null;
            }
        }
    }
}
