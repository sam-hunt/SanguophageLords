using System;
using RimWorld;
using Verse;

namespace SanguophageLords;

// Makes a book crumble to dust once it has been read for long enough: the ancient tome
// (1.6/Defs/ThingDefs/AncientTome.xml). It gives nothing itself, so it goes last in a def's
// doers, after the one that does.
//
// What is counted is the `factor` the reading job hands every doer each tick
// (Book.OnBookReadTick: the reader's ReadingSpeed, times the room's reading bonus, times the
// ticks elapsed), the same number the other doers multiply their rate by. So a book gives the
// same total whoever reads it and wherever: a fast reader uses it up sooner and gains faster.
// `readingHours` is therefore hours at reading speed 100%.
//
// The book is destroyed from inside the reading tick. That is safe where it happens:
// Book.OnBookReadTick is finishing its loop over the doers (which is why this one is last),
// nothing after it in JobDriver_Reading's tick needs the book to exist, and the toil's own
// FailOnDestroyedNullOrForbidden ends the job on the next tick. Destroying a carried book
// takes it out of the pawn's hands (ThingOwner.Notify_ContainedItemDestroyed).
//
// The count is reset when the book is generated (Book.GenerateBook calls Reset on every
// doer), which with a quality comp is when its quality is set.
public class BookOutcomeProperties_Crumble : BookOutcomeProperties
{
    // Hours of reading, at reading speed 100%, before the book crumbles.
    public float readingHours = 1f;

    public override Type DoerClass => typeof(BookOutcomeDoer_Crumble);
}

public class BookOutcomeDoer_Crumble : BookOutcomeDoer
{
    private float crumbleProgress;

    public new BookOutcomeProperties_Crumble Props => (BookOutcomeProperties_Crumble)props;

    private float Budget => Props.readingHours * GenDate.TicksPerHour;

    // Never a reason to pick the book: the reading givers prefer books that provide an outcome.
    public override bool DoesProvidesOutcome(Pawn reader)
    {
        return false;
    }

    public override void Reset()
    {
        crumbleProgress = 0f;
    }

    public override void OnReadingTick(Pawn reader, float factor)
    {
        Book book = Book;
        if (book.Destroyed)
        {
            return;
        }
        crumbleProgress += factor;
        if (crumbleProgress < Budget)
        {
            return;
        }
        if (PawnUtility.ShouldSendNotificationAbout(reader))
        {
            Messages.Message("SL_BookCrumbled".Translate(book.LabelNoParenthesis, reader.LabelShort).CapitalizeFirst(), reader, MessageTypeDefOf.NeutralEvent);
        }
        book.Destroy();
    }

    // The time left is part of the book's description, which Book rebuilds on each look while
    // a doer says its details can change.
    public override bool BenefitDetailsCanChange(Pawn reader = null)
    {
        return true;
    }

    public override string GetBenefitsString(Pawn reader = null)
    {
        int ticksLeft = (int)Math.Ceiling(Math.Max(0f, Budget - crumbleProgress));
        return " - " + "SL_BookCrumbles".Translate(ticksLeft.ToStringTicksToPeriod(allowSeconds: false));
    }

    public override void PostExposeData()
    {
        Scribe_Values.Look(ref crumbleProgress, "crumbleProgress", 0f);
    }
}
