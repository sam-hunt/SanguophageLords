using System.Collections.Generic;
using RimWorld;
using Verse;

namespace SanguophageLords;

// The sanctum: the great round chamber at the end of the processional, where the lair's
// master deathrests. It is the room the Biotech reference art is built around, and is laid
// out the same way, in the room's local frame with the casket at the centre:
//
//   - The casket lies on the axis and faces the entrance, its head toward the far wall (a
//     bed's rotation points to its foot: BedUtility.GetSleepingSlotPos).
//   - Six deathrest buildings radiate from it: an accelerator before and behind it on the
//     axis, and two pumps either side. All are bound to the master, whose deathrest lines then
//     draw to each of them. The psychofluid pump gives way to a second glucosoid pump when
//     Hemophage Warcasket is active (LairCompat).
//   - Four columns stand around that group. They are the roof: the chamber is 21 to 25 cells
//     across, so its centre is far beyond the 6.9 cells thick rock roof spans from the walls,
//     and these four bring every cell back within reach of a holder.
//   - A two-cell ring of scarlet carpet circles the whole group, six cells out from the
//     centre whatever the chamber's size, a circle like the walls (LairRoom.FloorBand).
//   - Each side that has a doorway gets a pair of ornaments flanking it; a side with none
//     gets a single one where the door would be. Each side draws its own kind, a large
//     sculpture at most (LairRoom.DrawOrnament). The four arcs of wall between them,
//     which never hold a door, get an ornament at the middle of each, the far pair and the
//     near pair each of one kind. Blood torches line the walls.
//   - Four more torches stand inside the columns, a pair flanking each accelerator: the
//     walls' torches reach eight cells and the chamber's middle is further than that from
//     any wall. They go in after the walls' so they do not thin those out.
//
// Power: the buildings here draw 2200 W between them (800 W per accelerator, 100 W for each
// pump and the casket); the utilities step connects them to the lair's power net.
public class LairRoomWorker_Sanctum : LairRoomWorker
{
    // Distance from the centre to the inner edge of the carpet ring.
    private const int CarpetRadius = 6;

    public override void Fill(LairRoom room)
    {
        int half = room.HalfAcross;
        room.FloorBand(room.Style.Carpet(0), CarpetRadius, CarpetRadius + 2);

        Thing casket = room.TrySpawnOver(ThingDefOf.DeathrestCasket, 0, -1, 0, 0, Rot4.South);
        var bound = new List<Thing>();
        void Bind(ThingDef def, int right1, int forward1, int right2, int forward2, Rot4 localRot)
        {
            Thing thing = room.TrySpawnOver(def, right1, forward1, right2, forward2, localRot);
            if (thing != null)
            {
                bound.Add(thing);
            }
        }
        Bind(SL_LairDefOf.DeathrestAccelerator, 0, 3, 0, 4, Rot4.North);
        Bind(SL_LairDefOf.DeathrestAccelerator, 0, -5, 0, -4, Rot4.North);
        Bind(SL_LairDefOf.Hemopump, -4, 1, -3, 1, Rot4.East);
        Bind(SL_LairDefOf.HemogenAmplifier, 3, 1, 4, 1, Rot4.East);
        Bind(SL_LairDefOf.GlucosoidPump, -4, -2, -3, -2, Rot4.East);
        Bind(LairCompat.HemophageWarcasketActive ? SL_LairDefOf.GlucosoidPump : SL_LairDefOf.PsychofluidPump, 3, -2, 4, -2, Rot4.East);

        room.TrySpawnPair(ThingDefOf.Column, 4, 4, Rot4.North, paint: room.Style.WallPaint);
        room.TrySpawnPair(ThingDefOf.Column, 4, -4, Rot4.North, paint: room.Style.WallPaint);

        // The four flat faces a door can be in, as (right, forward) of the floor cell just
        // inside the middle of each, with the step along that face. The chamber is as deep
        // as it is across, so one half size reaches all four.
        FlankFace(room, 0, -half, 1, 0);
        FlankFace(room, 0, half, 1, 0);
        FlankFace(room, -half, 0, 0, 1);
        FlankFace(room, half, 0, 0, 1);

        FlankDiagonals(room, 1);
        FlankDiagonals(room, -1);

        room.TorchesAlongWalls(6);
        foreach (int forward in new[] { 3, -4 })
        {
            room.TryTorch(room.At(2, forward), spaced: false);
            room.TryTorch(room.At(-2, forward), spaced: false);
        }

        if (casket != null)
        {
            room.TrySpawnDeathrester(LairPawnTier.Master, casket, bound);
        }
    }

    // An ornament at the middle of each of the two arcs of wall on the far side (toward 1)
    // or the near side (toward -1): the outermost floor cell on the diagonal from the centre.
    private static void FlankDiagonals(LairRoom room, int toward)
    {
        int reach = room.HalfAcross;
        while (reach > 0 && !room.Contains(room.At(reach, toward * reach)))
        {
            reach--;
        }
        room.TrySpawnOrnamentPair(reach, toward * reach, Rot4.South, room.Style.Paint(0), SL_LairDefOf.SculptureLarge);
    }

    private static void FlankFace(LairRoom room, int right, int forward, int stepRight, int stepForward)
    {
        ThingDef kind = room.DrawOrnament(SL_LairDefOf.SculptureLarge);
        ColorDef paint = room.Style.Paint(0);
        if (room.IsDoorway(room.At(right, forward)))
        {
            room.TrySpawnOrnament(kind, right + (2 * stepRight), forward + (2 * stepForward), Rot4.South, paint);
            room.TrySpawnOrnament(kind, right - (2 * stepRight), forward - (2 * stepForward), Rot4.South, paint);
        }
        else
        {
            room.TrySpawnOrnament(kind, right, forward, Rot4.South, paint);
        }
    }
}
