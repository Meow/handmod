using System;
using System.Collections;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace HandMod
{
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency(TogetherGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "handmod.dominanthand";
        public const string Name = "HandMod";
        public const string Version = "1.0.0";
        public const string TogetherGuid = "CasualtiesMP";

        internal static ManualLogSource Log;
        internal static ConfigEntry<DominantHand> Hand;
        internal static ConfigEntry<KeyboardShortcut> ToggleKey;
        internal static ConfigEntry<bool> FixHeldHand;
        internal static ConfigEntry<bool> MirrorMinigames;
        internal static ConfigEntry<bool> SwapInLateUpdate;
        internal static ConfigEntry<bool> DumpRenderers;

        // Set only when Casualties: Together is installed and its bridge came up.
        private static Action _togetherTick;

        private void Awake()
        {
            Log = Logger;

            Hand = Config.Bind("General", "DominantHand", DominantHand.Right,
                "The hand your character holds the main hand slot (top left) in. " +
                "In multiplayer every player picks their own, and it is shown to everyone who has this mod.");
            ToggleKey = Config.Bind("General", "ToggleKey", KeyboardShortcut.Empty,
                "Optional key to switch DominantHand while playing.");
            FixHeldHand = Config.Bind("Visuals", "FixHeldItemHand", true,
                "Draw the main hand slot in the dominant hand whichever way a character faces. " +
                "Off restores the stock look, where the main hand is always the arm nearest the camera.");
            MirrorMinigames = Config.Bind("Visuals", "MirrorMinigameHand", true,
                "Mirror the hand in medical and other minigames for left-handed characters.");
            SwapInLateUpdate = Config.Bind("Debug", "SwapInLateUpdate", false,
                "Fallback timing for FixHeldItemHand. Try it only if the fix has no visible effect.");
            DumpRenderers = Config.Bind("Debug", "DumpArmRenderers", false,
                "Log the arm renderers and sorting orders of each character once. For bug reports.");

            var harmony = new Harmony(Guid);
            Guard("minigame hand mirror", () => MinigameMirror.Install(harmony));
            Guard("arm draw order hooks", ArmSwapper.Install);

            bool together = false;
            if (Chainloader.PluginInfos.ContainsKey(TogetherGuid))
            {
#if TOGETHER
                together = Guard("Casualties: Together sync", () => InstallTogether(harmony));
#else
                Log.LogWarning("Casualties: Together is installed, but this build of HandMod was made without multiplayer sync. " +
                    "Only your own character follows your DominantHand setting.");
#endif
            }

            StartCoroutine(EndOfFrameLoop());

            Log.LogInfo($"{Name} {Version} loaded. Dominant hand: {Hand.Value}. Multiplayer sync: {(together ? "on" : "off")}.");
        }

#if TOGETHER
        // The one method that names TogetherBridge. It must not be inlined into a caller that
        // also runs without Together.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void InstallTogether(Harmony harmony)
        {
            TogetherBridge.Install(harmony);
            Handedness.PlayerResolver = TogetherBridge.TryResolve;
            _togetherTick = TogetherBridge.Tick;
        }
#endif

        private void Update()
        {
            if (ToggleKey.Value.IsDown())
            {
                Hand.Value = Hand.Value == DominantHand.Left ? DominantHand.Right : DominantHand.Left;
                Log.LogMessage($"Dominant hand: {Hand.Value}");
            }

            if (_togetherTick != null)
            {
                try
                {
                    _togetherTick();
                }
                catch (Exception e)
                {
                    _togetherTick = null;
                    Log.LogError($"Multiplayer sync stopped: {e}");
                }
            }
        }

        private void LateUpdate()
        {
            MinigameMirror.Tick();
            ArmSwapper.LateTick();
        }

        private static IEnumerator EndOfFrameLoop()
        {
            var endOfFrame = new WaitForEndOfFrame();
            while (true)
            {
                yield return endOfFrame;
                ArmSwapper.EndOfFrame();
            }
        }

        private static bool Guard(string what, Action action)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception e)
            {
                Log.LogError($"Could not set up {what}: {e}");
                return false;
            }
        }
    }

    internal delegate bool PlayerHandResolver(Body body, out bool leftHanded);

    internal static class Handedness
    {
        /// <summary>Multiplayer lookup, when there is one. False for a body that is no player's.</summary>
#if !TOGETHER
#pragma warning disable CS0649 // Assigned only by the multiplayer bridge, which this build leaves out.
#endif
        internal static PlayerHandResolver PlayerResolver;
#if !TOGETHER
#pragma warning restore CS0649
#endif

        internal static bool LocalLeft => Plugin.Hand.Value == DominantHand.Left;

        /// <summary>Anyone who is not a player with this mod is right-handed, as in the stock game.</summary>
        internal static bool IsLeftHanded(Body body)
        {
            PlayerHandResolver resolver = PlayerResolver;
            if (resolver != null && resolver(body, out bool left))
                return left;

            PlayerCamera camera = PlayerCamera.main;
            return camera != null && camera.body == body && LocalLeft;
        }
    }
}
