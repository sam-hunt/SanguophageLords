using RimWorld;
using Verse;

namespace SanguophageLords;

// The dining hall: a long table down the room's axis on a field of red carpet, dining chairs
// facing it from both sides, and a gold chair for the master at its head, toward the far
// wall and its two ornaments. Sanguophages dine on hemogen, but the hall is laid for a meal
// that is over: a pair of packs at the master's place and, by lot, a pair left on a
// sideboard. Ten packs or so at the very most; the lair's hemogen is in its crates.
//
// Local frame, for HalfAcross = a (4 or 5) and HalfDeep = d (5 to 7):
//   the table is three cells wide (right -1..1), made of whole 3x3 tables end to end, as
//   many as fit between the floor kept clear inside the door and the master's chair, which
//   stands directly at the table's head wherever that falls
//   chairs      right +-2, every other table row
//   lanes       right +-3 (and +-4 in the widest room), kept clear
//   walls       right +-a: a torch, a two-cell shelf and an ornament in a four-cell rhythm
// The table's reach. Its head may come no nearer the far wall than leaves a free cell for
// the chair: the far wall's own row, or two rows short of it when a door opens there (the
// doorway's two cells stay clear, LairRoom). Its foot leaves two rows of floor inside the
// door, or one where that buys a whole further table. Whatever length is left over stays
// open floor behind the master's chair.
// Items sit on a table cell like on a shelf, the engine placing no restriction on a spawn.
public class LairRoomWorker_DiningHall : LairRoomWorker
{
    private const int WallRhythm = 4;
    private const int PacksPerPlace = 2;
    private const float SideboardChance = 0.5f;

    public override void Fill(LairRoom room)
    {
        int wall = room.HalfAcross;
        int far = room.HalfDeep;
        LairStyle style = room.Style;

        room.FloorRing(style.Carpet(2), 1, 1);
        room.FloorRing(style.Carpet(0), 2, int.MaxValue);

        // The master's chair goes on the far wall's row unless a door's clear cells are there.
        int head = far;
        while (head > 0 && !room.IsFree(0, head))
        {
            head--;
        }
        int start = -far + 3;
        int tables = (head - start) / 3;
        if ((head - start + 1) / 3 > tables)
        {
            start--;
            tables++;
        }
        int end = start + (3 * tables) - 1;
        for (int forward = start; forward <= end; forward += 3)
        {
            room.TrySpawnOver(SL_LairDefOf.Table3x3c, -1, forward, 1, forward + 2, Rot4.North, paint: style.Paint(2));
        }

        for (int forward = start; forward <= end; forward += 2)
        {
            room.TrySpawnPair(ThingDefOf.DiningChair, 2, forward, Rot4.West, ThingDefOf.Steel, style.Paint(1));
        }
        room.TrySpawn(ThingDefOf.DiningChair, 0, end + 1, Rot4.South, ThingDefOf.Gold);

        IntVec3 place = room.At(0, end);
        if (tables > 0 && HouseholdLayout.HasBuilding(room, place))
        {
            room.TrySpawnItem(ThingDefOf.HemogenPack, place, PacksPerPlace, onShelf: true);
        }

        for (int forward = -far + 2; forward <= far; forward += WallRhythm)
        {
            room.TryTorch(room.At(wall, forward));
            room.TryTorch(room.At(-wall, forward));
            Thing shelf = room.TrySpawnOverPair(ThingDefOf.Shelf, wall, forward + 1, wall, forward + 2, Rot4.West, out Thing mirrored, paint: style.Paint(0));
            if (Rand.Chance(SideboardChance))
            {
                StockSideboard(room, shelf);
                StockSideboard(room, mirrored);
            }
            room.TrySpawnOrnamentPair(wall, forward + 3, Rot4.South, style.Paint(1));
        }

        room.TrySpawnOrnamentPair(1, far, Rot4.South, style.Paint(0), SL_LairDefOf.SculptureLarge);
        room.TryTorch(room.At(2, far));
        room.TryTorch(room.At(-2, far));
    }

    // One stack of packs on a sideboard, which may not have fitted.
    private static void StockSideboard(LairRoom room, Thing shelf)
    {
        if (shelf != null)
        {
            room.TrySpawnItem(ThingDefOf.HemogenPack, shelf.Position, PacksPerPlace, onShelf: true);
        }
    }
}
