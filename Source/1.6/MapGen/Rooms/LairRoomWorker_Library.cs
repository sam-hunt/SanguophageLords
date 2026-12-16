using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace SanguophageLords;

// The library: the centuries-old minds of the lair keep their reading here. A reading table
// under a round of carpet, ringed by chairs, with an ornament (a large sculpture at most) on the far wall between
// two blood torches, and bookcases and potted roses by turns along every wall that is left.
// The books are the room's loot. Five are books to keep: two fine ones, a schematic of
// deathrest and a sanguophage tome, then a map to a quest site when Odyssey is active, and
// ordinary novels, textbooks and schematics for the rest. Around them the shelves are filled
// out with ancient tomes, which are worth a little research each and crumble as they are read.
//
// Layout in the room's local frame (right R, forward F, centre 0,0):
//   far wall      the ornament at R 0, a torch either side of it
//   near wall     a torch either side of the entrance, which is at R 0
//   side walls    a torch at F 0 on each
//   centre        3x3 table (R,F -1..1), chairs at (+-1,-2), (+-1,+2) and (+-2,0), facing it
//   carpet        three concentric rounds, the brightest under the table
//   everywhere else along the walls: bookcases and roses, in whatever stretches of wall the
//   above leave
// Bookcases are not placed from coordinates. WallSideCells names every free floor cell with a
// wall beside it and the map direction of that wall; cells sharing a wall direction and a
// distance from the room's centre line form a run, and each run is cut, from the end nearest
// the centre line, into a rhythm of a two-cell case, a potted rose and a bare cell; a cell
// that cannot start a case takes a rose instead. That is what makes the cases follow an
// octagon's stepped corners, and it needs no knowledge of the room's size or shape. Cases
// face away from the wall.
//
// There are never more than MaxCases cases, which with a few tomes in each is what bounds the
// room's reward. The rhythm above usually fits more, so the surplus is taken back out, evenly
// round the walls and in mirrored pairs so the room keeps its symmetry, and a potted rose
// stands where each one was (ThinCases).
//
// Rooms 13 across and deep have a centre more than 6.9 cells from any wall, so they get four
// columns at (+-3,+-3), outside the ring of chairs. Smaller rooms are all within reach of a
// wall and have none. The five books to keep are spread round-robin over the cases in the
// order placed, then every case gets its ancient tomes, so no case stands empty and none is
// full (a case holds ten).
//
// The deathrest schematic is this mod's own book def (1.6/Defs/ThingDefs/DeathrestSchematic.xml),
// a schematic that can only be about the Deathrest project. Its def can only promise that
// while the project is unfinished (see its header), so a player who has already researched
// deathrest gets an ordinary fine schematic in its place.
//
// The sanguophage tome and the ancient tome are this mod's own too (SanguophageTome.xml and
// AncientTome.xml beside it, whose headers carry their numbers). The map is Odyssey's Map:
// a book that gives its reader a quest, drawn as the book is made from every quest script
// with givenBy Reading (BookOutcomeDoer_GiveQuest). Without Odyssey that doer does nothing
// and the def is absent, so the slot holds an ordinary book.
//
// Ancient tomes swing hard with quality (AncientTome.xml), and here most of them are poor:
// TomeQualityWeights is the roll, awful to legendary. Three in five are awful or poor, about
// one in fifteen excellent or better.
public class LairRoomWorker_Library : LairRoomWorker
{
    private const int BookCount = 5;
    private const int MaxCases = 8;
    private static readonly IntRange TomesPerCase = new IntRange(2, 4);
    private static readonly float[] TomeQualityWeights = { 30f, 30f, 22f, 11f, 5f, 1.5f, 0.5f };

    public override void Fill(LairRoom room)
    {
        int halfAcross = room.HalfAcross;
        int halfDeep = room.HalfDeep;
        LairStyle style = room.Style;

        int rim = Math.Min(halfAcross, halfDeep) - 1;
        room.Floor(style.Carpet(2), (right, forward) => (right * right) + (forward * forward) <= (rim * rim) + 1);
        room.Floor(style.Carpet(1), (right, forward) => (right * right) + (forward * forward) <= ((rim - 1) * (rim - 1)) + 2);
        room.Floor(style.Carpet(0), (right, forward) => (right * right) + (forward * forward) <= 6);

        room.TrySpawnOrnament(room.DrawOrnament(SL_LairDefOf.SculptureLarge), 0, halfDeep, Rot4.South, style.Paint(0));
        foreach (int side in new[] { -1, 1 })
        {
            room.TryTorch(room.At(side, halfDeep));
            room.TryTorch(room.At(side, -halfDeep));
            room.TryTorch(room.At(side * halfAcross, 0));
        }

        if (halfAcross >= 6 && halfDeep >= 6)
        {
            room.TrySpawnPair(ThingDefOf.Column, 3, 3, Rot4.North, paint: style.WallPaint);
            room.TrySpawnPair(ThingDefOf.Column, 3, -3, Rot4.North, paint: style.WallPaint);
        }

        List<Building_Bookcase> cases = PlaceCases(room);
        ThinCases(room, cases, MaxCases);

        room.TrySpawnOver(SL_LairDefOf.Table3x3c, -1, -1, 1, 1, Rot4.North, room.StoneOrSteel(SL_LairDefOf.Table3x3c), style.Paint(2));
        ThingDef chair = ThingDefOf.DiningChair;
        ThingDef chairStuff = room.StoneOrSteel(chair);
        foreach (int side in new[] { -1, 1 })
        {
            room.TrySpawnOver(chair, side, -2, side, -2, Rot4.North, chairStuff, style.Paint(0));
            room.TrySpawnOver(chair, side, 2, side, 2, Rot4.South, chairStuff, style.Paint(0));
        }
        room.TrySpawnOver(chair, 2, 0, 2, 0, Rot4.West, chairStuff, style.Paint(0));
        room.TrySpawnOver(chair, -2, 0, -2, 0, Rot4.East, chairStuff, style.Paint(0));

        Stock(cases);
    }

