using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace SanguophageLords;

// A room worker's handle on one stamped room: where it is, which way it faces, and the tools
// to furnish it. Workers never touch the Map directly for placement; going through here is
// what keeps doorways clear, footprints inside the room and every lair in one style.
//
// The local frame. A room is described as its visitor sees it on walking in: "forward" runs
// from the entrance toward the far wall, "right" is the visitor's right hand, and the origin
// is the room's centre cell (rooms have odd sizes, so there is one). At(right, forward) turns
// local coordinates into a map cell and Turn(rot) a local facing into a map one, with local
// North meaning forward. A worker written in this frame furnishes the room correctly whichever
// way the planner turned it. A room that is the mirror image of a partner across the lair's
// axis has its right hand flipped, so the pair comes out as true mirror images.
public sealed class LairRoom
{
    private readonly HashSet<IntVec3> doorways = new HashSet<IntVec3>();
    private readonly List<Thing> spawned = new List<Thing>();
    private readonly IntVec3 forward;
    private readonly IntVec3 right;
    private readonly Rot4 rightDir;
    private Dictionary<IntVec3, int> insets;

    public LairSite Site { get; }

    public PlanRoom Plan { get; }

    public LairRoomDef Def => (LairRoomDef)Plan.Request.Source;

    public Map Map => Site.Map;

    public LairStyle Style => Site.Style;

    public IntVec3 Center => Plan.Center;

    // The map direction a visitor faces on walking in.
    public Rot4 Forward { get; }

    // Cells from the centre to the side walls and to the entrance/far walls of the room's
    // regular core. At(HalfAcross, 0) is the last floor cell before the right-hand wall.
    public int HalfAcross { get; }

    public int HalfDeep { get; }

    public IReadOnlyList<IntVec3> Cells => Plan.Cells;

    // Everything this room has spawned so far, oldest first.
    public IReadOnlyList<Thing> Spawned => spawned;

    public LairRoom(LairSite site, PlanRoom plan)
    {
        Site = site;
        Plan = plan;
        Forward = plan.EntrySide.Opposite;
        rightDir = plan.MirrorOf >= 0 ? Forward.Rotated(RotationDirection.Counterclockwise) : Forward.Rotated(RotationDirection.Clockwise);
        forward = Forward.FacingCell;
        right = rightDir.FacingCell;
        HalfAcross = (Forward.IsHorizontal ? plan.Bounds.Height : plan.Bounds.Width) / 2;
        HalfDeep = (Forward.IsHorizontal ? plan.Bounds.Width : plan.Bounds.Height) / 2;

        // The two cells inside each opening stay clear, so a door never opens onto furniture.
        foreach (PlanConnection connection in site.Plan.ConnectionsOf(plan))
        {
            IntVec3 inward = connection.To == plan.Id ? connection.Dir.FacingCell : connection.Dir.Opposite.FacingCell;
            foreach (IntVec3 c in connection.Cells)
            {
                doorways.Add(c + inward);
                doorways.Add(c + inward + inward);
            }
        }
    }

    // ----- Frame -----

    public IntVec3 At(int rightward, int forwardward)
    {
        return Center + (right * rightward) + (forward * forwardward);
    }

    // A local facing as a map one: local North looks forward, local East to the right.
    public Rot4 Turn(Rot4 local)
    {
        if (local == Rot4.North)
        {
            return Forward;
        }
        if (local == Rot4.South)
        {
            return Forward.Opposite;
        }
        return local == Rot4.East ? rightDir : rightDir.Opposite;
    }

    public void Local(IntVec3 c, out int rightward, out int forwardward)
    {
        IntVec3 d = c - Center;
        rightward = (d.x * right.x) + (d.z * right.z);
        forwardward = (d.x * forward.x) + (d.z * forward.z);
    }

    // ----- Queries -----

    public bool Contains(IntVec3 c)
    {
        return Site.Plan.RoomIdAt(c) == Plan.Id;
    }

    // One of the cells kept clear inside a door or arch.
    public bool IsDoorway(IntVec3 c)
    {
        return doorways.Contains(c);
    }

    // Floor of this room with nothing standing on it and not reserved for a doorway.
    public bool IsFree(IntVec3 c)
    {
        if (!Contains(c) || doorways.Contains(c))
        {
            return false;
        }
        List<Thing> things = c.GetThingList(Map);
        for (int i = 0; i < things.Count; i++)
        {
            ThingCategory category = things[i].def.category;
            if (category == ThingCategory.Building || category == ThingCategory.Item || category == ThingCategory.Pawn)
            {
                return false;
            }
        }
        return true;
    }

    public bool IsFree(int rightward, int forwardward)
    {
        return IsFree(At(rightward, forwardward));
    }

    // Whether the cell is wall (built or hewn) in the plan. Doors and arches are not.
    public bool IsWall(IntVec3 c)
    {
        return Site.Plan.InBounds(c) && LairPlan.IsWall(Site.Plan[c]);
    }

