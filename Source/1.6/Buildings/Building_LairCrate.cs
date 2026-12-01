using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace SanguophageLords;

// What the lair's crate defs (1.6/Defs/ThingDefs/LairCrates.xml) add to a vanilla crate.
public class LairCrateExtension : DefModExtension
{
    // The crate's look once it has been emptied.
    public GraphicData openGraphicData;

    // When set, only a pawn with this gene active can open the crate.
    public GeneDef requiredGene;

    public override IEnumerable<string> ConfigErrors()
    {
        foreach (string error in base.ConfigErrors())
        {
            yield return error;
        }
        if (openGraphicData == null)
        {
            yield return "LairCrateExtension has no openGraphicData";
        }
    }
}

// The lair's loot crates: a vanilla Building_Crate (filled at spawn by CompLootSpawn, opened by
// the Open designator or float menu, left standing as an empty husk) with two additions, both
// driven by the def's LairCrateExtension.
//
// 1. The emptied look takes the crate's own colour. Vanilla's CompEmptyStateGraphic draws its
//    open graphic untinted, which is wrong for a crate made of the lair's stone, so the open
//    graphic is swapped in through Thing.Graphic instead and coloured like the closed one
//    (GraphicData.GraphicColoredFor). Thing.Print and the map mesh read Thing.Graphic, and
//    Building_Casket.Open dirties the mesh, so the swap shows the moment the crate is opened.
//
// 2. A gene lock. Nothing in vanilla's open flow asks the crate about the pawn (IOpenable has
//    no pawn anywhere; WorkGiver_Open, FloatMenuOptionProvider_OpenThing and Toils_General.Open
//    only read CanOpen), so a locked crate reports CanOpen false to all of it, which hides the
//    designator and vanilla's float menu option, and offers its own float menu option instead
//    (Thing.GetFloatMenuOptions, reached through FloatMenuOptionProvider_FromThing). That
//    option starts SL_OpenLairCrate (JobDriver_OpenLairCrate), which ends in OpenBy; OpenBy
//    lifts the lock for the one call. The Open designator is not offered on a locked crate:
//    JobDriver_Open deletes the designation from a thing whose CanOpen is false, so offering
//    it would need a designation and work giver of the crate's own. A locked crate destroyed with its contents inside takes
//    them with it, or breaking it open would be the way round the lock. (A crate cannot be
//    claimed, and so not deconstructed, while its contents are unknown: Building_Casket.)
public class Building_LairCrate : Building_Crate
{
    private LairCrateExtension extension;
    private Graphic openGraphic;
    private bool unlocked;

    private LairCrateExtension Extension => extension ?? (extension = def.GetModExtension<LairCrateExtension>());

    public GeneDef RequiredGene => Extension?.requiredGene;

    public override bool CanOpen => (RequiredGene == null || unlocked) && base.CanOpen;

    public override Graphic Graphic
    {
        get
        {
            if (HasAnyContents || Extension?.openGraphicData == null)
            {
                return base.Graphic;
            }
            return openGraphic ?? (openGraphic = Extension.openGraphicData.GraphicColoredFor(this));
        }
    }

    public override void Notify_ColorChanged()
    {
        openGraphic = null;
        base.Notify_ColorChanged();
    }

    public bool CanBeOpenedBy(Pawn pawn)
    {
        GeneDef gene = RequiredGene;
        return gene == null || (pawn.genes != null && pawn.genes.HasActiveGene(gene));
    }

    public void OpenBy(Pawn pawn)
    {
        if (!CanBeOpenedBy(pawn))
        {
            return;
        }
        if (OpenUnlocked())
        {
            pawn.records.Increment(RecordDefOf.ContainersOpened);
        }
    }

    // Opens the crate past its lock. Returns whether there was anything to open.
    private bool OpenUnlocked()
    {
        unlocked = true;
        try
        {
            if (!CanOpen)
            {
                return false;
            }
            Open();
            return true;
        }
        finally
        {
            unlocked = false;
        }
    }

    // Vanilla's dev gizmo (Building_Casket.GetGizmos) is gated on CanOpen like everything
    // else, so a locked crate gets its own.
    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (Gizmo gizmo in base.GetGizmos())
        {
            yield return gizmo;
        }
        if (DebugSettings.ShowDevGizmos && RequiredGene != null && HasAnyContents)
        {
            yield return new Command_Action
            {
                defaultLabel = "DEV: Open",
                action = () => OpenUnlocked(),
            };
        }
    }

    // The locked crate's own Open option, with the same refusals and wording as vanilla's
    // (FloatMenuOptionProvider_OpenThing) plus the gene.
    public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn selPawn)
    {
        foreach (FloatMenuOption option in base.GetFloatMenuOptions(selPawn))
        {
            yield return option;
        }
        GeneDef gene = RequiredGene;
        if (gene == null || !HasAnyContents)
        {
            yield break;
        }
        string cannot = "CannotOpen".Translate(this) + ": ";
        if (!selPawn.CanReach(this, PathEndMode.Touch, Danger.Deadly))
        {
            yield return new FloatMenuOption(cannot + "NoPath".Translate().CapitalizeFirst(), null);
        }
        else if (!selPawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
        {
            yield return new FloatMenuOption(cannot + "Incapable".Translate().CapitalizeFirst(), null);
        }
        else if (!CanBeOpenedBy(selPawn))
        {
            yield return new FloatMenuOption(cannot + "SL_RequiresGene".Translate(gene.label).CapitalizeFirst(), null);
        }
        else
        {
            yield return FloatMenuUtility.DecoratePrioritizedTask(
                new FloatMenuOption(
                    "Open".Translate(this),
                    () => selPawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(SL_DefOf.SL_OpenLairCrate, this), JobTag.Misc),
                    MenuOptionPriority.High),
                selPawn,
                this);
        }
    }

    public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
    {
        if (RequiredGene != null && mode == DestroyMode.KillFinalize)
        {
            innerContainer.ClearAndDestroyContents();
        }
        base.Destroy(mode);
    }
}
