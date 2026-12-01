using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace SanguophageLords;

// The tomb: a formal burial chamber for the lair's honoured dead. Two of them open off the
// processional's long sides, so one faces the other across the main hall.
//
// Layout in the room's local frame (right -wall..wall, forward -deep..deep), for the seven to
// nine cells across the def gives it:
//   right 0, +-1   red carpet runner from the door to the foot of the stele, the walking
//                  aisle; the lair's scarlet is kept for its spine and its master
//   right +-2      burgundy carpet edging, only in the nine-wide rooms (seven-wide ones have
//                  no spare cell for it between the aisle and the sarcophagi)
//   right +-wall   sarcophagi lying across the side rows (two cells long, so they take
//                  right wall-1..wall), heads to the wall, one every second cell, blood torches
//                  standing in every other gap against the wall
//   far wall       a grand stele filling the end of the aisle (right -1..1, the last three
//                  rows) on bare floor, a torch in each far corner
// Stele and sarcophagi are the lair's own stone, unpainted: these are the household's dead,
// and the scarlet is kept for the founder in the mausoleum. A few hold a desiccated corpse
// (LairBurial.TryInter), one at the least; most are empty.
//
// Facing and footprints. A sarcophagus is 1x2 and rotatable; LairRoom.TrySpawnOver is given
// the pair of cells it should cover and finds the centre itself. The head end is assumed to be
// the end the rotation points to (not verifiable here: the art ships in the game's asset
// bundles).
public class LairRoomWorker_Tomb : LairRoomWorker
{
    private const float BodyChance = 0.3f;
    private const int MaxBodies = 3;

    public override void Fill(LairRoom room)
    {
        LairStyle style = room.Style;
        int wall = room.HalfAcross;
        int deep = room.HalfDeep;

        // The focal piece. A room too short for the stele (or one with a door in its far wall)
        // gets an ornament at the aisle's end instead.
        Thing stele = room.TrySpawnOver(ThingDefOf.SteleGrand, -1, deep - 2, 1, deep, Rot4.North);
        if (stele == null)
        {
            room.TrySpawnOrnament(room.DrawOrnament(SL_LairDefOf.SculptureLarge), 0, deep, Rot4.North, style.Paint(1));
        }

        int aisleEnd = stele != null ? deep - 3 : deep;
        if (wall >= 4)
        {
            room.Floor(style.Carpet(2), (right, forward) => Math.Abs(right) == 2);
        }
        room.Floor(style.Carpet(1), (right, forward) => Math.Abs(right) <= 1 && forward <= aisleEnd);

        int bodies = 0;
        var empty = new List<Thing>();
        int gap = 0;
        for (int forward = -deep + 2; forward <= deep - 2; forward += 2, gap++)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                Rot4 head = side > 0 ? Rot4.East : Rot4.West;
                Thing sarcophagus = room.TrySpawnOver(ThingDefOf.Sarcophagus, side * wall, forward, side * (wall - 1), forward, head);
                if (sarcophagus == null)
                {
                    continue;
                }
                if (bodies < MaxBodies && Rand.Chance(BodyChance) && LairBurial.TryInter(room, sarcophagus))
                {
                    bodies++;
                }
                else
                {
                    empty.Add(sarcophagus);
                }
            }
            if (gap % 2 == 0 && forward + 1 < deep)
            {
                room.TryTorch(room.At(wall, forward + 1));
                room.TryTorch(room.At(-wall, forward + 1));
            }
        }
        if (bodies == 0 && empty.Count > 0)
        {
            LairBurial.TryInter(room, empty.RandomElement());
        }
        room.TryTorch(room.At(wall, deep));
        room.TryTorch(room.At(-wall, deep));
    }
}
