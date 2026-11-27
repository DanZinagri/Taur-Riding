using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace TaurRiding
{
    // The rider is drawn by the mount. While a pawn carries a rider its render tree gets one extra node, a child of
    // its Body node, so the seat offset is in body space and scales with the mount's body (Big and Small included).
    // When the mount draws that node, the rider's whole render tree is drawn at that point, squeezed into a narrow
    // band of the mount's layers so it can sit between the mount's own parts (behind a centaur's torso, in front of
    // the horse body, and so on). The rider's own draw is skipped. This is the technique Giddy-Up uses for animals.
    public class DynamicPawnRenderNodeSetup_Rider : DynamicPawnRenderNodeSetup
    {
        public override bool HumanlikeOnly => true;

        public override IEnumerable<(PawnRenderNode node, PawnRenderNode parent)> GetDynamicNodes(Pawn pawn, PawnRenderTree tree)
        {
            if (Riding.IsMount(pawn) && tree.TryGetNodeByTag(PawnRenderNodeTagDefOf.Body, out PawnRenderNode body) && body != null)
            {
                PawnRenderNodeProperties props = new PawnRenderNodeProperties
                {
                    debugLabel = "Rider",
                    useGraphic = false,
                    workerClass = typeof(PawnRenderNodeWorker_Rider),
                    nodeClass = typeof(PawnRenderNode_Rider)
                };
                yield return (new PawnRenderNode_Rider(pawn, props, tree), body);
            }
        }
    }

    public class PawnRenderNode_Rider : PawnRenderNode
    {
        public PawnRenderNode_Rider(Pawn pawn, PawnRenderNodeProperties props, PawnRenderTree tree) : base(pawn, props, tree)
        {
        }

        public override GraphicMeshSet MeshSetFor(Pawn pawn)
        {
            return null;
        }
    }

    public class PawnRenderNodeWorker_Rider : PawnRenderNodeWorker
    {
        private static SeatProfile Seat(Pawn mount)
        {
            return Mounts.SeatFor(Mounts.SeatRace(mount.def));
        }

        public override bool CanDrawNow(PawnRenderNode node, PawnDrawParms parms)
        {
            return Riding.IsMount(parms.pawn);
        }

        public override void AppendDrawRequests(PawnRenderNode node, PawnDrawParms parms, List<PawnGraphicDrawRequest> requests)
        {
            // No mesh or material: the request only exists so PostDraw runs with this node's matrix.
            requests.Add(new PawnGraphicDrawRequest(node, null, null));
        }

        public override Vector3 OffsetFor(PawnRenderNode node, PawnDrawParms parms, out Vector3 pivot)
        {
            pivot = Vector3.zero;
            return Seat(parms.pawn).Offset(parms.facing) + node.DebugOffset;
        }

        public override float LayerFor(PawnRenderNode node, PawnDrawParms parms)
        {
            return Seat(parms.pawn).Stored(parms.facing).layer + node.debugLayerOffset;
        }

        public override void PostDraw(PawnRenderNode node, PawnDrawParms parms, Mesh mesh, Matrix4x4 matrix)
        {
            base.PostDraw(node, parms, mesh, matrix);
            if (!node.DebugEnabled || !Riding.TryGetByMount(parms.pawn, out RideLink link))
            {
                return;
            }
            SeatData seat = Seat(parms.pawn).Stored(parms.facing);
            // x and z from this node; altitude from the mount's root, since the rider's own layers are mapped into
            // the mount's layer space by RiderLayerCompression.
            Vector3 seatPos = matrix.MultiplyPoint3x4(Vector3.zero);
            seatPos.y = parms.matrix.MultiplyPoint3x4(Vector3.zero).y;
            Vector3 mountPos = parms.pawn.DrawPos;
            link.seatOffset = new Vector3(seatPos.x - mountPos.x, 0f, seatPos.z - mountPos.z);
            using (RiderLayerCompression.Push(link.rider, seat.layer, seat.band))
            {
                link.rider.Drawer.renderer.RenderPawnAt(seatPos, parms.facing);
            }
        }
    }

    // While the mount draws its rider, every layer of the rider's tree (body -10 up to overhead 90) is mapped into
    // [layer, layer + band] of the mount's layer space.
    public static class RiderLayerCompression
    {
        private const float MinSourceLayer = -10f;
        private const float MaxSourceLayer = 90f;

        private sealed class Context
        {
            public Pawn rider;
            public float layer;
            public float band;
        }

        private readonly struct Scope : IDisposable
        {
            private readonly Context previous;

            public Scope(Context previous)
            {
                this.previous = previous;
            }

            public void Dispose()
            {
                current = previous;
            }
        }

        [ThreadStatic]
        private static Context current;

        public static IDisposable Push(Pawn rider, float layer, float band)
        {
            Context previous = current;
            current = new Context { rider = rider, layer = layer, band = Mathf.Max(0f, band) };
            return new Scope(previous);
        }

        public static bool IsActiveFor(Pawn pawn)
        {
            return current != null && current.rider == pawn;
        }

        public static float Compress(float sourceLayer)
        {
            float t = Mathf.InverseLerp(MinSourceLayer, MaxSourceLayer, Mathf.Clamp(sourceLayer, MinSourceLayer, MaxSourceLayer));
            return PawnRenderUtility.AltitudeForLayer(current.layer + t * current.band);
        }
    }

    [HarmonyPatch(typeof(PawnRenderNodeWorker), nameof(PawnRenderNodeWorker.AltitudeFor))]
    public static class Patch_AltitudeFor
    {
        public static bool Prefix(PawnRenderNodeWorker __instance, PawnRenderNode node, PawnDrawParms parms, ref float __result)
        {
            if (Riding.Count == 0 || !RiderLayerCompression.IsActiveFor(parms.pawn))
            {
                return true;
            }
            // Same as vanilla up to the final conversion.
            float layer = __instance.LayerFor(node, parms);
            foreach (PawnRenderSubWorker subWorker in node.Props.SubWorkers)
            {
                subWorker.TransformLayer(node, parms, ref layer);
            }
            __result = RiderLayerCompression.Compress(layer);
            return false;
        }
    }

    // The rider is only drawn through its mount.
    [HarmonyPatch(typeof(PawnRenderer), nameof(PawnRenderer.DynamicDrawPhaseAt))]
    public static class Patch_DynamicDrawPhaseAt
    {
        private static readonly AccessTools.FieldRef<PawnRenderer, Pawn> PawnField = AccessTools.FieldRefAccess<PawnRenderer, Pawn>("pawn");

        public static bool Prefix(PawnRenderer __instance, DrawPhase phase)
        {
            if (Riding.Count == 0 || phase == DrawPhase.EnsureInitialized)
            {
                return true;
            }
            return !Riding.IsRider(PawnField(__instance));
        }
    }

    // Humanlikes are drawn from a pre-baked atlas when zoomed out, which skips render nodes (so the mount would lose
    // its rider) and ignores altitudes (so the rider would lose its squeeze). Both draw live while riding.
    [HarmonyPatch(typeof(PawnRenderer), "ParallelGetPreRenderResults")]
    public static class Patch_ParallelGetPreRenderResults
    {
        private static readonly AccessTools.FieldRef<PawnRenderer, Pawn> PawnField = AccessTools.FieldRefAccess<PawnRenderer, Pawn>("pawn");

        public static void Prefix(PawnRenderer __instance, ref bool disableCache)
        {
            if (Riding.Count == 0 || disableCache)
            {
                return;
            }
            Pawn pawn = PawnField(__instance);
            if (Riding.IsMount(pawn) || RiderLayerCompression.IsActiveFor(pawn))
            {
                disableCache = true;
            }
        }
    }

    // A seated rider casts no shadow of its own; it would float under the seat.
    [HarmonyPatch(typeof(PawnRenderer), "DrawShadowInternal")]
    public static class Patch_DrawShadowInternal
    {
        private static readonly AccessTools.FieldRef<PawnRenderer, Pawn> PawnField = AccessTools.FieldRefAccess<PawnRenderer, Pawn>("pawn");

        public static bool Prefix(PawnRenderer __instance)
        {
            return Riding.Count == 0 || !RiderLayerCompression.IsActiveFor(PawnField(__instance));
        }
    }

    // Labels, selection brackets, health bars and shots use DrawPos: put the rider's on the seat.
    [HarmonyPatch(typeof(Pawn_DrawTracker), nameof(Pawn_DrawTracker.DrawPos), MethodType.Getter)]
    public static class Patch_DrawPos
    {
        private static readonly AccessTools.FieldRef<Pawn_DrawTracker, Pawn> PawnField = AccessTools.FieldRefAccess<Pawn_DrawTracker, Pawn>("pawn");

        public static void Postfix(Pawn_DrawTracker __instance, ref Vector3 __result)
        {
            if (Riding.Count == 0 || !Riding.TryGetByRider(PawnField(__instance), out RideLink link) || !link.mount.Spawned)
            {
                return;
            }
            Vector3 mountPos = link.mount.DrawPos;
            __result = new Vector3(mountPos.x + link.seatOffset.x, __result.y, mountPos.z + link.seatOffset.z);
        }
    }
}
