using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace LocationGeneration;

[HarmonyPatch(typeof(OptionListingUtility), nameof(OptionListingUtility.DrawOptionListing))]
internal static class MainMenuSaveMapsOptionPatch
{
    private static void Prefix(List<ListableOption> optList)
    {
        if (Current.ProgramState != ProgramState.Playing ||
            Find.MainTabsRoot?.OpenTab != MainButtonDefOf.Menu ||
            optList == null ||
            !optList.Any(option => option.label == "Options".Translate()) ||
            optList.Any(option => option.label == "SaveMaps"))
        {
            return;
        }

        var insertIndex = optList.FindIndex(option => option.label == "Options".Translate());
        if (insertIndex < 0)
        {
            return;
        }

        optList.Insert(insertIndex, new ListableOption("SaveMaps", Actions.OpenSaveMapsDialog));
    }
}
