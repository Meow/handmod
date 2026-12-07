using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace HandMod
{
    /// <summary>
    /// The minigame hand is one sprite: drawn as is for slot 0, mirrored for slot 1. That is a
    /// right-handed character, so a left-handed one gets the opposite of whatever stock chose.
    /// </summary>
    internal static class MinigameMirror
    {
        // A flip of ours is on the hand. Stock does not always rewrite the scale, so switching
        // back to right-handed mid-minigame has to undo it.
        private static bool _flipped;
        private static bool _errorLogged;

        internal static void Install(Harmony harmony)
        {
            MethodInfo update = AccessTools.Method(typeof(MinigameBase), nameof(MinigameBase.UpdateHandSprite));
            if (update == null)
            {
                Plugin.Log.LogWarning("MinigameBase.UpdateHandSprite not found; the minigame hand is corrected once a frame instead.");
                return;
            }

            harmony.Patch(update, postfix: new HarmonyMethod(typeof(MinigameMirror), nameof(AfterUpdateHandSprite)));
        }

        private static void AfterUpdateHandSprite(MinigameBase __instance) => EnforceSafely(__instance);

        /// <summary>Catches frames where stock set the scale outside UpdateHandSprite.</summary>
        internal static void Tick()
        {
            MinigameBase game = MinigameBase.main;
            if (game != null && game.currentMinigame != null)
                EnforceSafely(game);
            else
                _flipped = false;
        }

        // Runs inside the game's own minigame update, which an exception of ours must not cut short.
        private static void EnforceSafely(MinigameBase game)
        {
            try
            {
                Enforce(game);
            }
            catch (Exception e)
            {
                if (!_errorLogged)
                    Plugin.Log.LogError($"Minigame hand mirror failed: {e}");
                _errorLogged = true;
            }
        }

        private static void Enforce(MinigameBase game)
        {
            bool left = Plugin.MirrorMinigames.Value && Handedness.LocalLeft;
            if (!left && !_flipped)
                return;

            RectTransform hand = game.handTransform;
            if (hand == null)
                return;

            Body body = game.body;
            if (body == null && PlayerCamera.main != null)
                body = PlayerCamera.main.body;
            if (body == null)
                return;

            // Sign only: other mods scale this transform too (Together shrinks it during CPR).
            Vector3 scale = hand.localScale;
            float sign = HandLogic.MinigameHandSign(body.handSlot, left);
            if (scale.x != 0f && Mathf.Sign(scale.x) != sign)
            {
                scale.x = -scale.x;
                hand.localScale = scale;
            }

            _flipped = left;
        }
    }
}
