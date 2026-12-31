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
            try
            {
                freshDrawer.RegenerateEverythingNow();
            }
            catch (Exception initialException)
            {
                Log.Warning($"[SaveMaps] A modded global draw layer failed during forced rebuild; isolating layers: {initialException}");
                foreach (var layer in freshDrawer.GlobalLayers.ToList())
                {
                    try
                    {
                        layer.Regenerate();
                        layer.RefreshSubMeshBounds();
                    }
                    catch (Exception layerException)
                    {
                        Log.Warning($"[SaveMaps] Disabling failed global draw layer {layer.GetType().FullName} for this map: {layerException}");
                        freshDrawer.GlobalLayers.Remove(layer);
                    }
                }

                // Retry after removing only the global layers that throw. Section layers
                // handle their own regeneration exceptions inside Section.
                freshDrawer.RegenerateEverythingNow();
            }
            // A successful mesh rebuild does not correct a camera that is still
            // positioned over the old map bounds after a map-size change.
            var camera = Find.CameraDriver;
            if (camera != null)
            {
                camera.PanToMapLocAndSize(map.Center.ToVector3Shifted(), camera.RootSize, 0.1f);
                Log.Message($"[SaveMaps] Camera recentered after renderer rebuild. MapSize={map.Size}, MapCenter={map.Center}, Zoom={camera.RootSize}, ViewRect={camera.CurrentViewRect}");
            }
            else
            {
                Log.Warning("[SaveMaps] CameraDriver was unavailable while recovering the map view.");
            }

            pendingMapMeshRegeneration = false;
            mapMeshRegenerationFailures = 0;
            nextMapMeshRegenerationTick = 0;
            Log.Message($"[SaveMaps] Forced map renderer recreation completed. MapSize={map.Size}, MapCenter={map.Center}.");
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

        MapDrawer drawer = map.mapDrawer;
        if (drawer == null)
        {
            mapMeshRegenerationFailures++;
            if (mapMeshRegenerationFailures == 1)
            {
                Log.Warning("[SaveMaps] MapDrawer is not available yet; map mesh regeneration will be retried.");
            }

            nextMapMeshRegenerationTick = Find.TickManager.TicksGame +
                Math.Min(60 * mapMeshRegenerationFailures, 600);
            return;
        }

        try
        {
            drawer.RegenerateEverythingNow();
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

            // Global layers are initialized before the first full regeneration attempt.
            // Isolate throwing global layers directly; RegenerateLayerNow is not suitable
            // here because it also tries to find the same type in every Section.
            foreach (var layer in drawer.GlobalLayers.ToList())
            {
                try
                {
                    layer.Regenerate();
                    layer.RefreshSubMeshBounds();
                }
                catch (Exception layerException)
                {
                    Log.Warning($"[SaveMaps] Removing failed global draw layer {layer.GetType().FullName} from this map: {layerException}");
                    drawer.GlobalLayers.Remove(layer);
                }
            }

            try
            {
                drawer.RegenerateEverythingNow();
                pendingMapMeshRegeneration = false;
                mapMeshRegenerationFailures = 0;
                nextMapMeshRegenerationTick = 0;
            }
            catch (Exception retryException)
            {
                Log.Error($"[SaveMaps] Map renderer rebuild retry failed (attempt {mapMeshRegenerationFailures}): {retryException}");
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