    // One stretch of wall: the cells beside it keyed by their position along it, and the map
    // direction of the wall they share.
    private sealed class Run
    {
        public Rot4 WallSide;
        public readonly SortedDictionary<int, IntVec3> Cells = new SortedDictionary<int, IntVec3>();
    }

    private static List<Building_Bookcase> PlaceCases(LairRoom room)
    {
        var runs = new Dictionary<int, Run>();
        foreach (KeyValuePair<IntVec3, Rot4> side in room.WallSideCells())
        {
            room.Local(side.Key, out int right, out int forward);
            // Walls running across the room (local north and south) are measured along R,
            // the side walls along F; the other coordinate says which step of the outline.
            bool across = room.Turn(Rot4.North) == side.Value || room.Turn(Rot4.South) == side.Value;
            int along = across ? right : forward;
            int perp = across ? forward : right;
            int key = (side.Value.AsInt * 1000) + perp + 500;
            if (!runs.TryGetValue(key, out Run run))
            {
                run = new Run { WallSide = side.Value };
                runs[key] = run;
            }
            run.Cells[along] = side.Key;
        }

        var cases = new List<Building_Bookcase>();
        ColorDef paint = room.Style.Paint(1);
        foreach (Run run in runs.Values)
        {
            var chunk = new List<IntVec3>();
            int previous = int.MinValue;
            foreach (KeyValuePair<int, IntVec3> cell in run.Cells)
            {
                if (chunk.Count > 0 && cell.Key != previous + 1)
                {
                    FillChunk(room, chunk, run.WallSide, paint, cases);
                    chunk.Clear();
                }
                chunk.Add(cell.Value);
                previous = cell.Key;
            }
            FillChunk(room, chunk, run.WallSide, paint, cases);
        }
        return cases;
    }

    // Cuts a stretch of consecutive wall cells, ordered by position along the wall, into the
    // wall's rhythm: a two-cell case, a potted rose, a bare cell. Cells on the negative side
    // of the centre line are cut from their upper end, so both halves of a wall start at the
    // centre and mirror each other.
    private static void FillChunk(LairRoom room, List<IntVec3> chunk, Rot4 wallSide, ColorDef paint, List<Building_Bookcase> cases)
    {
        if (chunk.Count == 0)
        {
            return;
        }
        room.Local(chunk[0], out int right, out int forward);
        bool across = room.Turn(Rot4.North) == wallSide || room.Turn(Rot4.South) == wallSide;
        bool fromEnd = (across ? right : forward) < 0;
        if (fromEnd)
        {
            chunk.Reverse();
        }
        Rot4 face = wallSide.Opposite;
        int i = 0;
        while (i < chunk.Count)
        {
            Thing placed = null;
            if (i + 1 < chunk.Count)
            {
                placed = room.TrySpawnOver(SL_LairDefOf.Bookcase, CellRect.FromLimits(chunk[i], chunk[i + 1]), face, room.StoneOrSteel(SL_LairDefOf.Bookcase), paint);
            }
            if (placed is Building_Bookcase bookcase)
            {
                cases.Add(bookcase);
                i += 2;
            }
            if (i < chunk.Count)
            {
                room.TryPottedRose(chunk[i]);
            }
            i += 2;
        }
    }

