using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace TaurRiding
{
    public class TaurRidingSettings : ModSettings
    {
        // Mount races: only the player's departures from the MountDef lists are stored, so a later change to a list
        // still reaches them. defNames, so an entry survives its mod being temporarily unloaded.
        public HashSet<string> forcedOn = new HashSet<string>();
        public HashSet<string> forcedOff = new HashSet<string>();
        // The same pair for "a carried pawn goes on the back", against the MountDef's carryOnBack.
        public HashSet<string> carryOn = new HashSet<string>();
        public HashSet<string> carryOff = new HashSet<string>();
        // View preference only: keep Big and Small's generated sapient animal and mechanoid races out of the list.
        public bool hideSapientAnimals = true;

        public bool staySeated = true;
        public bool dismountHungry = true;
        public bool dismountTired = true;
        public bool dismountMedical = true;
        public bool allowChildren = true;
        public bool mountRacesCantRide = true;
        public bool meleeFromSaddle = true;
        // A rider's body size may be at most this fraction of its mount's.
        public float maxRiderSize = 0.75f;
        public bool showSeatEditor;
        // Seats tuned with the seat editor, by the race whose seat it is.
        public Dictionary<string, SeatProfile> seats = new Dictionary<string, SeatProfile>();

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref forcedOn, "forcedOn", LookMode.Value);
            Scribe_Collections.Look(ref forcedOff, "forcedOff", LookMode.Value);
            Scribe_Collections.Look(ref carryOn, "carryOn", LookMode.Value);
            Scribe_Collections.Look(ref carryOff, "carryOff", LookMode.Value);
            Scribe_Values.Look(ref hideSapientAnimals, "hideSapientAnimals", true);
            Scribe_Values.Look(ref staySeated, "staySeated", true);
            Scribe_Values.Look(ref dismountHungry, "dismountHungry", true);
            Scribe_Values.Look(ref dismountTired, "dismountTired", true);
            Scribe_Values.Look(ref dismountMedical, "dismountMedical", true);
            Scribe_Values.Look(ref allowChildren, "allowChildren", true);
            Scribe_Values.Look(ref mountRacesCantRide, "mountRacesCantRide", true);
            Scribe_Values.Look(ref meleeFromSaddle, "meleeFromSaddle", true);
            Scribe_Values.Look(ref maxRiderSize, "maxRiderSize", 0.75f);
            Scribe_Values.Look(ref showSeatEditor, "showSeatEditor", false);
            Scribe_Collections.Look(ref seats, "seats", LookMode.Value, LookMode.Deep);
            forcedOn ??= new HashSet<string>();
            forcedOff ??= new HashSet<string>();
            carryOn ??= new HashSet<string>();
            carryOff ??= new HashSet<string>();
            seats ??= new Dictionary<string, SeatProfile>();
        }

        public bool IsMount(string race, bool inDefault)
        {
            return forcedOn.Contains(race) || (inDefault && !forcedOff.Contains(race));
        }

        public bool CarriesOnBack(string race, bool byDefault)
        {
            return carryOn.Contains(race) || (byDefault && !carryOff.Contains(race));
        }

        public void SetCarry(string race, bool byDefault, bool carry)
        {
            carryOn.Remove(race);
            carryOff.Remove(race);
            if (carry && !byDefault)
            {
                carryOn.Add(race);
            }
            else if (!carry && byDefault)
            {
                carryOff.Add(race);
            }
        }

        public void SetMount(string race, bool inDefault, bool mount)
        {
            forcedOn.Remove(race);
            forcedOff.Remove(race);
            if (mount && !inDefault)
            {
                forcedOn.Add(race);
            }
            else if (!mount && inDefault)
            {
                forcedOff.Add(race);
            }
        }
    }

    public class TaurRidingMod : Mod
    {
        public static TaurRidingSettings settings;
        public static TaurRidingMod instance;

        private const float RowHeight = 30f;
        private const float CarryWidth = 170f;
        private const float RulesHeight = 214f;

        private class Row
        {
            public ThingDef race;
            public string label;
            public string modName;
            public string searchText;
            public string tip;
            public bool sapient;
        }

        private enum Show
        {
            All,
            Mounts,
            NotMounts
        }

        private List<Row> rows;
        private readonly List<Row> filtered = new List<Row>();
        private string search = "";
        private string appliedSearch;
        private Show show;
        private Show appliedShow;
        private Vector2 scroll;
        // Recounted only when a tick box changes.
        private bool countsDirty = true;
        private int mountCount;
        private int listedCount;
        private int sapientCount;

        public TaurRidingMod(ModContentPack content) : base(content)
        {
            instance = this;
            settings = GetSettings<TaurRidingSettings>();
            new Harmony("DanZinagri.TaurRiding").PatchAll(typeof(TaurRidingMod).Assembly);
        }

        public override string SettingsCategory()
        {
            return "TaurRiding_SettingsCategory".Translate();
        }

        private void SetMount(ThingDef race, bool mount)
        {
            settings.SetMount(race.defName, Mounts.InDefault(race), mount);
            Changed();
        }

        // Pawns already riding a race that stops being a mount get off at the next 30-tick check.
        private void Changed()
        {
            Mounts.dirty = true;
            countsDirty = true;
        }

        // Every humanlike race except Big and Small's combined races, which follow the races they are built from.
        private void BuildRows()
        {
            List<ThingDef> races = new List<ThingDef>();
            Dictionary<ThingDef, int> fusionsBuiltFrom = new Dictionary<ThingDef, int>();
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                // Corpse defs carry their pawn's race properties; they are items, not pawns.
                if (def.race == null || !def.race.Humanlike || def.category != ThingCategory.Pawn)
                {
                    continue;
                }
                if (Mounts.IsSapientAnimal(def))
                {
                    sapientCount++;
                }
                List<ThingDef> sources = Mounts.FusionSources(def);
                if (sources == null)
                {
                    races.Add(def);
                    continue;
                }
                foreach (ThingDef source in sources)
                {
                    if (source != null)
                    {
                        fusionsBuiltFrom[source] = fusionsBuiltFrom.TryGetValue(source, out int n) ? n + 1 : 1;
                    }
                }
            }

            rows = new List<Row>();
            foreach (ThingDef race in races)
            {
                string label = race.LabelCap;
                string modName = race.modContentPack?.Name ?? "?";
                string tip = label + " (" + race.defName + ")";
                if (!race.description.NullOrEmpty())
                {
                    tip += "\n\n" + race.description;
                }
                if (fusionsBuiltFrom.TryGetValue(race, out int fusions))
                {
                    tip += "\n\n" + "TaurRiding_CoversFusions".Translate(fusions);
                }
                bool sapient = Mounts.IsSapientAnimal(race);
                if (sapient)
                {
                    tip += "\n\n" + "TaurRiding_SapientRace".Translate();
                }
                rows.Add(new Row
                {
                    race = race,
                    label = label,
                    modName = modName,
                    searchText = (label + " " + race.defName + " " + modName).ToLowerInvariant(),
                    tip = tip,
                    sapient = sapient
                });
            }
            rows.Sort((a, b) => string.CompareOrdinal(a.searchText, b.searchText));
        }

        // Rebuilt when the search text or the Show mode changes, not on every tick box, so a row does not vanish
        // from under the cursor the moment it is toggled.
        private void ApplyFilter()
        {
            appliedSearch = search;
            appliedShow = show;
            filtered.Clear();
            string needle = search.ToLowerInvariant();
            foreach (Row row in rows)
            {
                if (row.sapient && settings.hideSapientAnimals)
                {
                    continue;
                }
                if (needle.Length != 0 && !row.searchText.Contains(needle))
                {
                    continue;
                }
                if (show != Show.All && Mounts.IsListed(row.race) != (show == Show.Mounts))
                {
                    continue;
                }
                filtered.Add(row);
            }
        }

        private void Recount()
        {
            countsDirty = false;
            mountCount = 0;
            listedCount = 0;
            foreach (Row row in rows)
            {
                if (row.sapient && settings.hideSapientAnimals)
                {
                    continue;
                }
                listedCount++;
                if (Mounts.IsListed(row.race))
                {
                    mountCount++;
                }
            }
        }

        private static string Info(Row row)
        {
            string text = row.race.defName + "  -  " + row.modName;
            return Mounts.InDefault(row.race) ? "TaurRiding_Default".Translate() + "  -  " + text : text;
        }

        private static string ShowLabel(Show value)
        {
            switch (value)
            {
                case Show.Mounts: return "TaurRiding_ShowMounts".Translate();
                case Show.NotMounts: return "TaurRiding_ShowNotMounts".Translate();
                default: return "TaurRiding_ShowAll".Translate();
            }
        }

        private void DoRules(Rect rect)
        {
            Listing_Standard listing = new Listing_Standard { ColumnWidth = (rect.width - 34f) / 2f };
            listing.Begin(rect);
            listing.CheckboxLabeled("TaurRiding_StaySeated".Translate(), ref settings.staySeated, "TaurRiding_StaySeatedTip".Translate());
            listing.CheckboxLabeled("TaurRiding_DismountHungry".Translate(), ref settings.dismountHungry, "TaurRiding_DismountHungryTip".Translate());
            listing.CheckboxLabeled("TaurRiding_DismountTired".Translate(), ref settings.dismountTired, "TaurRiding_DismountTiredTip".Translate());
            listing.CheckboxLabeled("TaurRiding_DismountMedical".Translate(), ref settings.dismountMedical, "TaurRiding_DismountMedicalTip".Translate());
            listing.CheckboxLabeled("TaurRiding_MeleeFromSaddle".Translate(), ref settings.meleeFromSaddle, "TaurRiding_MeleeFromSaddleTip".Translate());
            listing.CheckboxLabeled("TaurRiding_ShowSeatEditor".Translate(), ref settings.showSeatEditor, "TaurRiding_ShowSeatEditorTip".Translate());
            if (settings.seats.Count > 0 && listing.ButtonText("TaurRiding_ResetSeats".Translate(settings.seats.Count)))
            {
                settings.seats.Clear();
            }
            listing.NewColumn();
            listing.CheckboxLabeled("TaurRiding_AllowChildren".Translate(), ref settings.allowChildren, "TaurRiding_AllowChildrenTip".Translate());
            listing.CheckboxLabeled("TaurRiding_MountRacesCantRide".Translate(), ref settings.mountRacesCantRide, "TaurRiding_MountRacesCantRideTip".Translate());
            listing.Label("TaurRiding_MaxRiderSize".Translate(settings.maxRiderSize.ToStringPercent()), -1f, "TaurRiding_MaxRiderSizeTip".Translate());
            settings.maxRiderSize = Mathf.Round(listing.Slider(settings.maxRiderSize, 0.5f, 1.5f) * 20f) / 20f;
            listing.End();
        }

        public override void DoSettingsWindowContents(Rect inRect)
        {
            if (rows == null)
            {
                BuildRows();
            }
            if (appliedSearch != search || appliedShow != show)
            {
                ApplyFilter();
            }
            if (countsDirty)
            {
                Recount();
            }

            Text.Font = GameFont.Small;
            DoRules(new Rect(inRect.x, inRect.y, inRect.width, RulesHeight));
            Widgets.DrawLineHorizontal(inRect.x, inRect.y + RulesHeight + 2f, inRect.width);

            Rect header = new Rect(inRect.x, inRect.y + RulesHeight + 8f, inRect.width, sapientCount > 0 ? 70f : 44f);
            Widgets.Label(new Rect(header.x, header.y, header.width, 22f), "TaurRiding_MountRacesHeader".Translate(mountCount, listedCount));
            GUI.color = Color.gray;
            Widgets.Label(new Rect(header.x, header.y + 22f, header.width, 22f), "TaurRiding_MountRacesNote".Translate());
            GUI.color = Color.white;
            if (sapientCount > 0)
            {
                bool hideSapient = settings.hideSapientAnimals;
                Widgets.CheckboxLabeled(new Rect(header.x, header.y + 46f, 640f, 24f), "TaurRiding_HideSapient".Translate(sapientCount), ref hideSapient);
                if (hideSapient != settings.hideSapientAnimals)
                {
                    settings.hideSapientAnimals = hideSapient;
                    appliedSearch = null;
                    countsDirty = true;
                }
            }

            Rect bar = new Rect(inRect.x, header.yMax + 4f, inRect.width, 28f);
            search = Widgets.TextField(new Rect(bar.x, bar.y, 220f, bar.height), search);
            if (Widgets.ButtonText(new Rect(bar.x + 226f, bar.y, 160f, bar.height), ShowLabel(show)))
            {
                show = (Show)(((int)show + 1) % 3);
            }
            if (Widgets.ButtonText(new Rect(bar.xMax - 142f, bar.y, 142f, bar.height), "TaurRiding_ResetRaces".Translate()))
            {
                settings.forcedOn.Clear();
                settings.forcedOff.Clear();
                settings.carryOn.Clear();
                settings.carryOff.Clear();
                Changed();
                appliedSearch = null;
            }

            Rect outRect = new Rect(inRect.x, bar.yMax + 6f, inRect.width, inRect.yMax - bar.yMax - 6f);
            Rect viewRect = new Rect(0f, 0f, outRect.width - 16f, filtered.Count * RowHeight);
            Widgets.BeginScrollView(outRect, ref scroll, viewRect);
            // Only the rows on screen are drawn.
            int first = Mathf.Max(0, Mathf.FloorToInt(scroll.y / RowHeight));
            int last = Mathf.Min(filtered.Count - 1, Mathf.CeilToInt((scroll.y + outRect.height) / RowHeight));
            for (int i = first; i <= last; i++)
            {
                Row row = filtered[i];
                Rect rect = new Rect(0f, i * RowHeight, viewRect.width, RowHeight);
                if (i % 2 == 1)
                {
                    Widgets.DrawLightHighlight(rect);
                }
                Widgets.DrawHighlightIfMouseover(rect);

                bool mount = Mounts.IsListed(row.race);
                Widgets.CheckboxDraw(rect.x + 4f, rect.y + 3f, mount, false);

                Text.Anchor = TextAnchor.MiddleLeft;
                Widgets.Label(new Rect(rect.x + 36f, rect.y, 250f, RowHeight), row.label);
                GUI.color = Color.gray;
                Widgets.Label(new Rect(rect.x + 292f, rect.y, rect.width - 296f - (mount ? CarryWidth : 0f), RowHeight), Info(row));
                GUI.color = Color.white;

                // Mount rows get a second tick box at the right end: carried pawns go on this race's back.
                Rect carryRect = new Rect(rect.xMax - CarryWidth, rect.y, CarryWidth, RowHeight);
                bool carry = mount && Mounts.ListedCarry(row.race);
                if (mount)
                {
                    Widgets.CheckboxDraw(carryRect.x, carryRect.y + 3f, carry, false);
                    Widgets.Label(new Rect(carryRect.x + 30f, carryRect.y, carryRect.width - 30f, RowHeight), "TaurRiding_CarryOnBack".Translate());
                }
                Text.Anchor = TextAnchor.UpperLeft;

                if (mount && Mouse.IsOver(carryRect))
                {
                    TooltipHandler.TipRegion(carryRect, "TaurRiding_CarryOnBackTip".Translate());
                }
                else if (Mouse.IsOver(rect))
                {
                    TooltipHandler.TipRegion(rect, row.tip);
                }
                if (mount && Widgets.ButtonInvisible(carryRect))
                {
                    settings.SetCarry(row.race.defName, Mounts.DefaultCarry(row.race), !carry);
                    Changed();
                }
                // The rest of the row is the mount tick box.
                else if (Widgets.ButtonInvisible(rect))
                {
                    SetMount(row.race, !mount);
                }
            }
            Widgets.EndScrollView();
        }
    }
}
