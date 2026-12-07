using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using LiteNetLib;
using LiteNetLib.Utils;
using Together;
using UnityEngine;

namespace HandMod
{
    /// <summary>
    /// Shares each player's dominant hand over Casualties: Together's custom messages.
    ///
    /// Every client tells the host its own hand; the host answers with everyone's and passes
    /// changes on. Machines without this mod drop both messages unread, so they are unaffected
    /// and simply keep the stock look. The host needs the mod for hands to travel at all.
    ///
    /// Without Together installed its types cannot load, so this class must never be touched then:
    /// it is reached only through the delegates Plugin.InstallTogether hands out, and it keeps no
    /// Together or LiteNetLib type in a field.
    /// </summary>
    internal static class TogetherBridge
    {
        private const string SetMessage = "handmod.set";
        private const string StateMessage = "handmod.state";
        private const byte ProtocolVersion = 1;
        private const float FirstResend = 3f;
        private const float MaxResend = 30f;

        private static readonly HandTable Table = new HandTable();

        private static bool _wasRunning;
        private static int _announcedAs;
        private static bool _announcedLeft;
        private static float _nextAnnounce;
        private static float _resendDelay;
        private static bool _sendFailureLogged;

        private static FieldInfo _remoteHandPlayer;
        private static FieldInfo _remoteHandTransform;

        internal static void Install(Harmony harmony)
        {
            Multiplayer.RegisterCustomServerReceiver(SetMessage, OnServerSet);
            Multiplayer.RegisterCustomClientReceiver(StateMessage, OnClientState);
            ScavPlayer.OnPlayerLeft += OnPlayerLeft;

            try
            {
                PatchRemoteMinigameHands(harmony);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Other players' minigame hands will not be mirrored: {e.Message}");
            }
        }

        /// <summary>False for a body that belongs to no player, or outside a session.</summary>
        internal static bool TryResolve(Body body, out bool leftHanded)
        {
            leftHanded = false;
            if (!Net.IsRunning || !ScavPlayer.BodyToPlayerDict.TryGetValue(body, out ScavPlayer player) || player == null)
                return false;

            leftHanded = player.IsLocal ? Handedness.LocalLeft : Table.IsLeftHanded(player.playerId);
            return true;
        }

        internal static void Tick()
        {
            if (!Net.IsRunning)
            {
                if (_wasRunning)
                    Table.Clear();
                _wasRunning = false;
                _announcedAs = 0;
                return;
            }

            _wasRunning = true;

            // A dedicated server has no player of its own and only relays.
            ScavPlayer local = ScavPlayer.LocalPlayer;
            if (local == null)
                return;

            bool left = Handedness.LocalLeft;
            int id = local.GetInstanceID();
            bool fresh = id != _announcedAs || left != _announcedLeft;
            if (!fresh && Time.unscaledTime < _nextAnnounce)
                return;

            // Sent again now and then, backing off: the first one can be early for the host,
            // and a new host after a host transfer has to hear it too.
            _resendDelay = fresh ? FirstResend : Mathf.Min(_resendDelay * 2f, MaxResend);
            _nextAnnounce = Time.unscaledTime + _resendDelay;
            _announcedAs = id;
            _announcedLeft = left;

            try
            {
                NetDataWriter writer = Multiplayer.CreateNamedWriter(SetMessage);
                writer.Put(ProtocolVersion);
                writer.Put(left);
                Net.Client_Send(DeliveryMethod.ReliableOrdered, writer);
            }
            catch (Exception e)
            {
                // Most likely the connection is not up yet. The resend covers it.
                if (!_sendFailureLogged)
                    Plugin.Log.LogWarning($"Could not send dominant hand yet, will retry: {e.Message}");
                _sendFailureLogged = true;
            }
        }

        // Host: a player announced their hand.
        private static void OnServerSet(ScavPlayer player, NetDataReader reader)
        {
            if (player == null || reader.AvailableBytes < 2 || reader.GetByte() != ProtocolVersion)
                return;

            bool left = reader.GetBool();
            ushort id = player.playerId;
            bool changed = Table.Set(id, left);

            // The sender always gets the whole table back. That is how a newcomer learns the others.
            Net.Server_SendTo(DeliveryMethod.ReliableOrdered, WriteState(Table.Entries, Table.Count), player);

            if (!changed)
                return;

            var others = new List<knetid>();
            foreach (ScavPlayer other in ScavPlayer.AllPlayers)
            {
                if (other != null && other != player)
                    others.Add(other.playerId);
            }

            if (others.Count == 0)
                return;

            var one = new[] { new KeyValuePair<ushort, bool>(id, left) };
            Net.Server_SendToClients(DeliveryMethod.ReliableOrdered, WriteState(one, one.Length), others);
        }

        private static NetDataWriter WriteState(IEnumerable<KeyValuePair<ushort, bool>> entries, int count)
        {
            NetDataWriter writer = Multiplayer.CreateNamedWriter(StateMessage);
            writer.Put(ProtocolVersion);
            writer.Put((ushort)count);
            foreach (KeyValuePair<ushort, bool> entry in entries)
            {
                writer.Put(entry.Key);
                writer.Put(entry.Value);
            }

            return writer;
        }

        // Everyone: the host says which hand some players use.
        private static void OnClientState(NetDataReader reader)
        {
            if (reader.AvailableBytes < 3 || reader.GetByte() != ProtocolVersion)
                return;

            int count = reader.GetUShort();
            for (int i = 0; i < count && reader.AvailableBytes >= 3; i++)
            {
                ushort id = reader.GetUShort();
                Table.Set(id, reader.GetBool());
            }
        }

        // Ids are handed out again, and the next owner may not have the mod.
        private static void OnPlayerLeft(ScavPlayer player)
        {
            if (player != null)
                Table.Remove(player.playerId);
        }

        /// <summary>
        /// Together draws the hands of other players inside a shared minigame itself, with the
        /// stock rule (slot 0 as is, slot 1 mirrored), every frame.
        /// </summary>
        private static void PatchRemoteMinigameHands(Harmony harmony)
        {
            Type hand = AccessTools.Inner(typeof(MinigameMPManager), "MinigameRemotePeerHand");
            MethodInfo update = hand != null ? AccessTools.Method(hand, "Update") : null;
            _remoteHandPlayer = hand != null ? AccessTools.Field(hand, "plr") : null;
            _remoteHandTransform = hand != null ? AccessTools.Field(hand, "handTransform") : null;
            if (update == null || _remoteHandPlayer == null || _remoteHandTransform == null)
                throw new MissingMemberException("MinigameMPManager.MinigameRemotePeerHand has changed");

            harmony.Patch(update, postfix: new HarmonyMethod(typeof(TogetherBridge), nameof(AfterRemoteHandUpdate)));
        }

        private static void AfterRemoteHandUpdate(MonoBehaviour __instance)
        {
            if (!Plugin.MirrorMinigames.Value || __instance == null)
                return;

            var player = _remoteHandPlayer.GetValue(__instance) as ScavPlayer;
            var hand = _remoteHandTransform.GetValue(__instance) as RectTransform;
            if (player == null || hand == null)
                return;

            bool left = player.IsLocal ? Handedness.LocalLeft : Table.IsLeftHanded(player.playerId);
            if (!left)
                return;

            Vector3 scale = hand.localScale;
            scale.x = -scale.x;
            hand.localScale = scale;
        }
    }
}
