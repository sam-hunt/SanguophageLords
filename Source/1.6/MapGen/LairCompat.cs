using Verse;

namespace SanguophageLords;

// Other mods the lair's furnishing adjusts itself for, found by packageId (the lair has no
// assembly reference to any of them).
public static class LairCompat
{
    // Hemophage Warcasket dresses the lair's sanguophages in warcaskets (it subscribes to
    // LairPawns.PawnGenerated). A full set takes its pilot's psychic sensitivity to zero on
    // purpose, so the master's sanctum must not bind a psychofluid pump, which would give
    // some of it back (LairRoomWorker_Sanctum).
    public static bool HemophageWarcasketActive => ModsConfig.IsActive("shunter.hemophagewarcasket");
}
