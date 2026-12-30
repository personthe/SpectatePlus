using System;
using System.Collections.Generic;
using Footlong.SharedUI;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace SpectatePlus
{
    // Splits the mod's entry on the RETUBED tab in two: SPECTATE+ and Show body.
    internal static class WristRow
    {
        private const string Entry = "RETUBED_Entry glasshead_spectateplus";
        private static System.Reflection.MethodInfo _copy;
        private static readonly List<TMP_Text> _labels = new List<TMP_Text>();

        public static bool Patch()
        {
            var host = AccessTools.TypeByName("PortTest.RecompWrist");
            _copy = host == null ? null : AccessTools.Method(host, "CopyButton");
            if (_copy == null || _copy.GetParameters().Length != 5) return false;
            new Harmony("glasshead.spectateplus2").Patch(_copy, postfix: new HarmonyMethod(typeof(WristRow), nameof(Copied)));
            return true;
        }

        private static void Copied(object __0, string __2, ReactiveButton __result)
        {
            if (__2 != Entry || __result == null) return;
            var made = new List<GameObject>();
            try
            {
                Transform row = __result.transform;
                var old = new List<Transform>();
                foreach (Transform child in row) old.Add(child);
                made.Add(Half(__0, row, "SpectatePlus left", "SPECTATE+", 0f, Plugin.Toggle).gameObject);
                var right = Half(__0, row, "SpectatePlus right", Title, 0.5f, () =>
                {
                    Plugin.ShowBody.Value = !Plugin.ShowBody.Value;
                    Refresh();
                });
                made.Add(right.gameObject);
                var label = right.GetComponentInChildren<TMP_Text>(true);
                if (label != null) _labels.Add(label);
                // the entry itself stays as an empty row holding the two
                foreach (var child in old) child.gameObject.SetActive(false);
                foreach (var g in __result.GetComponents<Graphic>()) g.enabled = false;
                foreach (var g in __result.GetComponents<Selectable>()) g.enabled = false;
                __result.enabled = false;
            }
            catch (Exception e)
            {
                foreach (var go in made) UnityEngine.Object.Destroy(go);
                Plugin.Log.LogError("The wrist entry could not be split: " + e);
            }
        }

        private static ReactiveButton Half(object screen, Transform row, string name, string text, float from, UnityAction press)
        {
            var b = (ReactiveButton)_copy.Invoke(null, new object[] { screen, row, name, text, press });
            var layout = b.GetComponent<LayoutElement>() ?? b.gameObject.AddComponent<LayoutElement>();
            layout.ignoreLayout = true;
            var rt = (RectTransform)b.transform;
            rt.anchorMin = new Vector2(from, 0f);
            rt.anchorMax = new Vector2(from + 0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            // the same gap as between the rows
            rt.offsetMin = new Vector2(from > 0f ? 2f : 0f, 0f);
            rt.offsetMax = new Vector2(from > 0f ? 0f : -2f, 0f);
            return b;
        }

        private static string Title { get { return Plugin.ShowBody.Value ? "Hide body" : "Show body"; } }

        private static void Refresh()
        {
            _labels.RemoveAll(l => l == null);
            foreach (var l in _labels) l.text = Title;
        }
    }
}
