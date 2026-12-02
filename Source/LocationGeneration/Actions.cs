using RimWorld;
using Verse;

namespace LocationGeneration;

public static class Actions
{
    public static void OpenSaveMapsDialog()
    {
        Find.MainTabsRoot?.EscapeCurrentTab(false);
        Find.WindowStack.Add(new Dialog_SaveMaps());
    }
}
