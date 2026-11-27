using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace TaurRiding
{
    public class RideLink
    {
        public Pawn rider;
        public Pawn mount;
        // Where the rider was last drawn, relative to the mount's DrawPos. Read by the rider's DrawPos so its label,
        // selection box and shots come from the seat rather than the ground.
        public Vector3 seatOffset;
    }

    // One rider per mount. The mount keeps doing its own work; the rider sits on it, keeps its cell, and can shoot
    // when drafted. Anything that makes the rider walk gets it off first.
    public static class Riding
    {
        // Read first by every hot-path patch, so a game with nobody riding pays one field read.
        public static int Count;
        private static readonly Dictionary<Pawn, RideLink> byRider = new Dictionary<Pawn, RideLink>();
        private static readonly Dictionary<Pawn, RideLink> byMount = new Dictionary<Pawn, RideLink>();
        private static readonly List<RideLink> links = new List<RideLink>();
        private static readonly List<RideLink> scratch = new List<RideLink>();

        public static List<RideLink> Links => links;

        public static bool TryGetByRider(Pawn pawn, out RideLink link)
        {
            if (Count == 0 || pawn == null)
            {
                link = null;
                return false;
            }
            return byRider.TryGetValue(pawn, out link);
        }

        public static bool TryGetByMount(Pawn pawn, out RideLink link)
        {
            if (Count == 0 || pawn == null)
            {
                link = null;
                return false;
            }
            return byMount.TryGetValue(pawn, out link);
        }

        public static bool IsRider(Pawn pawn)
        {
            return Count != 0 && pawn != null && byRider.ContainsKey(pawn);
        }

        public static bool IsMount(Pawn pawn)
        {
            return Count != 0 && pawn != null && byMount.ContainsKey(pawn);
        }

        public static void Clear()
        {
            byRider.Clear();
            byMount.Clear();
            links.Clear();
            Count = 0;
        }

        internal static void Add(RideLink link)
        {
            byRider[link.rider] = link;
            byMount[link.mount] = link;
            links.Add(link);
            Count = links.Count;
        }

        private static void Remove(RideLink link)
        {
            byRider.Remove(link.rider);
            byMount.Remove(link.mount);
            links.Remove(link);
            Count = links.Count;
        }

        public static AcceptanceReport CanRide(Pawn rider, Pawn mount)
        {
            TaurRidingSettings settings = TaurRidingMod.settings;
            if (rider == mount || mount == null || rider?.RaceProps == null || !rider.RaceProps.Humanlike)
            {
                return false;
            }
            if (!Mounts.IsMountRace(mount.def))
            {
                return "TaurRiding_NotAMount".Translate(mount.LabelShort, mount);
            }
            if (rider.Faction == null || rider.Faction != mount.Faction)
            {
                return "TaurRiding_OtherFaction".Translate(mount.LabelShort, mount);
            }
            if (IsMount(mount))
            {
                return "TaurRiding_AlreadyRidden".Translate(mount.LabelShort, mount);
            }
            if (IsRider(mount))
            {
                return "TaurRiding_MountIsRiding".Translate(mount.LabelShort, mount);
            }
            if (IsMount(rider))
            {
                return "TaurRiding_RiderIsCarrying".Translate(rider.LabelShort, rider);
            }
            if (settings.mountRacesCantRide && Mounts.IsMountRace(rider.def))
            {
                return "TaurRiding_RiderIsMountRace".Translate(rider.LabelShort, rider);
            }
            DevelopmentalStage stage = rider.DevelopmentalStage;
            if (!(stage.Adult() || (stage.Child() && settings.allowChildren)))
            {
                return "TaurRiding_RiderTooYoung".Translate(rider.LabelShort, rider);
            }
            if (!mount.DevelopmentalStage.Adult())
            {
                return "TaurRiding_MountTooYoung".Translate(mount.LabelShort, mount);
            }
            if (rider.BodySize > mount.BodySize * settings.maxRiderSize)
            {
                return "TaurRiding_RiderTooBig".Translate(rider.LabelShort, mount.LabelShort, rider, mount);
            }
            if (mount.Downed || mount.InMentalState || mount.GetPosture() != PawnPosture.Standing)
            {
                return "TaurRiding_MountBusy".Translate(mount.LabelShort, mount);
            }
            return true;
        }

        // The mount offering a ride, so the rider is not the pawn taking the order and has to be free to get on.
        public static AcceptanceReport CanInvite(Pawn rider, Pawn mount)
        {
            if (rider == null || mount == null || !rider.Spawned || rider.Map != mount.Map)
            {
                return false;
            }
            AcceptanceReport report = CanRide(rider, mount);
            if (!report.Accepted)
            {
                return report;
            }
            if (IsRider(rider))
            {
                return "TaurRiding_RiderIsRiding".Translate(rider.LabelShort, rider);
            }
            if (!rider.IsColonistPlayerControlled || rider.Downed || rider.GetPosture() != PawnPosture.Standing || rider.GetLord() != null)
            {
                return "TaurRiding_RiderUnavailable".Translate(rider.LabelShort, rider);
            }
            return true;
        }

        public static void Mount(Pawn rider, Pawn mount)
        {
            if (IsRider(rider) || IsMount(mount))
            {
                return;
            }
            rider.pather?.StopDead();
            Add(new RideLink { rider = rider, mount = mount });
            SyncPosition(rider, mount);
            // The seat is a render node in the mount's tree, added only while it carries someone.
            mount.Drawer?.renderer?.SetAllGraphicsDirty();
        }

        // pawn may be the rider or the mount. endRideJob is false when called from the rider starting to walk, where
        // the job that wants to walk has already replaced the ride job.
        public static void Dismount(Pawn pawn, bool endRideJob = true)
        {
            if (!TryGetByRider(pawn, out RideLink link) && !TryGetByMount(pawn, out link))
            {
                return;
            }
            Remove(link);
            Pawn rider = link.rider;
            Pawn mount = link.mount;
            mount.Drawer?.renderer?.SetAllGraphicsDirty();
            if (rider.Spawned)
            {
                ClearStep(rider);
                rider.Drawer?.tweener?.ResetTweenedPosToRoot();
                if (endRideJob && rider.CurJobDef == TaurRidingDefOf.TaurRiding_Ride)
                {
                    rider.jobs.EndCurrentJob(JobCondition.InterruptForced);
                }
            }
        }

        public static void SyncPosition(Pawn rider, Pawn mount)
        {
            if (rider.Spawned && mount.Spawned && rider.Map == mount.Map && rider.Position != mount.Position)
            {
                rider.Position = mount.Position;
                ClearStep(rider);
            }
        }

        // The pather keeps the cell it was stepping into (nextCell) and how far along the step it was. Moving the
        // rider's Position by hand leaves those behind, and StartPath resumes a half-done step instead of starting
        // fresh, so on the rider's first walk after a ride it would finish the step into that old cell: an instant
        // jump back to where it got on, which the tweener draws as a fast slide across the map. Point the step at
        // the rider's current cell. Skipped while the pather is moving (only possible inside StartPath, which sets
        // its own path right after).
        private static void ClearStep(Pawn rider)
        {
            if (rider.pather != null && !rider.pather.Moving)
            {
                rider.pather.ResetToCurrentPosition();
            }
        }

        private static bool StillValid(RideLink link)
        {
            Pawn rider = link.rider;
            Pawn mount = link.mount;
            return rider.Spawned && mount.Spawned && rider.Map == mount.Map
                && !rider.Downed && !mount.Downed && !mount.InMentalState
                && rider.Faction == mount.Faction
                && rider.GetPosture() == PawnPosture.Standing && mount.GetPosture() == PawnPosture.Standing
                && Mounts.IsMountRace(mount.def);
        }

        // A safety net for what the event hooks do not see (a mount lying down, teleports, a race change, settings).
        // Runs every 30 ticks, over the riding pairs only.
        public static void Validate()
        {
            scratch.Clear();
            scratch.AddRange(links);
            foreach (RideLink link in scratch)
            {
                if (!StillValid(link))
                {
                    Dismount(link.rider);
                }
                else
                {
                    SyncPosition(link.rider, link.mount);
                }
            }
        }

        // Needs that should end a ride for an undrafted rider. The job that answers the need gets the rider off when
        // it walks; one that does not walk (eating from the inventory) is done in the saddle.
        public static bool HasUrgentNeed(Pawn pawn)
        {
            TaurRidingSettings settings = TaurRidingMod.settings;
            if (settings.dismountHungry && pawn.needs?.food != null && pawn.needs.food.CurCategory >= HungerCategory.Hungry)
            {
                return true;
            }
            if (settings.dismountTired && pawn.needs?.rest != null)
            {
                RestCategory rest = pawn.needs.rest.CurCategory;
                if (rest >= RestCategory.VeryTired || (rest >= RestCategory.Tired && pawn.timetable?.CurrentAssignment == TimeAssignmentDefOf.Sleep))
                {
                    return true;
                }
            }
            if (settings.dismountMedical && HealthAIUtility.ShouldSeekMedicalRest(pawn))
            {
                return true;
            }
            return false;
        }
    }
}