    // How many cells in from the room's outline a cell is: 0 for floor touching a wall (corner
    // to corner counts), 1 for the next ring in, and so on. Rings of equal inset follow the
    // room's own shape, stepped corners included, which is what concentric carpets and
    // "against the wall" placement want. -1 outside the room.
    public int Inset(IntVec3 c)
    {
        if (insets == null)
        {
            insets = new Dictionary<IntVec3, int>(Plan.Cells.Count);
            var frontier = new Queue<IntVec3>();
            foreach (IntVec3 cell in Plan.Cells)
            {
                for (int i = 0; i < 8; i++)
                {
                    if (!Contains(cell + GenAdj.AdjacentCells[i]))
                    {
                        insets[cell] = 0;
                        frontier.Enqueue(cell);
                        break;
                    }
                }
            }
            while (frontier.Count > 0)
            {
                IntVec3 cell = frontier.Dequeue();
                for (int i = 0; i < 8; i++)
                {
                    IntVec3 n = cell + GenAdj.AdjacentCells[i];
                    if (Contains(n) && !insets.ContainsKey(n))
                    {
                        insets[n] = insets[cell] + 1;
                        frontier.Enqueue(n);
                    }
                }
            }
        }
        return insets.TryGetValue(c, out int inset) ? inset : -1;
    }

    // Free floor cells with a wall directly beside them, each with the map direction of that
    // wall. A cell in a stepped corner comes back once per adjoining wall.
    public IEnumerable<KeyValuePair<IntVec3, Rot4>> WallSideCells()
    {
        foreach (IntVec3 c in Plan.Cells)
        {
            if (!IsFree(c))
            {
                continue;
            }
            for (int i = 0; i < 4; i++)
            {
                var dir = new Rot4(i);
                if (IsWall(c + dir.FacingCell))
                {
                    yield return new KeyValuePair<IntVec3, Rot4>(c, dir);
                }
            }
        }
    }

    // ----- Spawning -----

    // Spawns a building or item at a map cell with a map rotation, in the lair's style, if its
    // whole footprint is free floor of this room. Returns null and spawns nothing otherwise,
    // so a worker can attempt its ideal layout and let tight rooms drop pieces.
    //  stuff: null takes the lair's stone blocks where the def accepts stone, else the def's
    //         default stuff.
    //  paint: applied to paintable buildings only.
    public Thing TrySpawn(ThingDef def, IntVec3 c, Rot4 rot, ThingDef stuff = null, ColorDef paint = null, QualityCategory? quality = null)
    {
        if (def == null)
        {
            return null;
        }
        if (!def.rotatable)
        {
            rot = Rot4.North;
        }
        foreach (IntVec3 cell in GenAdj.OccupiedRect(c, rot, def.size))
        {
            if (!IsFree(cell))
            {
                return null;
            }
        }
        Thing thing = Make(def, stuff, paint, quality);
        GenSpawn.Spawn(thing, c, Map, rot);
        spawned.Add(thing);
        return thing;
    }

    // TrySpawn in the local frame.
    public Thing TrySpawn(ThingDef def, int rightward, int forwardward, Rot4 localRot, ThingDef stuff = null, ColorDef paint = null, QualityCategory? quality = null)
    {
        return TrySpawn(def, At(rightward, forwardward), Turn(localRot), stuff, paint, quality);
    }

    // Spawns a piece so that its footprint is exactly the rectangle between two local cells,
    // facing localRot. This is the way to place anything more than one cell across: where a
    // thing's centre cell falls depends on its size and rotation, its footprint does not.
    // Null (and nothing spawned) when the def cannot cover that rectangle in that rotation.
    public Thing TrySpawnOver(ThingDef def, int right1, int forward1, int right2, int forward2, Rot4 localRot, ThingDef stuff = null, ColorDef paint = null, QualityCategory? quality = null)
    {
        return TrySpawnOver(def, CellRect.FromLimits(At(right1, forward1), At(right2, forward2)), Turn(localRot), stuff, paint, quality);
    }

    // TrySpawnOver for a footprint and facing already in map terms, for a worker that finds its
    // cells on the map (a wall run, a head cell and the direction of its wall) rather than in
    // the local frame. A def that does not rotate is placed unrotated whatever the facing.
    public Thing TrySpawnOver(ThingDef def, CellRect footprint, Rot4 rot, ThingDef stuff = null, ColorDef paint = null, QualityCategory? quality = null)
    {
        if (def == null)
        {
            return null;
        }
        if (!def.rotatable)
        {
            rot = Rot4.North;
        }
        IntVec3 anchor = FootprintAnchor(footprint, rot, def.size);
        return anchor.IsValid ? TrySpawn(def, anchor, rot, stuff, paint, quality) : null;
    }

