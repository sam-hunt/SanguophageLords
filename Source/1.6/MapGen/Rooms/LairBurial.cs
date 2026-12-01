using System;
using System.Linq;
using RimWorld;
using Verse;

namespace SanguophageLords;

// Burial contents shared by the funerary rooms (tomb, crypt, mausoleum): what goes inside a
// sarcophagus or grave. Kept apart from any one worker because each of them rolls its own
// chance and cap for how many vessels are occupied.
//
// The lair buries its own, so most of the dead are sanguophages, centuries old by the
// calendar; the rest are whoever else died here in its service, of any other xenotype. Each
// is generated from the lair's own pawn kinds (the sanguophage's, the thrall's, and for the
// mausoleum's founder the master's), follows the lair's ideoligion and has a past like
// anyone, but is laid out bare, and died long ago: decades to centuries, added to the age the
// calendar gives them.
//
// Engine facts: a sarcophagus refuses the corpse of a stranger until its storage filter is
// told otherwise (Building_Grave.Accepts asks its storage settings, and Core's Sarcophagus
// def disallows AllowCorpsesStranger by default; a plain grave allows it), so the filter is
// opened on the vessel first. Pawn.Kill has no deathless check (the gene only stops
// Pawn_HealthTracker's ShouldBeDead), so a generated sanguophage is killed like anyone else.
// A forced xenotype overrides the kind's own (PawnGenerator.GenerateGenes). forceNoGear only
// skips the kind's gear: an ideoligion still dresses its new member in what its precepts ask
// for (Ideo.Notify_MemberGenerated) unless ForceNoIdeoGear is set too. The scars and old
// injuries of age are rolled without asking the genes (AgeInjuryUtility, from
// PawnGenerator.GenerateInitialHediffs; a gene's preventPermanentWounds only acts on wounds
// taken in play), so they are taken back off a pawn whose genes would have healed them.
// The thrall kind requires a pawn capable of violence, and a xenotype whose genes rule
// violence out (the highmate's) can never satisfy it: the generator gives up after 120 tries
// and throws. Those xenotypes are left out of the lot, and a failed generation only leaves
// the vessel empty.
// Corpse.Age has a setter, which is how vanilla backdates the corpses it generates; a time of
// death before the game began is an ordinary negative tick.
public static class LairBurial
{
    private const float SanguophageShare = 0.8f;

    // How long ago the dead died.
    private static readonly IntRange YearsDead = new IntRange(20, 300);

    // Lays a desiccated humanlike corpse in a sarcophagus or grave, the way vanilla fills the
    // caskets of its terror buildings (a generated pawn, killed, accepted by the casket) and
    // ages its desiccated corpses. No clothes, no relations, no belongings. Returns whether the
    // vessel now holds a body.
    public static bool TryInter(LairRoom room, Thing vessel, bool elder = false)
    {
        if (!(vessel is Building_Casket casket) || casket.HasAnyContents)
        {
            return false;
        }
        XenotypeDef xenotype = elder || Rand.Chance(SanguophageShare) ? XenotypeDefOf.Sanguophage : OtherXenotype();
        PawnKindDef kind = SL_LairPawnDefOf.SL_LairThrall;
        if (xenotype == XenotypeDefOf.Sanguophage)
        {
            kind = elder ? SL_LairPawnDefOf.SL_LairMaster : SL_LairPawnDefOf.SL_LairSanguophage;
        }
        var request = new PawnGenerationRequest(
            kind,
            null,
            PawnGenerationContext.NonPlayer,
            casket.Map.Tile,
            canGeneratePawnRelations: false,
            allowDead: true,
            allowFood: false,
            fixedIdeo: room.Site.Faction?.ideos?.PrimaryIdeo,
            forbidAnyTitle: true,
            forcedXenotype: xenotype,
            forceNoGear: true)
        {
            ForceNoIdeoGear = true,
        };
        Pawn pawn;
        try
        {
            pawn = PawnGenerator.GeneratePawn(request);
        }
        catch (Exception e)
        {
            Log.Warning("[Sanguophage Lords] Could not generate a " + xenotype.defName + " to bury: " + e.Message);
            return false;
        }
        if (pawn == null)
        {
            return false;
        }
        pawn.inventory?.DestroyAll();
        pawn.apparel?.DestroyAll();
        pawn.equipment?.DestroyAllEquipment();
        HealOldWounds(pawn);
        int ticksDead = YearsDead.RandomInRange * GenDate.TicksPerYear;
        pawn.ageTracker.AgeChronologicalTicks += ticksDead;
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
        corpse.Age = ticksDead;
        corpse.GetComp<CompRottable>()?.RotImmediately(RotStage.Dessicated);
        return true;
    }

    // Removes the permanent injuries generation gave a pawn whose genes heal them in life
    // (the sanguophage's scarless gene).
    private static void HealOldWounds(Pawn pawn)
    {
        if (pawn.genes == null || !pawn.genes.GenesListForReading.Any(g => g.Active && g.def.preventPermanentWounds))
        {
            return;
        }
        foreach (Hediff hediff in pawn.health.hediffSet.hediffs.ToList())
        {
            if (hediff is Hediff_Injury && hediff.IsPermanent())
            {
                pawn.health.RemoveHediff(hediff);
            }
        }
    }

    // Any xenotype but the lair's own that can serve as a thrall, baseliners included.
    private static XenotypeDef OtherXenotype()
    {
        return DefDatabase<XenotypeDef>.AllDefsListForReading
            .Where(x => x != XenotypeDefOf.Sanguophage && !x.AllGenes.Any(g => (g.disabledWorkTags & WorkTags.Violent) != 0))
            .RandomElementWithFallback(XenotypeDefOf.Baseliner);
    }
}