    // Takes surplus cases back out until no more than the limit are left. Cases are grouped
    // with their mirror image across the centre line (the footprint's doubled local centre,
    // sign of the right coordinate dropped), and whole groups are kept or removed, spaced
    // evenly through the order they were placed in, which runs wall by wall round the room.
    private static void ThinCases(LairRoom room, List<Building_Bookcase> cases, int limit)
    {
        if (cases.Count <= limit)
        {
            return;
        }
        var groups = new List<List<Building_Bookcase>>();
        var byKey = new Dictionary<IntVec2, List<Building_Bookcase>>();
        foreach (Building_Bookcase bookcase in cases)
        {
            CellRect rect = bookcase.OccupiedRect();
            room.Local(new IntVec3(rect.minX, 0, rect.minZ), out int right1, out int forward1);
            room.Local(new IntVec3(rect.maxX, 0, rect.maxZ), out int right2, out int forward2);
            var key = new IntVec2(Math.Abs(right1 + right2), forward1 + forward2);
            if (!byKey.TryGetValue(key, out List<Building_Bookcase> group))
            {
                group = new List<Building_Bookcase>();
                byKey[key] = group;
                groups.Add(group);
            }
            group.Add(bookcase);
        }
        int total = cases.Count;
        int seen = 0;
        int kept = 0;
        foreach (List<Building_Bookcase> group in groups)
        {
            seen += group.Count;
            if (kept + group.Count <= Math.Round((float)seen * limit / total))
            {
                kept += group.Count;
                continue;
            }
            foreach (Building_Bookcase bookcase in group)
            {
                IntVec3 inner = InnerCell(room, bookcase.OccupiedRect());
                cases.Remove(bookcase);
                room.Remove(bookcase);
                room.TryPottedRose(inner);
            }
        }
    }

    // The cell of a footprint nearest the room's centre line, then nearest the entrance: the
    // same cell on both sides of the room, so the roses that replace a mirrored pair of cases
    // mirror each other too.
    private static IntVec3 InnerCell(LairRoom room, CellRect rect)
    {
        IntVec3 best = IntVec3.Invalid;
        int bestRight = int.MaxValue;
        int bestForward = int.MaxValue;
        foreach (IntVec3 c in rect)
        {
            room.Local(c, out int right, out int forward);
            right = Math.Abs(right);
            if (right < bestRight || (right == bestRight && forward < bestForward))
            {
                best = c;
                bestRight = right;
                bestForward = forward;
            }
        }
        return best;
    }

    // Books are made the way the game's own bookcase fill does, and added to the case's
    // container; none are left loose on the floor. The first two are the fine ones, the third
    // the map.
    private static void Stock(List<Building_Bookcase> cases)
    {
        if (cases.Count == 0)
        {
            return;
        }
        for (int i = 0; i < BookCount; i++)
        {
            Shelve(cases[i % cases.Count], MakeKeeper(i));
        }
        foreach (Building_Bookcase bookcase in cases)
        {
            int tomes = Math.Min(TomesPerCase.RandomInRange, bookcase.MaximumBooks - bookcase.HeldBooks.Count);
            for (int i = 0; i < tomes; i++)
            {
                Shelve(bookcase, MakeAncientTome());
            }
        }
    }

    private static void Shelve(Building_Bookcase bookcase, Book book)
    {
        if (book != null && !bookcase.GetDirectlyHeldThings().TryAdd(book))
        {
            book.Destroy();
        }
    }

    private static Book MakeKeeper(int index)
    {
        switch (index)
        {
            case 0:
                return BookUtility.MakeBook(FineBookDef(), ArtGenerationContext.Outsider, QualityGenerator.Reward);
            case 1:
                return BookUtility.MakeBook(SL_DefOf.SL_SanguophageTome, ArtGenerationContext.Outsider, QualityGenerator.Reward);
            case 2 when ModsConfig.OdysseyActive && ThingDefOf.Map != null:
                return BookUtility.MakeBook(ThingDefOf.Map, ArtGenerationContext.Outsider);
            default:
                return BookUtility.MakeBook(PickBookDef(), ArtGenerationContext.Outsider, QualityGenerator.BaseGen);
        }
    }

    // BookUtility.MakeBook with the quality chosen here rather than by a QualityGenerator.
    // Setting the quality is what generates the book (Book.PostQualitySet).
    private static Book MakeAncientTome()
    {
        Thing tome = ThingMaker.MakeThing(SL_DefOf.SL_AncientTome);
        QualityCategory quality = QualityUtility.AllQualityCategories.RandomElementByWeight(q => TomeQualityWeights[(int)q]);
        tome.TryGetComp<CompQuality>()?.SetQuality(quality, ArtGenerationContext.Outsider);
        return tome as Book;
    }

    private static ThingDef FineBookDef()
    {
        return SL_LairDefOf.Deathrest.IsFinished ? ThingDefOf.Schematic : SL_DefOf.SL_DeathrestSchematic;
    }

    // Mostly novels and textbooks, the odd schematic.
    private static ThingDef PickBookDef()
    {
        float roll = Rand.Value;
        if (roll < 0.45f)
        {
            return ThingDefOf.Novel;
        }
        return roll < 0.9f ? ThingDefOf.TextBook : ThingDefOf.Schematic;
    }
}
