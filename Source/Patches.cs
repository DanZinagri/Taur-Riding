using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace TaurRiding
{
    // Every way a rider can start walking (orders, needs, fleeing, mental breaks) goes through StartPath, so getting
    // off here covers them all without a list of allowed jobs.
    // Melee is the exception: a rider told to attack (or auto-attacking while drafted) stays in the saddle and waits
    // for the mount to bring the target into reach. The melee toil (Toils_Combat.FollowAndMeleeAttack) only swings
    // once pather.Destination equals the target and otherwise calls StartPath again every tick, so the skipped call
    // still records the target as the destination; the pather stays stopped, the next tick sees the destination
    // match and either swings (target adjacent) or calls StartPath again, which lands back here.
    [HarmonyPatch(typeof(Pawn_PathFollower), nameof(Pawn_PathFollower.StartPath))]
    public static class Patch_StartPath
    {
        private static readonly AccessTools.FieldRef<Pawn_PathFollower, LocalTargetInfo> DestinationField =
            AccessTools.FieldRefAccess<Pawn_PathFollower, LocalTargetInfo>("destination");

        public static bool Prefix(Pawn_PathFollower __instance, Pawn ___pawn, LocalTargetInfo dest)
        {
            if (Riding.Count == 0 || !Riding.IsRider(___pawn))
            {
                return true;
            }
            if (TaurRidingMod.settings.meleeFromSaddle && ___pawn.CurJobDef == JobDefOf.AttackMelee && !__instance.Moving)
            {
                DestinationField(__instance) = dest;
                return false;
            }
            Riding.Dismount(___pawn, endRideJob: false);
            return true;
        }
    }

    // The mount stepped into a new cell: the rider's cell follows, so it is targeted, shoots and is hit from there.
    [HarmonyPatch(typeof(Pawn_PathFollower), "TryEnterNextPathCell")]
    public static class Patch_TryEnterNextPathCell
    {
        public static void Postfix(Pawn ___pawn)
        {
            if (Riding.Count != 0 && Riding.TryGetByMount(___pawn, out RideLink link))
            {
                Riding.SyncPosition(link.rider, link.mount);
            }
        }
    }

    // Leaving the map, dying, entering a shuttle or a cryptosleep casket: whichever of the pair goes, they part.
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.DeSpawn))]
    public static class Patch_DeSpawn
    {
        public static void Prefix(Pawn __instance)
        {
            if (Riding.Count != 0)
            {
                Riding.Dismount(__instance);
            }
        }
    }

    [HarmonyPatch(typeof(Pawn_HealthTracker), "MakeDowned")]
    public static class Patch_MakeDowned
    {
        public static void Postfix(Pawn ___pawn)
        {
            if (Riding.Count != 0)
            {
                Riding.Dismount(___pawn);
            }
        }
    }

    // A rider shares its mount's cell and never blocks anyone's path.
    [HarmonyPatch(typeof(PawnUtility), nameof(PawnUtility.PawnBlockedBy))]
    public static class Patch_PawnBlockedBy
    {
        public static void Postfix(Pawn other, ref bool __result)
        {
            if (__result && Riding.Count != 0 && Riding.IsRider(other))
            {
                __result = false;
            }
        }
    }

    // Drafted pawns step off a cell they share with another drafted pawn of their faction. A seated rider never
    // moves, and a mount ignores its own rider when deciding.
    [HarmonyPatch(typeof(JobGiver_MoveToStandable), "TryGiveJob")]
    public static class Patch_MoveToStandable
    {
        public static bool Prefix(Pawn pawn, ref Job __result)
        {
            if (Riding.Count == 0)
            {
                return true;
            }
            if (Riding.IsRider(pawn))
            {
                __result = null;
                return false;
            }
            if (!Riding.TryGetByMount(pawn, out RideLink link) || !pawn.Drafted || pawn.pather.Moving || !pawn.Position.Standable(pawn.Map))
            {
                return true;
            }
            foreach (Thing thing in pawn.Position.GetThingList(pawn.Map))
            {
                if (thing is Pawn other && other != pawn && other != link.rider && other.Faction == pawn.Faction && other.Drafted && !other.pather.MovingNow)
                {
                    return true;
                }
            }
            __result = null;
            return false;
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.GetGizmos))]
    public static class Patch_GetGizmos
    {
        public static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> gizmos, Pawn __instance)
        {
            foreach (Gizmo gizmo in gizmos)
            {
                yield return gizmo;
            }
            if (Riding.Count == 0 || __instance.Faction != Faction.OfPlayer)
            {
                yield break;
            }
            bool isRider = Riding.TryGetByRider(__instance, out RideLink link);
            if (!isRider && !Riding.TryGetByMount(__instance, out link))
            {
                yield break;
            }
            yield return new Command_Action
            {
                defaultLabel = isRider ? "TaurRiding_Dismount".Translate() : "TaurRiding_DropRider".Translate(link.rider.LabelShort, link.rider),
                defaultDesc = isRider ? "TaurRiding_DismountDesc".Translate(link.mount.LabelShort, link.mount) : "TaurRiding_DropRiderDesc".Translate(link.rider.LabelShort, link.rider),
                icon = Icons.Dismount,
                action = () => Riding.Dismount(__instance)
            };
            if (!isRider && (Prefs.DevMode || TaurRidingMod.settings.showSeatEditor))
            {
                yield return new Command_Action
                {
                    defaultLabel = "TaurRiding_EditSeat".Translate(),
                    defaultDesc = "TaurRiding_EditSeatDesc".Translate(),
                    icon = Icons.EditSeat,
                    action = () => Find.WindowStack.Add(new Dialog_SeatEditor(__instance))
                };
            }
        }
    }

    [StaticConstructorOnStartup]
    public static class Icons
    {
        public static readonly Texture2D Dismount = ContentFinder<Texture2D>.Get("UI/Commands/DropCarriedPawn", false) ?? BaseContent.BadTex;
        public static readonly Texture2D EditSeat = ContentFinder<Texture2D>.Get("UI/Buttons/DevRoot/ToggleTweak", false) ?? BaseContent.BadTex;
    }
}
