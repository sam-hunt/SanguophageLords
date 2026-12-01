using System;
using Verse;

namespace SanguophageLords;

// GenStep of SL_LairContents: runs each stamped room's worker, places the loot crates its def
// allows (LairRoom.TrySpawnCrates), then runs the three safety nets every room gets (floor
// within reach of a torch, doorways still connected, roof held up), and last dresses the gate and the causeway, which belong to
// no room (LairApproach). Does nothing when the structure step could not place a lair.
//
// Each worker runs inside its own try/catch: one room's exception must not leave every room
// after it empty, and a lair with one bare room is still playable.
public class GenStep_LairContents : GenStep
{
    public override int SeedPart => 2093477151;

    public override void Generate(Map map, GenStepParams parms)
    {
        LairSite site = LairSite.Current;
        if (site == null)
        {
            return;
        }
        foreach (PlanRoom planRoom in site.Plan.Rooms)
        {
            var room = new LairRoom(site, planRoom);
            site.Rooms.Add(room);
            try
            {
                room.Def.Worker.Fill(room);
                room.TrySpawnCrates();
            }
            catch (Exception e)
            {
                Log.Error("[Sanguophage Lords] Furnishing the " + room.Def.defName + " room at " + room.Center + " failed: " + e);
            }
            int torches = room.EnsureLit();
            int removed = room.EnsureWalkable();
            int columns = room.EnsureRoofSupport();
            if (Prefs.DevMode && (torches > 0 || removed > 0 || columns > 0))
            {
                Log.Message("[Sanguophage Lords] " + room.Def.defName + " at " + room.Center + ": added " + torches + " torches, removed " + removed + " blocking pieces, added " + columns + " roof columns.");
            }
        }
        LairApproach.Dress(site);
    }
}
