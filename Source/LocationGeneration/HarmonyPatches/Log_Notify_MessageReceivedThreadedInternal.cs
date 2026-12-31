using HarmonyLib;
using Verse;

namespace LocationGeneration;

[HarmonyPatch(typeof(Log), nameof(Log.Notify_MessageReceivedThreadedInternal))]
internal static class Log_Notify_MessageReceivedThreadedInternal
{
    // Do not suppress the game's threaded log pipeline globally.
    public static bool Prefix()
    {
        return true;
    }
}