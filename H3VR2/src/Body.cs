using Footlong;
using HarmonyLib;
using UnityEngine;

namespace SpectatePlus
{
    // What the mod reads from the game's player.
    internal static class Body
    {
        private static Player _player;
        private static readonly AccessTools.FieldRef<Player, Transform> Space = AccessTools.FieldRefAccess<Player, Transform>("_transPlayspace");
        private static readonly AccessTools.FieldRef<Player, Transform> Torso = AccessTools.FieldRefAccess<Player, Transform>("_transTorso");

        public static Player Player
        {
            get
            {
                if (_player == null) _player = Object.FindAnyObjectByType<Player>();
                return _player;
            }
        }

        public static bool Ready { get { return Player != null && Player.Head != null; } }
        public static Transform Head { get { return Player.Head; } }

        public static Transform Playspace
        {
            get { Transform s = Space(Player); return s != null ? s : Player.transform; }
        }

        // the ground under you. The play space itself is lifted in seated mode and drops when you crouch.
        public static float Floor
        {
            get
            {
                var feet = Player.CharacterController;
                return feet != null ? feet.transform.position.y : Playspace.position.y;
            }
        }

        public static Camera Eyes
        {
            get { var c = Head.GetComponentInChildren<Camera>(); return c != null ? c : Camera.main; }
        }

        // the point and heading the cameras are kept relative to
        public static void Anchor(out Vector3 origin, out Quaternion yaw)
        {
            Transform torso = Torso(Player);
            if (torso == null) torso = Head;
            origin = new Vector3(torso.position.x, Playspace.position.y, torso.position.z);
            Transform facing = Plugin.TurnWithBody.Value ? torso : Playspace;
            yaw = Quaternion.Euler(0f, facing.eulerAngles.y, 0f);
        }

        // your heading, flat
        public static Vector3 Forward
        {
            get
            {
                Vector3 f = Vector3.ProjectOnPlane(Head.forward, Vector3.up);
                if (f.sqrMagnitude < 0.01f) f = Vector3.ProjectOnPlane(Head.up, Vector3.up);
                return f.normalized;
            }
        }
    }
}
