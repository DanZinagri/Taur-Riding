using System.Globalization;
using RimWorld;
using UnityEngine;
using Verse;

namespace TaurRiding
{
    // Live seat tuning for one mount race, from the mount's gizmo. It edits the facing the mount is showing (west
    // edits east, mirrored). The result is saved to the settings for that race and can be copied as MountDef XML.
    public class Dialog_SeatEditor : Window
    {
        private readonly Pawn mount;

        public override Vector2 InitialSize => new Vector2(420f, 400f);

        public Dialog_SeatEditor(Pawn mount)
        {
            this.mount = mount;
            doCloseX = true;
            draggable = true;
            closeOnClickedOutside = false;
            absorbInputAroundWindow = false;
            preventCameraMotion = false;
            onlyOneOfTypeAllowed = true;
        }

        private static string Facing(Rot4 rot)
        {
            switch (rot.AsInt)
            {
                case 0: return "TaurRiding_FacingNorth".Translate();
                case 2: return "TaurRiding_FacingSouth".Translate();
                default: return "TaurRiding_FacingSide".Translate();
            }
        }

        private static float Slider(Listing_Standard listing, string key, float value, float min, float max)
        {
            listing.Label(key.Translate(value.ToString("0.00")));
            return Mathf.Round(listing.Slider(value, min, max) * 100f) / 100f;
        }

        public override void DoWindowContents(Rect inRect)
        {
            if (mount == null || !mount.Spawned || !Mounts.IsMountRace(mount.def))
            {
                Close();
                return;
            }
            TaurRidingSettings settings = TaurRidingMod.settings;
            string seatRace = Mounts.SeatRace(mount.def);
            Rot4 facing = mount.Rotation;
            // Mirrored: on a west-facing mount, moving right on screen is negative x in the stored east data.
            float mirror = facing == Rot4.West ? -1f : 1f;

            Listing_Standard listing = new Listing_Standard();
            listing.Begin(inRect);
            Text.Font = GameFont.Medium;
            listing.Label("TaurRiding_SeatEditorTitle".Translate(seatRace));
            Text.Font = GameFont.Small;
            listing.Label("TaurRiding_SeatEditorFacing".Translate(Facing(facing)));
            GUI.color = Color.gray;
            listing.Label("TaurRiding_SeatEditorHelp".Translate());
            GUI.color = Color.white;
            listing.Gap(6f);

            if (!settings.seats.TryGetValue(seatRace, out SeatProfile profile))
            {
                profile = Mounts.DefaultSeatFor(seatRace).Copy();
            }
            SeatData seat = profile.Stored(facing);
            float x = Slider(listing, "TaurRiding_SeatX", seat.x * mirror, -1.5f, 1.5f) * mirror;
            float z = Slider(listing, "TaurRiding_SeatZ", seat.z, -1.5f, 1.5f);
            float layer = Slider(listing, "TaurRiding_SeatLayer", seat.layer, -10f, 95f);
            float band = Slider(listing, "TaurRiding_SeatBand", seat.band, 0f, 20f);
            if (x != seat.x || z != seat.z || layer != seat.layer || band != seat.band)
            {
                seat.x = x;
                seat.z = z;
                seat.layer = layer;
                seat.band = band;
                // The first change stores a copy, so the def's defaults stay untouched.
                settings.seats[seatRace] = profile;
            }

            listing.Gap(6f);
            Rect buttons = listing.GetRect(30f);
            float width = (buttons.width - 12f) / 3f;
            if (Widgets.ButtonText(new Rect(buttons.x, buttons.y, width, buttons.height), "TaurRiding_ResetFacing".Translate()))
            {
                SeatData def = Mounts.DefaultSeatFor(seatRace).Stored(facing);
                seat.x = def.x;
                seat.z = def.z;
                seat.layer = def.layer;
                seat.band = def.band;
                settings.seats[seatRace] = profile;
            }
            if (Widgets.ButtonText(new Rect(buttons.x + width + 6f, buttons.y, width, buttons.height), "TaurRiding_ResetAllFacings".Translate()))
            {
                settings.seats.Remove(seatRace);
            }
            if (Widgets.ButtonText(new Rect(buttons.x + (width + 6f) * 2f, buttons.y, width, buttons.height), "TaurRiding_CopyXml".Translate()))
            {
                GUIUtility.systemCopyBuffer = Xml(Mounts.SeatFor(seatRace));
                Messages.Message("TaurRiding_CopiedXml".Translate(), MessageTypeDefOf.NeutralEvent, false);
            }
            listing.End();
        }

        private static string Num(float value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static string Line(string facing, SeatData seat)
        {
            return "      <" + facing + "><x>" + Num(seat.x) + "</x><z>" + Num(seat.z) + "</z><layer>" + Num(seat.layer)
                + "</layer><band>" + Num(seat.band) + "</band></" + facing + ">";
        }

        private static string Xml(SeatProfile profile)
        {
            return "    <seat>\n" + Line("north", profile.north) + "\n" + Line("east", profile.east) + "\n" + Line("south", profile.south) + "\n    </seat>";
        }

        public override void PostClose()
        {
            base.PostClose();
            TaurRidingMod.instance.WriteSettings();
        }
    }
}
