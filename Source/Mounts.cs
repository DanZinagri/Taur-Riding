using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Verse;

namespace TaurRiding
{
    // Where the rider sits for one facing, in the mount's body space (so it scales with the mount's body).
    public class SeatData : IExposable
    {
        public float x;
        public float z;
        // The mount render layer the rider is slotted at, and how many layers its own stack is squeezed into.
        public float layer;
        public float band = 4f;

        public SeatData Copy()
        {
            return new SeatData { x = x, z = z, layer = layer, band = band };
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref x, "x");
            Scribe_Values.Look(ref z, "z");
            Scribe_Values.Look(ref layer, "layer");
            Scribe_Values.Look(ref band, "band", 4f);
        }
    }

    // West is not stored: it mirrors east.
    public class SeatProfile : IExposable
    {
        public SeatData north = new SeatData();
        public SeatData east = new SeatData();
        public SeatData south = new SeatData();

        // Used for a race made a mount in the settings that no MountDef describes.
        public static readonly SeatProfile Fallback = new SeatProfile
        {
            north = new SeatData { x = 0f, z = -0.25f, layer = 72f, band = 6f },
            east = new SeatData { x = -0.35f, z = 0.2f, layer = 45.5f, band = 4f },
            south = new SeatData { x = 0f, z = 0.3f, layer = -3.8f, band = 3.6f }
        };

        // The stored data for a facing; west returns east, so the caller mirrors x.
        public SeatData Stored(Rot4 facing)
        {
            switch (facing.AsInt)
            {
                case 0: return north;
                case 2: return south;
                default: return east;
            }
        }

        public Vector3 Offset(Rot4 facing)
        {
            SeatData seat = Stored(facing);
            return new Vector3(facing == Rot4.West ? -seat.x : seat.x, 0f, seat.z);
        }

        public SeatProfile Copy()
        {
            return new SeatProfile { north = north.Copy(), east = east.Copy(), south = south.Copy() };
        }

        public void ExposeData()
        {
            Scribe_Deep.Look(ref north, "north");
            Scribe_Deep.Look(ref east, "east");
            Scribe_Deep.Look(ref south, "south");
            north ??= new SeatData();
            east ??= new SeatData();
            south ??= new SeatData();
        }
    }

    public class MountDef : Def
    {
        // Race ThingDef defNames, not def references: a race that is not loaded is skipped without an error.
        public List<string> races = new List<string>();
        public SeatProfile seat;
        // A pawn these races carry in their arms is drawn lying on the seat instead. Off unless a def says so: on a
        // race with no real back (a human made a mount for piggybacks) the ordinary carry looks right. The player
        // can change it per race in the settings.
        public bool carryOnBack;
    }

    public static class Mounts
    {
        private class Info
        {
            public bool isMount;
            // The race whose seat this race uses: itself, or for a Big and Small combined race, the mount race it was
            // built from.
            public string seatRace;
            public bool carryOnBack;
        }

        // Set whenever the race settings change; answers are recomputed on the next ask.
        public static bool dirty = true;
        private static readonly Dictionary<ThingDef, Info> infos = new Dictionary<ThingDef, Info>();
        private static Dictionary<string, MountDef> defaults;

        // Big and Small builds a combined race for every mix of body changes and records the races it was built from
        // in RaceExtension.isFusionOf. Read by reflection so Big and Small stays optional.
        private static bool fusionLookupReady;
        private static Type raceExtensionType;
        private static FieldInfo isFusionOfField;

        // Big and Small's generated sapient animal and mechanoid races, only hidden from the settings list.
        private static bool sapientLookupReady;
        private static IDictionary sapientAnimals;

        private static Dictionary<string, MountDef> Defaults
        {
            get
            {
                if (defaults == null)
                {
                    defaults = new Dictionary<string, MountDef>();
                    foreach (MountDef def in DefDatabase<MountDef>.AllDefsListForReading)
                    {
                        foreach (string race in def.races)
                        {
                            defaults[race] = def;
                        }
                    }
                }
                return defaults;
            }
        }

        public static bool InDefault(ThingDef race)
        {
            return Defaults.ContainsKey(race.defName);
        }

        // Listed in the settings (or the defaults) itself, ignoring combined races.
        public static bool IsListed(ThingDef race)
        {
            return TaurRidingMod.settings.IsMount(race.defName, InDefault(race));
        }

        public static bool DefaultCarry(ThingDef race)
        {
            return Defaults.TryGetValue(race.defName, out MountDef def) && def.carryOnBack;
        }

        // The race's own choice (settings, else its MountDef), ignoring combined races.
        public static bool ListedCarry(ThingDef race)
        {
            return TaurRidingMod.settings.CarriesOnBack(race.defName, DefaultCarry(race));
        }

        public static bool IsSapientAnimal(ThingDef race)
        {
            if (!sapientLookupReady)
            {
                Type generator = GenTypes.GetTypeInAnyAssembly("BigAndSmall.HumanlikeAnimalGenerator");
                sapientAnimals = generator?.GetField("humanlikeAnimals", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as IDictionary;
                sapientLookupReady = true;
            }
            return sapientAnimals != null && sapientAnimals.Contains(race);
        }

        // The races a Big and Small combined race was built from, or null for an ordinary race.
        public static List<ThingDef> FusionSources(ThingDef race)
        {
            if (!fusionLookupReady)
            {
                raceExtensionType = GenTypes.GetTypeInAnyAssembly("BigAndSmall.RaceExtension");
                isFusionOfField = raceExtensionType?.GetField("isFusionOf", BindingFlags.Public | BindingFlags.Instance);
                fusionLookupReady = true;
            }
            if (isFusionOfField == null || race.modExtensions == null)
            {
                return null;
            }
            foreach (DefModExtension extension in race.modExtensions)
            {
                if (raceExtensionType.IsInstanceOfType(extension) && isFusionOfField.GetValue(extension) is List<ThingDef> sources)
                {
                    return sources;
                }
            }
            return null;
        }

        private static Info Compute(ThingDef race)
        {
            if (IsListed(race))
            {
                return new Info { isMount = true, seatRace = race.defName, carryOnBack = ListedCarry(race) };
            }
            List<ThingDef> sources = FusionSources(race);
            if (sources != null)
            {
                foreach (ThingDef source in sources)
                {
                    if (source != null && IsListed(source))
                    {
                        return new Info { isMount = true, seatRace = source.defName, carryOnBack = ListedCarry(source) };
                    }
                }
            }
            return new Info();
        }

        private static Info Get(ThingDef race)
        {
            if (dirty)
            {
                infos.Clear();
                dirty = false;
            }
            if (!infos.TryGetValue(race, out Info info))
            {
                info = Compute(race);
                infos[race] = info;
            }
            return info;
        }

        // pawn.def is the pawn's current race, so a body gene that swapped it to a centaur counts whatever the xenotype.
        public static bool IsMountRace(ThingDef race)
        {
            return race?.race != null && race.race.Humanlike && Get(race).isMount;
        }

        // Whether a pawn this race carries is drawn on its seat. Combined races follow the race their seat comes from.
        public static bool CarriesOnBack(ThingDef race)
        {
            return IsMountRace(race) && Get(race).carryOnBack;
        }

        public static string SeatRace(ThingDef race)
        {
            return Get(race).seatRace;
        }

        // The player's tuned seat if there is one, else the MountDef's, else a generic one.
        public static SeatProfile SeatFor(string seatRace)
        {
            if (seatRace == null)
            {
                return SeatProfile.Fallback;
            }
            if (TaurRidingMod.settings.seats.TryGetValue(seatRace, out SeatProfile tuned))
            {
                return tuned;
            }
            return DefaultSeatFor(seatRace);
        }

        public static SeatProfile DefaultSeatFor(string seatRace)
        {
            return Defaults.TryGetValue(seatRace, out MountDef def) && def.seat != null ? def.seat : SeatProfile.Fallback;
        }
    }
}