    // TrySpawnOver on both sides of the room's centre line, the second the mirror image of the
    // first (the footprint reflected, the facing mirrored). The piece at the given coordinates
    // is returned and its mirror comes out in mirrored; either is null when it did not fit.
    // A footprint with no cell off the centre line is spawned once, and mirrored is null.
    public Thing TrySpawnOverPair(ThingDef def, int right1, int forward1, int right2, int forward2, Rot4 localRot, out Thing mirrored, ThingDef stuff = null, ColorDef paint = null, QualityCategory? quality = null)
    {
        Thing thing = TrySpawnOver(def, right1, forward1, right2, forward2, localRot, stuff, paint, quality);
        mirrored = null;
        if (right1 != 0 || right2 != 0)
        {
            Rot4 other = localRot.IsHorizontal ? localRot.Opposite : localRot;
            mirrored = TrySpawnOver(def, -right1, forward1, -right2, forward2, other, stuff, paint, quality);
        }
        return thing;
    }

    // TrySpawnOver for a machine or bench with a user cell: localSide is the side of the
    // footprint the piece is used from, and the rotation is the one that puts the def's
    // interaction cell just beyond that side. Null when the interaction cell would fall
    // outside the room. A def without an interaction cell, or one that does not rotate, has
    // nothing to face by: it is placed as TrySpawnOver does, localSide being its rotation.
    public Thing TrySpawnUsedFrom(ThingDef def, int right1, int forward1, int right2, int forward2, Rot4 localSide, ThingDef stuff = null, ColorDef paint = null, QualityCategory? quality = null)
    {
        if (def == null)
        {
            return null;
        }
        CellRect footprint = CellRect.FromLimits(At(right1, forward1), At(right2, forward2));
        Rot4 side = Turn(localSide);
        if (!def.hasInteractionCell || !def.rotatable)
        {
            return TrySpawnOver(def, footprint, side, stuff, paint, quality);
        }
        for (int i = 0; i < 4; i++)
        {
            var rot = new Rot4(i);
            IntVec3 anchor = FootprintAnchor(footprint, rot, def.size);
            if (!anchor.IsValid)
            {
                continue;
            }
            IntVec3 use = ThingUtility.InteractionCellWhenAt(def, anchor, rot, Map);
            if (UseCellOnSide(footprint, use, side) && Contains(use))
            {
                return TrySpawn(def, anchor, rot, stuff, paint, quality);
            }
        }
        return null;
    }

