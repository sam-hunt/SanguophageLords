using System;
using RimWorld;
using Verse;

namespace SanguophageLords;

// A schematic's research doer with its own rate per quality, for a book whose worth should
// swing harder with quality than a vanilla schematic's does (the ancient tome,
// 1.6/Defs/ThingDefs/AncientTome.xml, whose header has the numbers).
//
// Vanilla's doer (ReadingOutcomeDoerGainResearch) asks GetBaseValue for the research a tick
// of reading gives, once, as the book is generated, and stores the result per project in
// `values`. Everything else reads `values`: the reading tick, the benefits line in the
// book's description, the save. So overriding GetBaseValue is the whole change. Vanilla's own
// curve (BookUtility.QualityResearchExpTick) runs from 20 research an hour at awful to 80 at
// legendary, in steps of 10, and its description rounds the rate it shows to the nearest 10
// (RoundTo). A curve here need not be in tens, so this doer rounds to whole numbers and the
// description shows the real rate.
//
// It stays a ReadingOutcomeDoerGainResearch, so the reading policy's research filter
// (SpecialThingFilterWorker_AllowResearch, which looks the doer up by that type) treats the
// book as any other research book.
public class BookOutcomeProperties_QualityResearch : BookOutcomeProperties_GainResearch
{
    // Research per hour of reading at reading speed 100%, by quality: x is the quality as a
    // number, 0 for awful to 6 for legendary.
    public SimpleCurve researchPerHourByQuality;

    public override Type DoerClass => typeof(BookOutcomeDoer_QualityResearch);
}

public class BookOutcomeDoer_QualityResearch : ReadingOutcomeDoerGainResearch
{
    public override int RoundTo => 1;

    protected override float GetBaseValue()
    {
        SimpleCurve curve = ((BookOutcomeProperties_QualityResearch)props).researchPerHourByQuality;
        if (curve == null)
        {
            return base.GetBaseValue();
        }
        return curve.Evaluate((int)Quality) / GenDate.TicksPerHour;
    }
}
