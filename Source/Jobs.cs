using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace TaurRiding
{
    [DefOf]
    public static class TaurRidingDefOf
    {
        public static JobDef TaurRiding_Mount;
        public static JobDef TaurRiding_Ride;
        public static JobDef TaurRiding_InviteRider;
        public static PawnRenderNodeTagDef TaurRiding_Seat;

        static TaurRidingDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(TaurRidingDefOf));
        }
    }

    // Walk up to the mount (it may be moving) and get on.
    public class JobDriver_Mount : JobDriver
    {
        private Pawn Mount => (Pawn)job.targetA.Thing;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            // No reservation: reserving a pawn would stop doctors and wardens targeting the mount while we walk over.
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOn(() => !Riding.CanRide(pawn, Mount).Accepted);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            Toil getOn = ToilMaker.MakeToil("GetOn");
            getOn.initAction = () => Riding.Mount(pawn, Mount);
            getOn.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return getOn;
        }
    }

    // The mount's side of getting on: walk up to the rider (they may be moving) and let them on. The rider's job is
    // ended after so they settle into the saddle (seated, or drafted and waiting) instead of carrying on with
    // whatever they were doing, which would walk them straight off again.
    public class JobDriver_InviteRider : JobDriver
    {
        private Pawn Rider => (Pawn)job.targetA.Thing;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOn(() => !Riding.CanInvite(Rider, pawn).Accepted);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            Toil letOn = ToilMaker.MakeToil("LetOn");
            letOn.initAction = () =>
            {
                Pawn rider = Rider;
                Riding.Mount(rider, pawn);
                if (Riding.IsRider(rider))
                {
                    rider.jobs.ClearQueuedJobs();
                    rider.jobs.EndCurrentJob(JobCondition.InterruptForced);
                }
            };
            letOn.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return letOn;
        }
    }

    // What an undrafted rider does: nothing, in the saddle. The job expires now and then so the think tree can look
    // again (a need turning urgent, a party starting).
    public class JobDriver_Ride : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOn(() => !Riding.IsRider(pawn));
            Toil sit = ToilMaker.MakeToil("Ride");
            sit.initAction = () => pawn.pather?.StopDead();
            sit.defaultCompleteMode = ToilCompleteMode.Never;
            yield return sit;
        }
    }

    // Inserted at Humanlike_PostMentalState: keeps an undrafted rider seated unless something more important is
    // going on, in which case it returns nothing and lets the rest of the tree pick a job.
    public class JobGiver_StaySeated : ThinkNode_JobGiver
    {
        private const int RecheckTicks = 300;

        protected override Job TryGiveJob(Pawn pawn)
        {
            if (!Riding.TryGetByRider(pawn, out RideLink link) || !TaurRidingMod.settings.staySeated)
            {
                return null;
            }
            if (pawn.Drafted || pawn.jobs.jobQueue.Count > 0 || pawn.GetLord() != null || Riding.HasUrgentNeed(pawn))
            {
                return null;
            }
            Job job = JobMaker.MakeJob(TaurRidingDefOf.TaurRiding_Ride, link.mount);
            job.expiryInterval = RecheckTicks;
            job.checkOverrideOnExpire = true;
            return job;
        }
    }

    // Right-click a mount with a pawn selected, drafted or not.
    public class FloatMenuOptionProvider_Ride : FloatMenuOptionProvider
    {
        protected override bool Drafted => true;
        protected override bool Undrafted => true;
        protected override bool Multiselect => false;

        protected override FloatMenuOption GetSingleOptionFor(Pawn clickedPawn, FloatMenuContext context)
        {
            Pawn rider = context.FirstSelectedPawn;
            // Only offered on own-faction mount races, so enemy centaurs do not grow a "can't ride" line.
            if (rider == null || !Mounts.IsMountRace(clickedPawn.def) || clickedPawn.Faction != rider.Faction || !rider.RaceProps.Humanlike)
            {
                return null;
            }
            if (Riding.TryGetByRider(rider, out RideLink current) && current.mount == clickedPawn)
            {
                return null;
            }
            string label = "TaurRiding_Ride".Translate(clickedPawn.LabelShort, clickedPawn);
            AcceptanceReport report = Riding.CanRide(rider, clickedPawn);
            if (!report.Accepted)
            {
                return new FloatMenuOption(report.Reason.NullOrEmpty() ? label : label + ": " + report.Reason, null);
            }
            if (!rider.CanReach(clickedPawn, PathEndMode.Touch, Danger.Deadly))
            {
                return new FloatMenuOption(label + ": " + "NoPath".Translate().CapitalizeFirst(), null);
            }
            return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption(label, delegate
            {
                rider.jobs.TryTakeOrderedJob(JobMaker.MakeJob(TaurRidingDefOf.TaurRiding_Mount, clickedPawn), JobTag.Misc);
            }, MenuOptionPriority.Default, null, clickedPawn), rider, clickedPawn);
        }
    }

    // Right-click a pawn with a mount selected, drafted or not: the mount goes to them.
    public class FloatMenuOptionProvider_InviteRider : FloatMenuOptionProvider
    {
        protected override bool Drafted => true;
        protected override bool Undrafted => true;
        protected override bool Multiselect => false;

        protected override FloatMenuOption GetSingleOptionFor(Pawn clickedPawn, FloatMenuContext context)
        {
            Pawn mount = context.FirstSelectedPawn;
            // Only offered on own-faction humanlikes, and not on other taurs when they can't ride anyway.
            if (mount == null || !Mounts.IsMountRace(mount.def) || !clickedPawn.RaceProps.Humanlike || clickedPawn.Faction != mount.Faction
                || (TaurRidingMod.settings.mountRacesCantRide && Mounts.IsMountRace(clickedPawn.def)))
            {
                return null;
            }
            if (Riding.TryGetByMount(mount, out RideLink current) && current.rider == clickedPawn)
            {
                return null;
            }
            string label = "TaurRiding_InviteToRide".Translate(clickedPawn.LabelShort, clickedPawn);
            AcceptanceReport report = Riding.CanInvite(clickedPawn, mount);
            if (!report.Accepted)
            {
                return new FloatMenuOption(report.Reason.NullOrEmpty() ? label : label + ": " + report.Reason, null);
            }
            if (!mount.CanReach(clickedPawn, PathEndMode.Touch, Danger.Deadly))
            {
                return new FloatMenuOption(label + ": " + "NoPath".Translate().CapitalizeFirst(), null);
            }
            return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption(label, delegate
            {
                mount.jobs.TryTakeOrderedJob(JobMaker.MakeJob(TaurRidingDefOf.TaurRiding_InviteRider, clickedPawn), JobTag.Misc);
            }, MenuOptionPriority.Default, null, clickedPawn), mount, clickedPawn);
        }
    }
}
