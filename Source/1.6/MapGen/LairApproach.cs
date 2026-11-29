using RimWorld;
using Verse;

namespace SanguophageLords;

// The causeway's dressing. The paving that runs from the stairwell hall's arch over the river
// to the gate belongs to no room, so no room worker furnishes it; the contents step calls this
// once after the rooms instead. Does nothing for a plan without the underground approach.
//
// - A runner of the lair's strongest carpet, one cell wide, down the middle of the causeway,
//   across the forecourt and through the gate arch, where it meets the vestibule's wider
//   carpet. It starts outside the stairwell hall: the hall itself stays bare stone, so the
//   red begins where the lair's own ground does.
// - A blood torch either side of the causeway on each bank, where the paving leaves the
//   shore, so the crossing is marked from both ends.
//
// The walk runs from the stairwell along the plan's facing, which is the causeway's own line
// (the planner lays both on the axis), so it holds for a plan turned any way.
public static class LairApproach
{
    public static void Dress(LairSite site)
    {
        LairPlan plan = site.Plan;
        if (!plan.StairwellCell.IsValid)
        {
            return;
        }
        Map map = site.Map;
        IntVec3 ahead = plan.Facing.FacingCell;
        IntVec3 beside = plan.Facing.Rotated(RotationDirection.Clockwise).FacingCell * 2;
        TerrainDef runner = site.Style.Carpet(0);
        bool onCauseway = false;
        for (IntVec3 c = plan.StairwellCell; plan.InBounds(c); c += ahead)
        {
            PlanCell cell = plan[c];
            if (cell == PlanCell.Bridge)
            {
                onCauseway = true;
                TryBankTorch(site, c, ahead, beside);
                TryBankTorch(site, c, ahead, -beside);
            }
            else if (!onCauseway)
            {
                continue;
            }
            else if (cell == PlanCell.Floor)
            {
                if (plan.Rooms[plan.RoomIdAt(c)].Role != PlanRole.Forecourt)
                {
                    break;
                }
            }
            else if (cell != PlanCell.Arch)
            {
                break;
            }
            if (runner != null)
            {
                map.terrainGrid.SetTerrain(c, runner);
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
