using RimWorld;
using Verse;

namespace SanguophageLords;

// The approach's dressing. The paving that runs from the stairwell hall's arch over the river
// to the gate belongs to no room, and neither does the gate arch itself, so no room worker
// furnishes them; the contents step calls this once after the rooms instead.
//
// - A mat of the lair's strongest carpet under the gate arch and two cells out from it, the
//   width of the gate: it ends level with the front of the steles flanking the gate and meets
//   the vestibule's carpet behind. The forecourt beyond it, the causeway and the stairwell
//   hall stay bare stone, so the red begins at the lair's own door.
// - A blood torch either side of the causeway on each bank, where the paving leaves the
//   shore, so the crossing is marked from both ends. Only a plan with the underground
//   approach has a causeway.
//
// The causeway walk runs from the stairwell along the plan's facing, which is the causeway's
// own line (the planner lays both on the axis), so it holds for a plan turned any way.
public static class LairApproach
{
    // How far the gate's carpet reaches out into the forecourt: the depth of the 2x2 steles
    // LairRoomWorker_Forecourt stands against the facade.
    private const int MatDepth = 2;

    public static void Dress(LairSite site)
    {
        LairPlan plan = site.Plan;
        CarpetGate(site);
        if (!plan.StairwellCell.IsValid)
        {
            return;
        }
        IntVec3 ahead = plan.Facing.FacingCell;
        IntVec3 beside = plan.Facing.Rotated(RotationDirection.Clockwise).FacingCell * 2;
        for (IntVec3 c = plan.StairwellCell; plan.InBounds(c); c += ahead)
        {
            if (plan[c] == PlanCell.Bridge)
            {
                TryBankTorch(site, c, ahead, beside);
                TryBankTorch(site, c, ahead, -beside);
            }
        }
    }

    // The gate is the one opening that leads in from outside the complex (From -1).
    private static void CarpetGate(LairSite site)
    {
        LairPlan plan = site.Plan;
        TerrainDef carpet = site.Style.Carpet(0);
        if (carpet == null)
        {
            return;
        }
        foreach (PlanConnection connection in plan.Connections)
        {
            if (connection.From != -1 || connection.Opening != PlanOpening.Arch)
            {
                continue;
            }
            IntVec3 outward = connection.Dir.Opposite.FacingCell;
            foreach (IntVec3 arch in connection.Cells)
            {
                for (int i = 0; i <= MatDepth; i++)
                {
                    IntVec3 c = arch + (outward * i);
                    if (!plan.InBounds(c))
                    {
                        break;
                    }
                    bool forecourt = plan[c] == PlanCell.Floor && plan.RoomIdAt(c) >= 0 && plan.Rooms[plan.RoomIdAt(c)].Role == PlanRole.Forecourt;
                    if (plan[c] != PlanCell.Arch && !forecourt)
                    {
                        break;
                    }
                    site.Map.terrainGrid.SetTerrain(c, carpet);
                }
            }
        }
    }

    // A torch two cells out from a causeway cell, on dry cave floor, where the next cell
    // along the causeway in either direction has water at that distance: the last shore cell
    // beside the paving.
    private static void TryBankTorch(LairSite site, IntVec3 c, IntVec3 ahead, IntVec3 beside)
    {
        LairPlan plan = site.Plan;
        IntVec3 at = c + beside;
        if (!plan.InBounds(at) || plan[at] != PlanCell.Cave)
        {
            return;
        }
        if (!IsWater(plan, at + ahead) && !IsWater(plan, at - ahead))
        {
            return;
        }
        if (!at.Standable(site.Map) || at.GetEdifice(site.Map) != null)
        {
            return;
        }
        Thing torch = ThingMaker.MakeThing(ThingDefOf.SanguphageMeetingTorch);
        CompRefuelable refuelable = torch.TryGetComp<CompRefuelable>();
        if (refuelable != null)
        {
            refuelable.Refuel(refuelable.Props.fuelCapacity - refuelable.Fuel);
        }
        GenSpawn.Spawn(torch, at, site.Map);
    }

    private static bool IsWater(LairPlan plan, IntVec3 c)
    {
        if (!plan.InBounds(c))
        {
            return false;
        }
        PlanCell cell = plan[c];
        return cell == PlanCell.ShallowWater || cell == PlanCell.DeepWater;
    }
}
