using System.Linq;
using RimWorld;
using Verse;

namespace SanguophageLords;

// Burial contents shared by the funerary rooms (tomb, crypt, mausoleum): what goes inside a
// sarcophagus or grave. Kept apart from any one worker because each of them rolls its own
// chance and cap for how many vessels are occupied.
//
// The lair buries its own, so most of the dead are sanguophages, centuries old by the
// calendar; the rest are whoever else died here, of any other xenotype. The mausoleum's
// founder is an elder: the master's pawn kind, without its gear.
//
// Engine facts: a sarcophagus refuses the corpse of a stranger until its storage filter is
// told otherwise (Building_Grave.Accepts asks its storage settings, and Core's Sarcophagus
// def disallows AllowCorpsesStranger by default; a plain grave allows it), so the filter is
// opened on the vessel first. Pawn.Kill has no deathless check (the gene only stops Pawn_HealthTracker's
// ShouldBeDead), so a generated sanguophage is killed like anyone else. A forced xenotype
// overrides the kind's own (PawnGenerator.GenerateGenes).
public static class LairBurial
{
    private const float SanguophageShare = 0.8f;

    // Lays a desiccated humanlike corpse in a sarcophagus or grave, the way vanilla fills the
    // caskets of its terror buildings (a generated pawn, killed, accepted by the casket) and
    // ages its desiccated corpses. No clothes, no relations, no belongings. Returns whether the
    // vessel now holds a body.
    public static bool TryInter(Thing vessel, bool elder = false)
    {
        if (!(vessel is Building_Casket casket) || casket.HasAnyContents)
        {
            return false;
        }
        XenotypeDef xenotype = elder || Rand.Chance(SanguophageShare) ? XenotypeDefOf.Sanguophage : OtherXenotype();
        bool sanguophage = xenotype == XenotypeDefOf.Sanguophage;
        var request = new PawnGenerationRequest(
            elder ? SL_LairPawnDefOf.SL_LairMaster : PawnKindDefOf.Villager,
            null,
            PawnGenerationContext.NonPlayer,
            casket.Map.Tile,
            canGeneratePawnRelations: false,
            allowDead: true,
            allowFood: false,
            fixedChronologicalAge: sanguophage && !elder ? Rand.Range(300f, 2000f) : (float?)null,
            forceNoIdeo: true,
            forceNoBackstory: true,
            forbidAnyTitle: true,
            forcedXenotype: xenotype,
            forceNoGear: true);
        Pawn pawn = PawnGenerator.GeneratePawn(request);
        if (!pawn.Dead)
        {
            pawn.Kill(null, null);
        }
        Corpse corpse = pawn.Corpse;
        if (corpse == null)
        {
            return false;
        }
        pawn.relations.hidePawnRelations = true;
        if (casket is IStoreSettingsParent storage)
        {
            storage.GetStoreSettings()?.filter.SetAllow(SL_LairDefOf.AllowCorpsesStranger, allow: true);
        }
        if (!casket.TryAcceptThing(corpse, allowSpecialEffects: false))
        {
            corpse.Destroy();
            return false;
        }
        corpse.GetComp<CompRottable>()?.RotImmediately(RotStage.Dessicated);
        return true;
    }

    // Any xenotype but the lair's own, baseliners included.
    private static XenotypeDef OtherXenotype()
    {
        return DefDatabase<XenotypeDef>.AllDefsListForReading.Where(x => x != XenotypeDefOf.Sanguophage).RandomElementWithFallback(XenotypeDefOf.Baseliner);
    }
}
