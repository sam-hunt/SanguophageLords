using Verse;

namespace SanguophageLords;

// "Lair" settings section: how the generated lair is laid out. Read at generation time by the
// lair genstep, so there is no Apply* def-write; a change reaches lairs generated afterwards.
public partial class SanguophageLordsSettings
{
    // Lays every utility line (power conduits, and hemogen pipes when Vanilla Races Expanded -
    // Sanguophage is active) hidden under the floor. Off shows them, as Biotech's own sanguophage
    // base does along its halls, except under carpet, where they are always hidden. Read by
    // GenStep_LairUtilities.Hidden.
    public const bool HiddenConduitsDefault = false;
    public bool hiddenConduits = HiddenConduitsDefault;

    private void ExposeLairSettings()
    {
        Scribe_Values.Look(ref hiddenConduits, "hiddenConduits", HiddenConduitsDefault);
    }

    private void ResetLairSettings()
    {
        hiddenConduits = HiddenConduitsDefault;
    }

    private void DrawLairSection(Listing_Standard listing)
    {
        SectionHeader(listing, "SL_LairSection".Translate());

        hiddenConduits = CheckboxRow(
            listing, "SL_HiddenConduits", "SL_HiddenConduitsDesc",
            hiddenConduits, HiddenConduitsDefault);

        listing.Gap(SectionGap);
    }
}
