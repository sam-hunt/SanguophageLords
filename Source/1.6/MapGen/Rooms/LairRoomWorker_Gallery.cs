using System;
using RimWorld;
using Verse;

namespace SanguophageLords;

// The gallery: the vanity of immortals, a long narrow hall of sculpture. Art is the room's
// loot, but a modest hoard: a few thousand silver for the whole hall.
//
// Layout in the room's local frame (right -3..3, forward -deep..deep):
//   right 0, +-1   scarlet carpet runner the length of the hall, the viewing aisle
//   right +-3      the sculpture bays against the walls, in mirrored pairs, one cell between
//                  bays, small and large by turns from the door inward, as many as fit before
//                  the far wall
//   gap cells      a blood torch after every small bay
//   far wall       one large sculpture on the centre line, of excellent make and painted in
//                  the layout's strongest accent, at the end of the runner with a torch
//                  either side of it. A one-cell piece because the hall is an odd number of
//                  cells wide: the 2x2 grand sculpture cannot stand on its centre line, and
//                  half a cell off it shows against a three-cell runner.
// A short hall simply ends the sequence earlier.
//
// Value. Market value of a stone building here is (cost units x block value + work x 0.0036)
// x quality factor, the stone's own value factor not applying (StatWorker_MarketValue). Blocks
// are worth 0.9 each, and the work is the def's WorkToMake times the blocks' WorkToMake factor
// (1.3 for granite, limestone and slate; 1.1 sandstone; 1.15 marble). At the factor 1.3:
//   small sculpture    50 blocks, 18000 work     45 + 84.24 = 129.24
//   large sculpture   100 blocks, 30000 work     90 + 140.4 = 230.40
// The largest hall (15 deep) holds six bays, three pairs of each size, and the far piece:
//   bays   6 x 129.24 + 6 x 230.40 = 2157.84 at normal quality, 2697.3 at good (x1.25)
//   far    230.40 x 1.5 (excellent) = 345.6
//   total  2503 to 3043 in granite; sandstone's lighter work gives 2264 to 2751.
// Bays are normal or good and the far piece excellent, so quality never moves the total out
// of that band. Shorter halls hold fewer bays and are worth less.
public class LairRoomWorker_Gallery : LairRoomWorker
{
    public override void Fill(LairRoom room)
    {
        LairStyle style = room.Style;
        int wall = room.HalfAcross;
        int deep = room.HalfDeep;
        room.Floor(style.Carpet(0), (across, along) => Math.Abs(across) <= 1);

        int forward = -deep + 2;
        int limit = deep - 2;
        for (int i = 0; forward <= limit; i++, forward += 2)
        {
            QualityCategory quality = Rand.Chance(0.5f) ? QualityCategory.Normal : QualityCategory.Good;
            if (i % 2 == 0)
            {
                room.TrySpawnPair(SL_LairDefOf.SculptureSmall, wall, forward, Rot4.North, paint: style.Paint(2), quality: quality);
                room.TryTorch(room.At(wall, forward + 1));
                room.TryTorch(room.At(-wall, forward + 1));
            }
            else
            {
                room.TrySpawnPair(SL_LairDefOf.SculptureLarge, wall, forward, Rot4.North, paint: style.Paint(1), quality: quality);
            }
        }

        room.TrySpawn(SL_LairDefOf.SculptureLarge, 0, deep, Rot4.North, paint: style.Paint(0), quality: QualityCategory.Excellent);
        room.TryTorch(room.At(2, deep));
        room.TryTorch(room.At(-2, deep));
    }
}
