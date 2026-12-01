using System;
using RimWorld;
using Verse;

namespace SanguophageLords;

// The forecourt: the strip of paving under the lair's facade, across the river from the
// stairwell hall. With the gate arch in the facade behind it, this is the lair's face, the
// "ominous entranceway" a visitor sees from the far bank.
//
// The room has no walls of its own; in its local frame the facade is the far side (positive
// forward) and the cavern the near side. The middle three cells are the causeway's line to
// the gate and stay clear; LairApproach carpets the last two of them before the gate.
//   - A large stele either side of the gate, hard against the facade and two cells clear of
//     the gate's carpet: the lair's dead named at its door, in the lair's bare stone like the
//     facade behind them. Steles, not sculpture, so the first thing a visitor meets is worth
//     little (about 150 silver each in stone, where a grand sculpture is 850).
//   - A blood torch on the gate side of each stele, hard against it, and one toward each end
//     of the facade.
//   - A row of columns along the open edge facing the river, a colonnade the causeway passes
//     through. They also carry the cavern roof out from the facade.
public class LairRoomWorker_Forecourt : LairRoomWorker
{
    public override void Fill(LairRoom room)
    {
        int back = room.HalfDeep;
        // 2x2 pieces: four and five cells out from the axis, in the two rows by the facade.
        room.TrySpawnOver(ThingDefOf.SteleLarge, 4, back - 1, 5, back, Rot4.South);
        room.TrySpawnOver(ThingDefOf.SteleLarge, -5, back - 1, -4, back, Rot4.South);

        room.TryTorch(room.At(3, back));
        room.TryTorch(room.At(-3, back));
        int end = room.HalfAcross - 2;
        room.TryTorch(room.At(end, back));
        room.TryTorch(room.At(-end, back));

        for (int right = 2; right <= room.HalfAcross; right += 3)
        {
            room.TrySpawnPair(ThingDefOf.Column, right, -back, Rot4.North, paint: room.Style.WallPaint);
        }
    }
}
