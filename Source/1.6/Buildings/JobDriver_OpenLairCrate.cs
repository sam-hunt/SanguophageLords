using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace SanguophageLords;

// Driver of SL_OpenLairCrate: a pawn opens a gene-locked lair crate. Vanilla's JobDriver_Open
// with the Open designation taken out (a locked crate is never designated; see
// Building_LairCrate) and the last toil handing the crate the pawn, so the crate can check
// the gene. The walk, the wait of the crate's OpenTicks under a progress bar and the opening
// sound are vanilla's.
public class JobDriver_OpenLairCrate : JobDriver
{
    private Building_LairCrate Crate => (Building_LairCrate)job.targetA.Thing;

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedOrNull(TargetIndex.A);
        this.FailOn(() => !Crate.HasAnyContents || !Crate.CanBeOpenedBy(pawn));
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
        Toil wait = Toils_General.Wait(Crate.OpenTicks, TargetIndex.A)
            .WithProgressBarToilDelay(TargetIndex.A)
            .FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch);
        SoundDef sound = Crate.def.building?.openingStartedSound;
        if (sound != null)
        {
            wait.PlaySoundAtStart(sound);
        }
        yield return wait;
        yield return Toils_General.Do(() => Crate.OpenBy(pawn));
    }
}
