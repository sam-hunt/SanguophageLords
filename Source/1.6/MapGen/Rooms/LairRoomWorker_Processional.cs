using System;
using RimWorld;
using Verse;

namespace SanguophageLords;

// The processional: the long hall between the vestibule and the sanctum, and the lair's first
// statement of what it is. A scarlet runner down the middle between two rows of dark columns,
// and behind the columns, against the walls, blood torches as far apart as their light
// allows. The bays between stay empty: the colonnade is the hall's ornament.
//
// Layout in the room's local frame, for the seven-cell width the def gives it (right -3..3):
//   right 0, +-1   carpet runner, the walking lane, kept clear end to end
//   right +-2      a column every third cell
//   right +-3      the wall bays between the columns: a torch on the first free cell far
//                  enough from the last one
// Rooms open off the hall's long sides. Their doorways are reserved by LairRoom, so a column
// that would stand in front of a side door is simply not placed, and the rhythm skips a beat
// there rather than blocking the door. A torch is asked for on every wall cell that is not
// level with a column, from one end to the other, and LairRoom.TryTorch refuses those too
// close to the last (a torch lights eight cells), so one that a side door displaces stands
// on the next free cell along and neither a doorway nor the hall's far end is left dark.
public class LairRoomWorker_Processional : LairRoomWorker
{
    private const int ColumnSpacing = 3;

    public override void Fill(LairRoom room)
    {
        int wall = room.HalfAcross;
        int colonnade = wall - 1;
        room.Floor(room.Style.Carpet(0), (right, forward) => Math.Abs(right) < colonnade);

        for (int forward = -room.HalfDeep + 1; forward < room.HalfDeep; forward += ColumnSpacing)
        {
            room.TrySpawnPair(ThingDefOf.Column, colonnade, forward, Rot4.North, paint: room.Style.WallPaint);
        }
        for (int forward = -room.HalfDeep + 2; forward <= room.HalfDeep; forward++)
        {
            if ((forward + room.HalfDeep - 1) % ColumnSpacing != 0)
            {
                room.TryTorch(room.At(wall, forward));
                room.TryTorch(room.At(-wall, forward));
            }
        }
    }
}
