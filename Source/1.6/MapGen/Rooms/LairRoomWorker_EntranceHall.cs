using RimWorld;
using Verse;

namespace SanguophageLords;

// The entrance hall: the paved octagon at the foot of the ancient stairwell, where visitors
// arrive. It is meant to be read in the first seconds underground: old, deliberate, and lit
// by something that is still being tended.
//
// The 7x7 stairwell exit already stands at the centre when this runs (the exit step precedes
// the contents step), so everything here is placed around it. In the local frame the hall's
// one opening, the arch toward the river, is on the near side (negative forward):
//   - A column at each corner of the stairwell. They are also what holds the roof over it:
//     the hall is 15 to 17 across and the exit itself holds nothing up.
//   - A pair of small ornaments either side of the arch.
//   - Blood torches along the walls, the first light the player sees.
// The floor is left bare: the lair's carpet starts outside the arch, on the causeway
// (LairApproach).
public class LairRoomWorker_EntranceHall : LairRoomWorker
{
    // Half the stairwell exit's 7x7 footprint.
    private const int StairsHalf = 3;

    public override void Fill(LairRoom room)
    {
        int corner = StairsHalf + 1;
        room.TrySpawnPair(ThingDefOf.Column, corner, corner, Rot4.North, paint: room.Style.WallPaint);
        room.TrySpawnPair(ThingDefOf.Column, corner, -corner, Rot4.North, paint: room.Style.WallPaint);

        room.TrySpawnOrnamentPair(3, -room.HalfDeep, Rot4.South, room.Style.Paint(1));

        room.TorchesAlongWalls(7);
    }
}
