using System;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace LocationGeneration;

/// <summary>
/// Rebuilds the world-object lookup caches after the saved world objects have
/// been deserialized. World.ExposeData defers ExposeComponents while
/// LoadingVars is active, so WorldObjectsHolder.ExposeData may not receive
/// that mode even though its vanilla Recache call is guarded by LoadingVars.
/// </summary>
[HarmonyPatch(typeof(WorldObjectsHolder), nameof(WorldObjectsHolder.ExposeData))]
internal static class WorldObjectsHolder_ExposeData
{
    private static readonly System.Reflection.MethodInfo RecacheMethod =
        AccessTools.Method(typeof(WorldObjectsHolder), "Recache");

    private static void Postfix(WorldObjectsHolder __instance)
    {
        if (Scribe.mode != LoadSaveMode.PostLoadInit || __instance == null)
        {
            return;
        }

        try
        {
            if (RecacheMethod == null)
            {
                throw new MissingMethodException(typeof(WorldObjectsHolder).FullName, "Recache");
            }

            // Rebuild Settlements, MapParents, per-layer object lists and the
            // other indexes only after the serialized world-object list is complete.
            RecacheMethod.Invoke(__instance, null);

            // SpawnSetup normally dirties this layer too, but it can run before
            // the lookup caches are rebuilt. Dirty it again so the next world
            // render uses the restored settlement list.
            Find.World?.renderer?.Notify_StaticWorldObjectPosChanged();
        }
        catch (Exception exception)
        {
            Log.Error($"[SaveMaps] Failed to rebuild world-object caches after loading: {exception}");
        }
    }
}
