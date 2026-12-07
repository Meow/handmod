using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace HandMod
{
    /// <summary>
    /// Trades the draw order of the two arms, and of everything attached to them, on characters
    /// whose dominant arm should be the far one.
    ///
    /// Nothing but sorting changes, and only while a frame is being rendered: the orders are
    /// shifted right before the cameras draw and put back right after. Game code and other mods
    /// therefore always read the stock values, and slot 0 stays limb 5 for every rule of the game.
    /// </summary>
    internal static class ArmSwapper
    {
        private const float ScanInterval = 0.5f;
        private const int MaxErrors = 5;
        private const int Segments = HandLogic.ArmSegments;
        private const int Arms = Segments * 2;

        private sealed class Entry
        {
            public Body Body;
            // 0..2 front arm, 3..5 back arm.
            public readonly Transform[] Limbs = new Transform[Arms];
            public readonly SpriteRenderer[] Sprites = new SpriteRenderer[Arms];
            // One arm limb is parented under another, so a limb's children include other limbs.
            public bool Nested;
            // Hand slots that do not sit under their limb's transform.
            public List<KeyValuePair<Transform, int>> LooseSlots;

            // A limb can be destroyed between two scans.
            public bool Alive()
            {
                for (int i = 0; i < Arms; i++)
                {
                    if (Limbs[i] == null)
                        return false;
                }

                return true;
            }
        }

        private struct Saved
        {
            public Renderer Renderer;
            public int Order, ShiftedOrder, Layer, ShiftedLayer;
        }

        private static readonly List<Entry> Bodies = new List<Entry>();
        private static readonly List<Saved> Shifted = new List<Saved>();
        private static readonly List<Renderer> Scratch = new List<Renderer>();
        private static readonly HashSet<int> Dumped = new HashSet<int>();
        private static readonly bool[] PairOk = new bool[Segments];
        private static readonly int[] FrontOrder = new int[Segments], BackOrder = new int[Segments];
        private static readonly int[] FrontLayer = new int[Segments], BackLayer = new int[Segments];

        private static float _nextScan;
        private static bool _applied;
        private static bool _broken;
        private static int _errors;

        internal static void Install()
        {
            // Built-in render pipeline. These never fire under a scriptable pipeline.
            Camera.onPreCull += _ => OnBeforeRender();
            Camera.onPostRender += _ => Restore();

            try
            {
                HookRenderPipeline();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"No scriptable render pipeline events ({e.GetType().Name}); using camera events only.");
            }
        }

        // Apart, so a Unity without these events only fails here.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void HookRenderPipeline()
        {
            RenderPipelineManager.beginContextRendering += (context, cameras) => OnBeforeRender();
            RenderPipelineManager.endContextRendering += (context, cameras) => Restore();
        }

        private static void OnBeforeRender()
        {
            if (!Plugin.SwapInLateUpdate.Value)
                Apply();
        }

        /// <summary>Fallback timing, see the SwapInLateUpdate setting.</summary>
        internal static void LateTick()
        {
            if (Plugin.SwapInLateUpdate.Value)
                Apply();
        }

        internal static void EndOfFrame()
        {
            if (Plugin.SwapInLateUpdate.Value)
                Restore();
        }

        private static void Apply()
        {
            if (_broken)
                return;
            if (_applied)
                Restore();
            if (!Plugin.FixHeldHand.Value)
                return;

            try
            {
                if (Time.unscaledTime >= _nextScan)
                    Scan();

                _applied = true;
                for (int i = 0; i < Bodies.Count; i++)
                {
                    Entry entry = Bodies[i];
                    Body body = entry.Body;
                    if (body == null || !body.gameObject.activeInHierarchy || !entry.Alive())
                        continue;
                    if (HandLogic.ShouldSwapArms(body.isRight, Handedness.IsLeftHanded(body)))
                        Swap(entry);
                }
            }
            catch (Exception e)
            {
                Restore();
                _broken = ++_errors >= MaxErrors;
                Plugin.Log.LogError($"Held hand fix failed{(_broken ? " and is now off" : "")}: {e}");
            }
        }

        private static void Restore()
        {
            for (int i = 0; i < Shifted.Count; i++)
            {
                Saved saved = Shifted[i];
                Renderer renderer = saved.Renderer;
                if (renderer == null)
                    continue;
                // Someone wrote a new value meanwhile: theirs stands.
                if (renderer.sortingOrder == saved.ShiftedOrder)
                    renderer.sortingOrder = saved.Order;
                if (saved.Layer != saved.ShiftedLayer && renderer.sortingLayerID == saved.ShiftedLayer)
                    renderer.sortingLayerID = saved.Layer;
            }

            Shifted.Clear();
            _applied = false;
        }

        private static void Scan()
        {
            _nextScan = Time.unscaledTime + ScanInterval;
            Bodies.Clear();

            foreach (Body body in Object.FindObjectsOfType<Body>())
            {
                Limb[] limbs = body.limbs;
                if (limbs == null || limbs.Length < HandLogic.MinLimbs)
                    continue;

                var entry = new Entry { Body = body };
                bool complete = true;
                for (int i = 0; i < Arms; i++)
                {
                    Limb limb = limbs[HandLogic.FrontArmStart + i];
                    if (limb == null)
                    {
                        complete = false;
                        break;
                    }

                    entry.Limbs[i] = limb.transform;
                    entry.Sprites[i] = limb.GetComponent<SpriteRenderer>();
                }

                if (!complete)
                    continue;

                for (int i = 0; i < Arms && !entry.Nested; i++)
                {
                    for (int j = 0; j < Arms; j++)
                    {
                        if (i != j && entry.Limbs[j].IsChildOf(entry.Limbs[i]))
                        {
                            entry.Nested = true;
                            break;
                        }
                    }
                }

                InventorySlot[] slots = body.slots;
                if (slots != null)
                {
                    foreach (InventorySlot slot in slots)
                    {
                        if (slot == null || slot.limb == null)
                            continue;
                        int arm = Array.IndexOf(limbs, slot.limb) - HandLogic.FrontArmStart;
                        if (arm < 0 || arm >= Arms || slot.transform.IsChildOf(entry.Limbs[arm]))
                            continue;
                        if (entry.LooseSlots == null)
                            entry.LooseSlots = new List<KeyValuePair<Transform, int>>();
                        entry.LooseSlots.Add(new KeyValuePair<Transform, int>(slot.transform, arm));
                    }
                }

                Bodies.Add(entry);

                if (Plugin.DumpRenderers.Value && Dumped.Add(body.GetInstanceID()))
                    Dump(entry);
            }
        }

        private static void Swap(Entry entry)
        {
            // Every pair is read before anything moves: with nested limbs, shifting a parent
            // also reaches the renderer its child is measured by.
            for (int i = 0; i < Segments; i++)
            {
                SpriteRenderer front = entry.Sprites[i], back = entry.Sprites[i + Segments];
                PairOk[i] = front != null && back != null;
                if (!PairOk[i])
                    continue;
                FrontOrder[i] = front.sortingOrder;
                BackOrder[i] = back.sortingOrder;
                FrontLayer[i] = front.sortingLayerID;
                BackLayer[i] = back.sortingLayerID;
                PairOk[i] = FrontOrder[i] != BackOrder[i] || FrontLayer[i] != BackLayer[i];
            }

            for (int arm = 0; arm < Arms; arm++)
                ShiftArm(entry, arm, entry.Limbs[arm], entry.Nested);

            if (entry.LooseSlots != null)
            {
                foreach (KeyValuePair<Transform, int> slot in entry.LooseSlots)
                {
                    if (slot.Key != null)
                        ShiftArm(entry, slot.Value, slot.Key, false);
                }
            }
        }

        /// <summary>Moves everything under root to where the opposite arm's segment is drawn.</summary>
        private static void ShiftArm(Entry entry, int arm, Transform root, bool skipOtherLimbs)
        {
            int pair = arm % Segments;
            if (!PairOk[pair])
                return;

            bool front = arm < Segments;
            int delta = front ? BackOrder[pair] - FrontOrder[pair] : FrontOrder[pair] - BackOrder[pair];
            int fromLayer = front ? FrontLayer[pair] : BackLayer[pair];
            int toLayer = front ? BackLayer[pair] : FrontLayer[pair];

            root.GetComponentsInChildren(true, Scratch);
            for (int i = 0; i < Scratch.Count; i++)
            {
                Renderer renderer = Scratch[i];
                if (skipOtherLimbs && UnderOtherArmLimb(entry, arm, renderer.transform))
                    continue;

                int order = renderer.sortingOrder;
                int layer = renderer.sortingLayerID;
                int shiftedOrder = HandLogic.ClampSortingOrder(order + delta);
                int shiftedLayer = layer == fromLayer ? toLayer : layer;
                if (shiftedOrder == order && shiftedLayer == layer)
                    continue;

                renderer.sortingOrder = shiftedOrder;
                if (shiftedLayer != layer)
                    renderer.sortingLayerID = shiftedLayer;
                Shifted.Add(new Saved
                {
                    Renderer = renderer,
                    Order = order,
                    ShiftedOrder = shiftedOrder,
                    Layer = layer,
                    ShiftedLayer = shiftedLayer,
                });
            }

            Scratch.Clear();
        }

        private static bool UnderOtherArmLimb(Entry entry, int arm, Transform transform)
        {
            Transform own = entry.Limbs[arm];
            for (int j = 0; j < Arms; j++)
            {
                if (j == arm)
                    continue;
                Transform other = entry.Limbs[j];
                if (other.IsChildOf(own) && transform.IsChildOf(other))
                    return true;
            }

            return false;
        }

        private static void Dump(Entry entry)
        {
            var text = new StringBuilder();
            Body body = entry.Body;
            text.Append("Arm renderers of ").Append(body.name)
                .Append(" isRight=").Append(body.isRight)
                .Append(" leftHanded=").Append(Handedness.IsLeftHanded(body))
                .Append(" nestedLimbs=").Append(entry.Nested).AppendLine();

            for (int arm = 0; arm < Arms; arm++)
            {
                Transform limb = entry.Limbs[arm];
                text.Append("  limb ").Append(HandLogic.FrontArmStart + arm).Append(' ').Append(limb.name)
                    .Append(" parent=").Append(limb.parent != null ? limb.parent.name : "-").AppendLine();
                limb.GetComponentsInChildren(true, Scratch);
                foreach (Renderer renderer in Scratch)
                {
                    text.Append("    ").Append(renderer.GetType().Name).Append(' ').Append(PathBelow(renderer.transform, limb))
                        .Append(" layer=").Append(renderer.sortingLayerName)
                        .Append(" order=").Append(renderer.sortingOrder)
                        .Append(renderer.enabled && renderer.gameObject.activeInHierarchy ? "" : " (hidden)").AppendLine();
                }

                Scratch.Clear();
            }

            if (body.slots != null)
            {
                foreach (InventorySlot slot in body.slots)
                {
                    if (slot == null)
                        continue;
                    text.Append("  slot ").Append(slot.slot).Append(" isHand=").Append(slot.isHand)
                        .Append(" spriteSortOrder=").Append(slot.spriteSortOrder)
                        .Append(" limb=").Append(slot.limb != null ? slot.limb.name : "-")
                        .Append(" parent=").Append(slot.transform.parent != null ? slot.transform.parent.name : "-").AppendLine();
                }
            }

            Plugin.Log.LogInfo(text.ToString());
        }

        private static string PathBelow(Transform transform, Transform root)
        {
            string path = transform.name;
            for (Transform t = transform; t != root && t.parent != null && t.parent != root; t = t.parent)
                path = t.parent.name + "/" + path;
            return path;
        }
    }
}
