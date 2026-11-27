using System.Collections.Generic;
using Verse;

namespace TaurRiding
{
    // Saves the riding pairs and runs the 30-tick safety check. The pairs themselves live in Riding's static lookup,
    // which the hot-path patches read.
    public class GameComponent_Riding : GameComponent
    {
        private const int ValidateInterval = 30;

        private List<Pawn> riders = new List<Pawn>();
        private List<Pawn> mounts = new List<Pawn>();

        public GameComponent_Riding(Game game)
        {
            Riding.Clear();
        }

        public override void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                riders.Clear();
                mounts.Clear();
                foreach (RideLink link in Riding.Links)
                {
                    riders.Add(link.rider);
                    mounts.Add(link.mount);
                }
            }
            Scribe_Collections.Look(ref riders, "riders", LookMode.Reference);
            Scribe_Collections.Look(ref mounts, "mounts", LookMode.Reference);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                riders ??= new List<Pawn>();
                mounts ??= new List<Pawn>();
                Riding.Clear();
                for (int i = 0; i < riders.Count && i < mounts.Count; i++)
                {
                    if (riders[i] != null && mounts[i] != null && !Riding.IsRider(riders[i]) && !Riding.IsMount(mounts[i]))
                    {
                        Riding.Add(new RideLink { rider = riders[i], mount = mounts[i] });
                    }
                }
            }
        }

        public override void FinalizeInit()
        {
            // Render trees may have been built before the pairs were restored; rebuild the mounts' so the seat is there.
            foreach (RideLink link in Riding.Links)
            {
                link.mount.Drawer?.renderer?.SetAllGraphicsDirty();
            }
        }

        public override void GameComponentTick()
        {
            if (Riding.Count != 0 && Find.TickManager.TicksGame % ValidateInterval == 0)
            {
                Riding.Validate();
            }
        }
    }
}
