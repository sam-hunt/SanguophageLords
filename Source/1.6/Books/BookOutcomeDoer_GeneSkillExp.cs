using System;
using RimWorld;
using Verse;

namespace SanguophageLords;

// A textbook's skill doer that teaches faster when the reader has a gene: the sanguophage
// tome (1.6/Defs/ThingDefs/SanguophageTome.xml), which anyone can read and a hemogenic pawn
// learns twice as fast from.
//
// Vanilla's doer (BookOutcomeDoerGainSkillExp) gives each of the book's skills
// rate * factor experience per reading tick, where `factor` is what the reading job passes
// in (Book.OnBookReadTick: ReadingSpeed, times the room's reading bonus, times the ticks
// elapsed). Scaling the factor on the way in is therefore the whole bonus, and the pawn's
// passion and learning rate still apply on top (SkillRecord.Learn). The level a book can
// teach up to is not touched: vanilla keeps that table and its check private
// (QualityMaxLevel, CanProgressSkill), so a quality's cap is the same for every reader.
//
// It stays a BookOutcomeDoerGainSkillExp, so what looks that doer up by type still finds it:
// the reading policy's skill filters (SpecialThingFilterWorker_AllowBookSkill) and the mood
// from reading about a skill one has a passion for (ThoughtWorker_SkillBookPassion).
public class BookOutcomeProperties_GeneSkillExp : BookOutcomeProperties_GainSkillExp
{
    // The gene that earns the bonus, when active in the reader.
    public GeneDef gene;

    // What the experience from reading is multiplied by for a reader with the gene.
    public float geneFactor = 1f;

    public override Type DoerClass => typeof(BookOutcomeDoer_GeneSkillExp);
}

public class BookOutcomeDoer_GeneSkillExp : BookOutcomeDoerGainSkillExp
{
    private BookOutcomeProperties_GeneSkillExp GeneProps => (BookOutcomeProperties_GeneSkillExp)props;

    private bool HasGene(Pawn reader)
    {
        GeneDef gene = GeneProps.gene;
        return gene != null && reader.genes != null && reader.genes.HasActiveGene(gene);
    }

    public override void OnReadingTick(Pawn reader, float factor)
    {
        base.OnReadingTick(reader, HasGene(reader) ? factor * GeneProps.geneFactor : factor);
    }

    // Vanilla's lines, one per skill, then one for the bonus. Book builds its description
    // from this with no reader, so the line states the bonus for everyone to see.
    public override string GetBenefitsString(Pawn reader = null)
    {
        string text = base.GetBenefitsString(reader);
        GeneDef gene = GeneProps.gene;
        if (text.NullOrEmpty() || gene == null)
        {
            return text;
        }
        return text.TrimEndNewlines() + "\n - " + "SL_BookGeneBonus".Translate(gene.label, GeneProps.geneFactor.ToStringPercent());
    }
}
