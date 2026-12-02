using System;
using System.Collections.Generic;
using System.Linq;
using Verse;
using HarmonyLib;

namespace LocationGeneration;

public class MapComponentGeneration(Map map) : MapComponent(map)
{
    public bool doGeneration;
    public LocationDef locationDef;
    public string path = "";
    public bool reFog;
    public bool pendingMapMeshRegeneration;
    private int nextMapMeshRegenerationTick;
    private int mapMeshRegenerationFailures;
    private static readonly System.Reflection.FieldInfo MapDrawerField = AccessTools.Field(typeof(Map), "mapDrawer");

    public void RequestMapMeshRegeneration()
    {
        pendingMapMeshRegeneration = true;
        nextMapMeshRegenerationTick = 0;
    }


    public bool ForceRegenerateMap()
    {
        try
        {
            // Replacing MapDrawer is stronger than asking existing (possibly corrupted)
            // mesh/layer instances to regenerate themselves.
            var oldDrawer = map.mapDrawer;
            if (oldDrawer != null)
            {
                try
                {
                    oldDrawer.Dispose();
                }
                catch (Exception disposeException)
                {
                    Log.Warning($"[SaveMaps] Error disposing the old MapDrawer: {disposeException}");
                }
            }

            var freshDrawer = new MapDrawer(map);
            if (MapDrawerField == null)
            {
                throw new MissingFieldException(typeof(Map).FullName, "mapDrawer");
            }

            MapDrawerField.SetValue(map, freshDrawer);
            freshDrawer.RegenerateEverythingNow();
            pendingMapMeshRegeneration = false;
            mapMeshRegenerationFailures = 0;
            nextMapMeshRegenerationTick = 0;
            Log.Message("[SaveMaps] Forced map renderer recreation completed.");
            return true;
        }
        catch (Exception e)
        {
            Log.Error($"[SaveMaps] Forced map renderer recreation failed: {e}");
            RequestMapMeshRegeneration();
            return false;
        }
    }

    public override void MapComponentUpdate()
    {
        base.MapComponentUpdate();
        if (doGeneration && path?.Length > 0)
        {
            try
            {
                SettlementGeneration.DoSettlementGeneration(map, path, locationDef, map.ParentFaction, false);
            }
            catch (Exception e)
            {
                Log.Error($"Error running automatic blueprint generation: {e}");
                RequestMapMeshRegeneration();
            }
            finally
            {
                doGeneration = false;
                path = "";
            }
        }

        if (reFog)
        {
            try
            {
                if (map.mapPawns.FreeColonistsSpawned.Any())
                {
                    FloodFillerFog.DebugRefogMap(map);
                }
                else
                {
                    FloodFillerFog.FloodUnfog(map.AllCells.First(x => !x.Roofed(map)), map);
                }
            }
            catch (Exception e)
            {
                Log.Error($"Error refogging map: {e}");
            }

            reFog = false;
        }

        if (!pendingMapMeshRegeneration || Find.TickManager.TicksGame < nextMapMeshRegenerationTick)
        {
            return;
        }

        try
        {
            if (map.mapDrawer == null)
            {
                throw new InvalidOperationException("MapDrawer is not available yet.");
            }

            map.mapDrawer.RegenerateEverythingNow();
            pendingMapMeshRegeneration = false;
            mapMeshRegenerationFailures = 0;
            nextMapMeshRegenerationTick = 0;
        }
        catch (Exception e)
        {
            mapMeshRegenerationFailures++;
            // A modded draw layer can throw and abort RegenerateEverythingNow.
            // Retry the full rebuild later, then isolate individual layer failures
            // so one broken layer cannot prevent every other layer from rebuilding.
            Log.Error($"Error regenerating map meshes after blueprint loading (attempt {mapMeshRegenerationFailures}): {e}");

            // RegenerateLayerNow only handles global MapDrawLayer types, not SectionLayer types.
            var layerTypes = typeof(MapDrawLayer).AllSubclassesNonAbstract()
                .Where(type => !typeof(SectionLayer).IsAssignableFrom(type)).ToList();
            var failedLayers = new List<string>();
            foreach (var layerType in layerTypes)
            {
                try
                {
                    map.mapDrawer.RegenerateLayerNow(layerType);
                }
                catch (Exception layerException)
                {
                    failedLayers.Add(layerType.FullName);
                    Log.Warning($"[SaveMaps] Could not regenerate map draw layer {layerType.FullName}: {layerException}");
                }
            }

            if (failedLayers.Count == 0)
            {
                // Section layers catch their own generation errors. Recreate the drawer
                // on the next retry if a full rebuild still left the map visually blank.
                nextMapMeshRegenerationTick = Find.TickManager.TicksGame + 60;
            }
            else
            {
                // Keep retrying indefinitely with a capped delay. This is intentionally
                // independent of the blueprint loading result and other mod exceptions.
                nextMapMeshRegenerationTick = Find.TickManager.TicksGame +
                    Math.Min(60 * mapMeshRegenerationFailures, 600);
            }
        }
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref doGeneration, "DoGeneration");
        Scribe_Values.Look(ref path, "path", "");
    }
}