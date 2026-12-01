using System.Collections.Generic;
using RimWorld;
using Verse;

namespace SanguophageLords;

// A lesser deathrest chamber: a small round room beside the sanctum where one of the lair's
// other sanguophages deathrests. The sanctum in miniature: the casket at the centre, facing
// the door with its head to the far wall, a hemopump and a hemogen amplifier either side of
// it, a round band of scarlet carpet just inside the wall, and blood torches against the far
// wall.
//
// The chamber may have a door of its own in a side wall, whose two clear cells are where a
// pump would stand. Each of the two then moves a row toward the far wall, or failing that
// toward the entrance, so the sanguophage always has both.
//
// Two deathrest buildings are a lesser sanguophage's lot. No accelerator here: at 800 W each
// they are the master's privilege, and leaving them out keeps a pair of these chambers to
// 400 W together on the lair's power net.
public class LairRoomWorker_DeathrestChamber : LairRoomWorker
{
    // The rows a bound building is tried on, in order: level with the casket's head, then
    // one row toward the far wall, then level with its foot.
    private static readonly int[] BindRows = { 0, 1, -1 };

    public override void Fill(LairRoom room)
    {
        room.FloorBand(room.Style.Carpet(0), room.HalfAcross - 1.6f, room.HalfAcross - 0.6f);

        Thing casket = room.TrySpawnOver(ThingDefOf.DeathrestCasket, 0, -1, 0, 0, Rot4.South);
        var bound = new List<Thing>();
        void Bind(ThingDef def, int side)
        {
            foreach (int forward in BindRows)
            {
                Thing thing = room.TrySpawnOver(def, side * 2, forward, side * 3, forward, Rot4.East);
                if (thing != null)
                {
                    bound.Add(thing);
                    return;
                }
            }
        }
        Bind(SL_LairDefOf.Hemopump, 1);
        Bind(SL_LairDefOf.HemogenAmplifier, -1);

        room.TorchesAlongWalls(5);

        if (casket != null)
        {
            room.TrySpawnDeathrester(LairPawnTier.Sanguophage, casket, bound);
        }
    }
}
