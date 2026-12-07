using System.Collections.Generic;

namespace HandMod
{
    public enum DominantHand
    {
        Right,
        Left,
    }

    /// <summary>The rules of the mod, free of Unity so they can be tested on their own.</summary>
    public static class HandLogic
    {
        // Body.limbs: 3..5 is the arm drawn in front of the torso (upper arm, forearm, hand),
        // 6..8 the arm drawn behind it. Inventory slot 0 hangs off limb 5, slot 1 off limb 8.
        public const int FrontArmStart = 3;
        public const int BackArmStart = 6;
        public const int ArmSegments = 3;
        public const int MinLimbs = 9;

        /// <summary>
        /// The game always draws the front arm nearest the camera. Facing right that is the
        /// character's right arm, facing left it is their left. The front arm carries the main
        /// hand slot, so it has to trade places with the back arm whenever it is not the
        /// dominant arm's turn to be near.
        /// </summary>
        public static bool ShouldSwapArms(bool facingRight, bool leftHanded) => facingRight == leftHanded;

        /// <summary>
        /// X scale sign of the minigame hand. Stock draws slot 0 as a right hand (+1) and
        /// slot 1 mirrored (-1); a left-handed character is the other way round.
        /// </summary>
        public static float MinigameHandSign(int handSlot, bool leftHanded) => (handSlot == 0) != leftHanded ? 1f : -1f;

        public static int ClampSortingOrder(int order) => order < short.MinValue ? short.MinValue : order > short.MaxValue ? short.MaxValue : order;
    }

    /// <summary>Handedness of the other players in a multiplayer session, by player id.</summary>
    public sealed class HandTable
    {
        private readonly Dictionary<ushort, bool> _left = new Dictionary<ushort, bool>();

        public int Count => _left.Count;

        public IEnumerable<KeyValuePair<ushort, bool>> Entries => _left;

        public bool IsLeftHanded(ushort playerId) => _left.TryGetValue(playerId, out bool left) && left;

        /// <summary>True when the player was unknown or their hand changed.</summary>
        public bool Set(ushort playerId, bool leftHanded)
        {
            if (_left.TryGetValue(playerId, out bool known) && known == leftHanded)
                return false;
            _left[playerId] = leftHanded;
            return true;
        }

        public void Remove(ushort playerId) => _left.Remove(playerId);

        public void Clear() => _left.Clear();
    }
}