    // Spawns a piece with its footprint touching one of the room's walls, at the free spot
    // nearest the given cell, unrotated. A spot where one whole side of the footprint lies
    // along the wall is taken before any where it only touches: on the stepped diagonal of an
    // octagon or the curve of a round room a 2x2 piece would otherwise stand corner to the
    // wall and jut into the floor. Null when no wall of the room has space for it.
    public Thing TrySpawnAgainstWall(ThingDef def, IntVec3 near)
    {
        if (def == null)
        {
            return null;
        }
        var wallSide = new List<IntVec3>();
        foreach (KeyValuePair<IntVec3, Rot4> side in WallSideCells())
        {
            wallSide.Add(side.Key);
        }
        List<IntVec3> anchors = WallFlushAnchors(wallSide, def.size, near);
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (IntVec3 anchor in anchors)
            {
                if (HasFlushSide(GenAdj.OccupiedRect(anchor, Rot4.North, def.size), IsWall) != (pass == 0))
                {
                    continue;
                }
                Thing thing = TrySpawn(def, anchor, Rot4.North);
                if (thing != null)
                {
                    return thing;
                }
            }
        }
        return null;
    }

    // Whether every cell just beyond one of a footprint's four sides is wall.
    internal static bool HasFlushSide(CellRect footprint, Func<IntVec3, bool> isWall)
    {
        bool north = true;
        bool south = true;
        bool east = true;
        bool west = true;
        for (int x = footprint.minX; x <= footprint.maxX; x++)
        {
            north &= isWall(new IntVec3(x, 0, footprint.maxZ + 1));
            south &= isWall(new IntVec3(x, 0, footprint.minZ - 1));
        }
        for (int z = footprint.minZ; z <= footprint.maxZ; z++)
        {
            east &= isWall(new IntVec3(footprint.maxX + 1, 0, z));
            west &= isWall(new IntVec3(footprint.minX - 1, 0, z));
        }
        return north || south || east || west;
    }

    // The material for a piece of furniture the lair wants in stone or metal: the lair's
    // stone where the def accepts stone, else steel where it accepts metal, else null (the
    // def's own default). Pass the result as stuff to keep a chair or bed out of wood where it
    // can be: the null default of TrySpawn goes straight from the lair's stone to the def's
    // own stuff, which for most furniture is wood.
    public ThingDef StoneOrSteel(ThingDef def)
    {
        if (def == null || !def.MadeFromStuff)
        {
            return null;
        }
        if (Style.Blocks.stuffProps.CanMake(def))
        {
            return Style.Blocks;
        }
        return ThingDefOf.Steel.stuffProps.CanMake(def) ? ThingDefOf.Steel : null;
    }

    // The anchor cell whose footprint, at the given rotation, is exactly the rectangle; an
    // invalid cell when the size does not match. Where a thing's anchor falls depends on its
    // size and rotation (GenAdj.OccupiedRect), its footprint does not, so the anchor is
    // searched for rather than computed.
    internal static IntVec3 FootprintAnchor(CellRect footprint, Rot4 rot, IntVec2 size)
    {
        foreach (IntVec3 c in footprint)
        {
            if (GenAdj.OccupiedRect(c, rot, size) == footprint)
            {
                return c;
            }
        }
        return IntVec3.Invalid;
    }

    // Whether a user cell lies directly beyond one side of a footprint, level with it.
    internal static bool UseCellOnSide(CellRect footprint, IntVec3 use, Rot4 side)
    {
        switch (side.AsInt)
        {
            case 0:
                return use.z == footprint.maxZ + 1 && use.x >= footprint.minX && use.x <= footprint.maxX;
            case 2:
                return use.z == footprint.minZ - 1 && use.x >= footprint.minX && use.x <= footprint.maxX;
            case 1:
                return use.x == footprint.maxX + 1 && use.z >= footprint.minZ && use.z <= footprint.maxZ;
            default:
                return use.x == footprint.minX - 1 && use.z >= footprint.minZ && use.z <= footprint.maxZ;
        }
    }

    // Every anchor cell, for an unrotated piece of the given size, whose footprint covers one
    // of the wall-side cells, nearest footprint centre to the given cell first and ties by
    // cell, so the order is reproducible.
    internal static List<IntVec3> WallFlushAnchors(IEnumerable<IntVec3> wallSideCells, IntVec2 size, IntVec3 near)
    {
        var anchors = new List<IntVec3>();
        var seen = new HashSet<IntVec3>();
        foreach (IntVec3 cell in wallSideCells)
        {
            for (int dz = -size.z; dz <= size.z; dz++)
            {
                for (int dx = -size.x; dx <= size.x; dx++)
                {
                    IntVec3 c = cell + new IntVec3(dx, 0, dz);
                    if (GenAdj.OccupiedRect(c, Rot4.North, size).Contains(cell) && seen.Add(c))
                    {
                        anchors.Add(c);
                    }
                }
            }
        }
        anchors.Sort((a, b) =>
        {
            int da = DoubledDistanceSquared(GenAdj.OccupiedRect(a, Rot4.North, size), near);
            int db = DoubledDistanceSquared(GenAdj.OccupiedRect(b, Rot4.North, size), near);
            if (da != db)
            {
                return da.CompareTo(db);
            }
            return a.x != b.x ? a.x.CompareTo(b.x) : a.z.CompareTo(b.z);
        });
        return anchors;
    }

    // Squared distance from a footprint's centre to a cell, in half cells so even-sized
    // footprints stay in integers.
    private static int DoubledDistanceSquared(CellRect rect, IntVec3 c)
    {
        int dx = rect.minX + rect.maxX - (2 * c.x);
        int dz = rect.minZ + rect.maxZ - (2 * c.z);
        return (dx * dx) + (dz * dz);
    }

    // The same piece on both sides of the room's centre line, each facing as the mirror image
    // of the other. A piece on the centre line itself is spawned once.
    public void TrySpawnPair(ThingDef def, int rightward, int forwardward, Rot4 localRot, ThingDef stuff = null, ColorDef paint = null, QualityCategory? quality = null)
    {
        TrySpawn(def, rightward, forwardward, localRot, stuff, paint, quality);
        if (rightward != 0)
        {
            Rot4 mirrored = localRot.IsHorizontal ? localRot.Opposite : localRot;
            TrySpawn(def, -rightward, forwardward, mirrored, stuff, paint, quality);
        }
    }

    // Takes back a piece this room spawned, for a worker that thins its own layout after
    // seeing how much of it fitted.
    public void Remove(Thing thing)
    {
        if (spawned.Remove(thing) && !thing.Destroyed)
        {
            thing.Destroy();
        }
    }

    // Builds a thing in the lair's style without placing it.
    public Thing Make(ThingDef def, ThingDef stuff = null, ColorDef paint = null, QualityCategory? quality = null)
    {
        ThingDef madeOf = null;
        if (def.MadeFromStuff)
        {
            madeOf = stuff ?? (Style.Blocks.stuffProps.CanMake(def) ? Style.Blocks : GenStuff.DefaultStuffFor(def));
        }
        Thing thing = ThingMaker.MakeThing(def, madeOf);
        CompQuality compQuality = thing.TryGetComp<CompQuality>();
        if (compQuality != null)
        {
            compQuality.SetQuality(quality ?? QualityUtility.GenerateQualityBaseGen(), ArtGenerationContext.Outsider);
        }
        CompArt compArt = thing.TryGetComp<CompArt>();
        if (compArt != null && !compArt.Active)
        {
            compArt.InitializeArt(ArtGenerationContext.Outsider);
        }
        CompRefuelable refuelable = thing.TryGetComp<CompRefuelable>();
        if (refuelable != null)
        {
            refuelable.Refuel(refuelable.Props.fuelCapacity - refuelable.Fuel);
        }
        if (paint != null && thing is Building building && def.building != null && def.building.paintable)
        {
            building.ChangePaint(paint);
        }
        // With Ideology, whatever the Morbid style has a look for wears it: sculptures,
        // columns, tables, stools, altars and ideograms. A styled piece still takes paint
        // (the style's graphic is tinted with the thing's draw colour), and a style needs no
        // ideoligion to draw. Where the style has several looks for one def it picks by lot.
        if (ModsConfig.IdeologyActive && SL_OptionalRoomDefOf.Morbid != null)
        {
            ThingStyleDef morbid = SL_OptionalRoomDefOf.Morbid.GetStyleForThingDef(def);
            if (morbid != null)
            {
                thing.StyleDef = morbid;
            }
        }
        // Beds and caskets are the lair's own, so its people may use them and the player
        // must claim them. Nothing else is owned: a deathrest building of the lair's faction
        // would bind itself at spawn to any deathrester with capacity to spare, ahead of the
        // deliberate binding the deathrest rooms do.
        if (thing is Building_Bed)
        {
            thing.SetFaction(Site.Faction);
        }
        return thing;
    }

    // A stack of items on a free cell (a shelf cell counts: pass onShelf to allow a cell that
    // already holds a storage building). Forbidden, as loot on a map that is not the
    // player's is everywhere in vanilla.
    public Thing TrySpawnItem(ThingDef def, IntVec3 c, int count = 1, ThingDef stuff = null, bool onShelf = false)
    {
        if (def == null || !Contains(c) || (!onShelf && !IsFree(c)))
        {
            return null;
        }
        Thing thing = ThingMaker.MakeThing(def, def.MadeFromStuff ? stuff ?? GenStuff.DefaultStuffFor(def) : null);
        thing.stackCount = Math.Min(Math.Max(1, count), def.stackLimit);
        CompQuality compQuality = thing.TryGetComp<CompQuality>();
        if (compQuality != null)
        {
            compQuality.SetQuality(QualityUtility.GenerateQualityBaseGen(), ArtGenerationContext.Outsider);
        }
        GenSpawn.Spawn(thing, c, Map);
        thing.SetForbidden(true, warnOnFail: false);
        spawned.Add(thing);
        return thing;
    }

    // ----- Loot -----

    // The loot crates the room's def allows (LairRoomDef.crates), each on its own chance,
    // standing against the wall as near as it can get to one of the room's far corners, the
    // side drawn by lot. Run by the contents step after the worker, so a crate takes wall the
    // furniture left and never displaces a piece of it; a room with no wall to spare gets
    // none. The crate fills itself as it spawns (CompLootSpawn on the def). Returns how many
    // were placed.
    public int TrySpawnCrates()
    {
        int placed = 0;
        foreach (LairCrateOption option in Def.crates)
        {
            if (!Rand.Chance(option.chance))
            {
                continue;
            }
            int side = Rand.Bool ? 1 : -1;
            if (TrySpawnAgainstWall(option.crate, At(side * HalfAcross, HalfDeep)) != null)
            {
                placed++;
            }
        }
        return placed;
    }

    // ----- Doors -----

    // Gives every door of this room to the lair's faction. A door with an owner opens only
    // for a pawn GenAI.MachinesLike(door faction, pawn) accepts (Building_Door.PawnCanOpen),
    // so the lair's people walk through and the player's cannot, and since ordinary jobs path
    // without bashing doors (TraverseParms.For(pawn)), what lies behind is out of reach of the
    // colony's work until the door is broken down or, with the defenders dealt with, claimed.
    // Doors are unowned unless a worker asks: anyone can open them.
    public void OwnDoors()
    {
        foreach (PlanConnection connection in Site.Plan.ConnectionsOf(Plan))
        {
            foreach (IntVec3 c in connection.Cells)
            {
                c.GetDoor(Map)?.SetFaction(Site.Faction);
            }
        }
    }

    // ----- Inhabitants -----
    // Each returns null when the pawn could not be made or placed; workers carry on without.

    // An awake defender standing guard near a cell of this room.
    public Pawn TrySpawnGuard(LairPawnTier tier, IntVec3 near)
    {
        return LairPawns.SpawnGuard(this, tier, near);
    }

    // A defender asleep in one of this room's ordinary beds until the lair is alerted.
    public Pawn TrySpawnSleeper(LairPawnTier tier, Thing bed)
    {
        return LairPawns.SpawnSleeper(this, tier, bed);
    }

    // A sanguophage deathresting in a casket of this room, bound to the deathrest buildings
    // given (the casket itself need not be listed).
    public Pawn TrySpawnDeathrester(LairPawnTier tier, Thing casket, IEnumerable<Thing> boundBuildings)
    {
        return LairPawns.SpawnDeathrester(this, tier, casket, boundBuildings);
    }

    // A captive kept for blood, in the given bed (may be null) or standing near the cell.
    public Pawn TrySpawnPrisoner(Thing bed, IntVec3 near)
    {
        return LairPawns.SpawnPrisoner(this, bed, near);
    }

    // ----- Floors -----

    // Changes the floor of every cell of the room the test picks, given the cell's local
    // coordinates. A null terrain does nothing.
    public void Floor(TerrainDef terrain, Func<int, int, bool> where)
    {
        if (terrain == null)
        {
            return;
        }
        foreach (IntVec3 c in Plan.Cells)
        {
            Local(c, out int rightward, out int forwardward);
            if (where(rightward, forwardward))
            {
                Map.terrainGrid.SetTerrain(c, terrain);
            }
        }
    }

    // Changes the floor of the band of cells whose Inset lies in the given range: a ring that
    // follows the room's outline.
    public void FloorRing(TerrainDef terrain, int insetFrom, int insetTo)
    {
        if (terrain == null)
        {
            return;
        }
        foreach (IntVec3 c in Plan.Cells)
        {
            int inset = Inset(c);
            if (inset >= insetFrom && inset <= insetTo)
            {
                Map.terrainGrid.SetTerrain(c, terrain);
            }
        }
    }

    // How far a local cell is from the centre, measured in the room's own shape: straight-line
    // distance in a round room, the larger coordinate in a rectangular one, and in an octagon
    // the measure whose level lines are octagons parallel to the walls. Cells of equal Reach
    // therefore trace the room's outline at any distance from the centre.
    public float Reach(int rightward, int forwardward)
    {
        int r = Math.Abs(rightward);
        int f = Math.Abs(forwardward);
        switch (Plan.Shape)
        {
            case RoomShapeKind.Round:
                return (float)Math.Sqrt((r * r) + (f * f));
            case RoomShapeKind.Octagon:
                // The planner cuts octagon corners by about 0.28 of the width, which puts the
                // diagonal walls at this multiple of the distance to the straight ones.
                return Math.Max(Math.Max(r, f), (r + f) / 1.42f);
            default:
                return Math.Max(r, f);
        }
    }

    // Changes the floor of the band of cells whose Reach lies in [from, to): a ring concentric
    // with the room and parallel to its walls, at a fixed distance from the centre. Use this
    // for a ring around a centrepiece and FloorRing for a border measured from the walls.
    public void FloorBand(TerrainDef terrain, float from, float to)
    {
        Floor(terrain, (rightward, forwardward) =>
        {
            float reach = Reach(rightward, forwardward);
            return reach >= from && reach < to;
        });
    }

    // ----- Ornament -----

    // An ornament is one of four kinds, drawn by lot so no two lairs dress their rooms alike:
    // a sculpture, a potted rose, an urn of the lair's stone or, with Ideology, a skullspike
    // (whose share goes to the sculpture without it). Every ornamental sculpture
    // in the lair goes through the lot, small or large, except the pieces a room is about
    // (the gate's, the gallery's): a worker names the sculpture it would like and takes what
    // the lot gives.

    // Draws the kind for one ornament or one matched set of them: the sculpture given, a
    // plant pot, an urn or a skullspike.
    public ThingDef DrawOrnament(ThingDef sculpture)
    {
        float lot = Rand.Value;
        if (lot < 0.3f)
        {
            return SL_LairDefOf.PlantPot;
        }
        if (lot < 0.5f)
        {
            return ThingDefOf.Urn;
        }
        return lot < 0.75f && ModsConfig.IdeologyActive ? ThingDefOf.Skullspike : sculpture;
    }

    // Places an ornament of a drawn kind. The paint is for a sculpture; the other kinds keep
    // their own colours (an urn the lair's bare stone, TrySpawn's default).
    public Thing TrySpawnOrnament(ThingDef kind, int rightward, int forwardward, Rot4 localRot, ColorDef paint = null)
    {
        if (kind == SL_LairDefOf.PlantPot)
        {
            return TryPottedRose(At(rightward, forwardward));
        }
        if (kind == ThingDefOf.Skullspike)
        {
            return TrySpawn(kind, rightward, forwardward, localRot, ThingDefOf.Steel);
        }
        return TrySpawn(kind, rightward, forwardward, localRot, paint: paint);
    }

    // A pair of ornaments mirrored about the room's centre line, both of one kind. sculpture
    // is the piece the pair is when the lot falls on sculpture: null for a small one.
    public void TrySpawnOrnamentPair(int rightward, int forwardward, Rot4 localRot, ColorDef paint = null, ThingDef sculpture = null)
    {
        ThingDef kind = DrawOrnament(sculpture ?? SL_LairDefOf.SculptureSmall);
        TrySpawnOrnament(kind, rightward, forwardward, localRot, paint);
        if (rightward != 0)
        {
            Rot4 mirrored = localRot.IsHorizontal ? localRot.Opposite : localRot;
            TrySpawnOrnament(kind, -rightward, forwardward, mirrored, paint);
        }
    }

    // A plant pot of the lair's stone with a rose in bloom. The pot is set to roses, so a
    // player who claims it keeps the same flower. Engine fact: a rose dies after 450000
    // ticks without light enough to grow by (Plant.TickLong, dieIfNoSunlight), so a pot out
    // of a torch's reach, or left after the torches burn down, withers in about a week.
    public Thing TryPottedRose(IntVec3 c)
    {
        Thing pot = TrySpawn(SL_LairDefOf.PlantPot, c, Rot4.North);
        if (pot == null)
        {
            return null;
        }
        if (pot is Building_PlantGrower grower)
        {
            grower.SetPlantDefToGrow(SL_LairDefOf.Plant_Rose);
        }
        var rose = (Plant)GenSpawn.Spawn(SL_LairDefOf.Plant_Rose, c, Map);
        rose.Growth = 1f;
        return pot;
    }

    // ----- Light -----

    // A blood torch lights the floor out to eight cells from it, whatever stands between
    // short of a wall (measured on the glow grid by the harness: a column casts no shadow).
    private const int TorchReach = 8;

    // Two torches closer than this in one room add little but clutter. TryTorch refuses a
    // cell nearer than this to a torch the room already has, which lets a worker ask for
    // torches wherever its layout suggests them and still end up with only as many as the
    // room needs.
    private const int TorchGap = 8;

    // EnsureLit adds a torch only where it brings at least this many dark cells into the
    // light: a few dim cells in a corner are not worth a torch.
    private const int MinCellsLitByExtraTorch = 4;

    // A blood torch, or null where it does not fit or would stand within TorchGap of another
    // of this room's torches. The torch's mirror image across the centre line does not count,
    // so a pair flanking the axis always comes out whole. A worker that places a deliberate
    // group closer together than the gap (the sanctum's inner four) passes spaced: false.
    public Thing TryTorch(IntVec3 c, bool spaced = true)
    {
        Local(c, out int rightward, out int forwardward);
        IntVec3 twin = At(-rightward, forwardward);
        for (int i = 0; spaced && i < spawned.Count; i++)
        {
            Thing other = spawned[i];
            if (other.def != ThingDefOf.SanguphageMeetingTorch || other.Position == twin)
            {
                continue;
            }
            if (Math.Abs(other.Position.x - c.x) < TorchGap && Math.Abs(other.Position.z - c.z) < TorchGap)
            {
                return null;
            }
        }
        return TrySpawn(ThingDefOf.SanguphageMeetingTorch, c, Rot4.North);
    }

    // Blood torches standing against the walls, mirrored about the room's centre line and no
    // closer together than the spacing (or TorchGap, when that is wider). Cells in front of
    // doorways are never used.
    public void TorchesAlongWalls(int spacing)
    {
        spacing = Math.Max(spacing, TorchGap);
        var placed = new List<IntVec3>();
        foreach (Thing thing in spawned)
        {
            if (thing.def == ThingDefOf.SanguphageMeetingTorch)
            {
                placed.Add(thing.Position);
            }
        }
        var candidates = new List<IntVec3>();
        foreach (KeyValuePair<IntVec3, Rot4> side in WallSideCells())
        {
            Local(side.Key, out int rightward, out _);
            if (rightward >= 0 && !candidates.Contains(side.Key))
            {
                candidates.Add(side.Key);
            }
        }
        // Far wall first, then outward from the centre line: the far wall's torches frame
        // whatever the room is about.
        candidates.Sort((a, b) =>
        {
            Local(a, out int ar, out int af);
            Local(b, out int br, out int bf);
            return af != bf ? bf.CompareTo(af) : ar.CompareTo(br);
        });
        foreach (IntVec3 c in candidates)
        {
            Local(c, out int rightward, out int forwardward);
            IntVec3 twin = At(-rightward, forwardward);
            if (!FarFrom(c, placed, spacing) || !FarFrom(twin, placed, spacing))
            {
                continue;
            }
            // A torch on the centre line would stand in the middle of the far wall, where the
            // room's focal piece goes; the pair either side of it reads better.
            if (rightward == 0 || !IsFree(twin) || TryTorch(c) == null)
            {
                continue;
            }
            placed.Add(c);
            if (TryTorch(twin) != null)
            {
                placed.Add(twin);
            }
        }
    }

    private static bool FarFrom(IntVec3 c, List<IntVec3> others, int spacing)
    {
        for (int i = 0; i < others.Count; i++)
        {
            if (Math.Abs(others[i].x - c.x) < spacing && Math.Abs(others[i].z - c.z) < spacing)
            {
                return false;
            }
        }
        return true;
    }

    // ----- Safety nets, run by the contents step after every worker -----
    // In the order the step runs them: light, then walkability (which may take a torch back
    // off a cell it blocked), then roof support.

    // Every doorway of the room must be able to reach every other across its floor. If a
    // worker's furniture cut one off, the most recently placed pieces are removed until the
    // room is walkable again. Returns how many pieces had to go.
    public int EnsureWalkable()
    {
        int removed = 0;
        while (!DoorwaysConnected())
        {
            int last = spawned.FindLastIndex(t => !t.Destroyed && t.def.passability != Traversability.Standable);
            if (last < 0)
            {
                break;
            }
            spawned[last].Destroy();
            spawned.RemoveAt(last);
            removed++;
        }
        return removed;
    }

    private bool DoorwaysConnected()
    {
        IntVec3 start = IntVec3.Invalid;
        foreach (IntVec3 c in doorways)
        {
            if (Contains(c) && c.Walkable(Map))
            {
                start = c;
                break;
            }
        }
        if (!start.IsValid)
        {
            return true;
        }
        var reached = new HashSet<IntVec3> { start };
        var frontier = new Queue<IntVec3>();
        frontier.Enqueue(start);
        while (frontier.Count > 0)
        {
            IntVec3 c = frontier.Dequeue();
            for (int i = 0; i < 4; i++)
            {
                IntVec3 n = c + GenAdj.CardinalDirections[i];
                if (Contains(n) && n.Walkable(Map) && reached.Add(n))
                {
                    frontier.Enqueue(n);
                }
            }
        }
        foreach (IntVec3 c in doorways)
        {
            if (Contains(c) && !reached.Contains(c))
            {
                return false;
            }
        }
        return true;
    }

    // No stretch of the room's floor should lie beyond the reach of its torches. While a
    // torch against a wall would bring enough dark floor into the light, one goes on the
    // free wall-side cell that lights the most of it, and on that cell's mirror image.
    // Returns how many torches were added. It does nothing for a room whose def keeps it dark
    // (LairRoomDef.keepDark), for a one-wide corridor, which a torch would block, or for floor
    // no wall-side cell can reach: a worker with a room that deep lights its middle itself.
    public int EnsureLit()
    {
        if (Def.keepDark || (Plan.Role == PlanRole.Corridor && HalfAcross < 1))
        {
            return 0;
        }
        var dark = new HashSet<IntVec3>(Plan.Cells);
        foreach (Thing thing in spawned)
        {
            if (thing.def == ThingDefOf.SanguphageMeetingTorch && !thing.Destroyed)
            {
                dark.RemoveWhere(c => InTorchReach(thing.Position, c));
            }
        }
        int added = 0;
        for (int guard = 0; guard < 8 && dark.Count >= MinCellsLitByExtraTorch; guard++)
        {
            IntVec3 best = IntVec3.Invalid;
            IntVec3 bestTwin = IntVec3.Invalid;
            int bestGain = 0;
            foreach (KeyValuePair<IntVec3, Rot4> side in WallSideCells())
            {
                IntVec3 c = side.Key;
                Local(c, out int rightward, out int forwardward);
                IntVec3 twin = At(-rightward, forwardward);
                bool pair = rightward != 0 && IsFree(twin);
                int gain = 0;
                foreach (IntVec3 d in dark)
                {
                    if (InTorchReach(c, d) || (pair && InTorchReach(twin, d)))
                    {
                        gain++;
                    }
                }
                if (gain > bestGain)
                {
                    best = c;
                    bestTwin = pair ? twin : IntVec3.Invalid;
                    bestGain = gain;
                }
            }
            if (bestGain < MinCellsLitByExtraTorch)
            {
                break;
            }
            foreach (IntVec3 c in new[] { best, bestTwin })
            {
                if (c.IsValid && TryTorch(c, spaced: false) != null)
                {
                    dark.RemoveWhere(d => InTorchReach(c, d));
                    added++;
                }
            }
        }
        return added;
    }

    private static bool InTorchReach(IntVec3 torch, IntVec3 c)
    {
        return (torch - c).LengthHorizontalSquared <= TorchReach * TorchReach;
    }

    // Thick rock roof falls where it is too far from anything that holds it up, the moment a
    // nearby wall is lost. While any cell of the room is out of reach of a wall or column, a
    // column goes on the free cell nearest the worst-placed one (and on its mirror image, to
    // keep the room symmetric). Returns how many columns were added; a well-designed worker
    // leaves this nothing to do.
    public int EnsureRoofSupport()
    {
        int added = 0;
        for (int guard = 0; guard < 16; guard++)
        {
            IntVec3 worst = IntVec3.Invalid;
            int worstDist = int.MaxValue;
            foreach (IntVec3 c in Plan.Cells)
            {
                int dist = (c - Center).LengthHorizontalSquared;
                if (dist < worstDist && !RoofCollapseUtility.WithinRangeOfRoofHolder(c, Map))
                {
                    worst = c;
                    worstDist = dist;
                }
            }
            if (!worst.IsValid)
            {
                break;
            }
            IntVec3 site = IntVec3.Invalid;
            int siteDist = int.MaxValue;
            foreach (IntVec3 c in Plan.Cells)
            {
                int dist = (c - worst).LengthHorizontalSquared;
                if (dist < siteDist && IsFree(c))
                {
                    site = c;
                    siteDist = dist;
                }
            }
            if (!site.IsValid || siteDist > 36)
            {
                break;
            }
            Local(site, out int rightward, out int forwardward);
            if (TrySpawn(ThingDefOf.Column, site, Rot4.North, paint: Style.WallPaint) != null)
            {
                added++;
            }
            if (rightward != 0 && TrySpawn(ThingDefOf.Column, At(-rightward, forwardward), Rot4.North, paint: Style.WallPaint) != null)
            {
                added++;
            }
        }
        return added;
    }
}
