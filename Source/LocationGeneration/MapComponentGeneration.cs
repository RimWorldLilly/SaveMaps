using System;
using System.Linq;
using Verse;

namespace LocationGeneration;

public class MapComponentGeneration(Map map) : MapComponent(map)
{
    public bool doGeneration;
    public LocationDef locationDef;
    public string path = "";
    public bool reFog;
    public bool pendingMapMeshRegeneration;

    public override void MapComponentUpdate()
    {
        base.MapComponentUpdate();
        if (doGeneration && path?.Length > 0)
        {
            SettlementGeneration.DoSettlementGeneration(map, path, locationDef, map.ParentFaction, false);
            doGeneration = false;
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

        if (!pendingMapMeshRegeneration)
        {
            return;
        }

        pendingMapMeshRegeneration = false;
        try
        {
            if (map.mapDrawer != null)
            {
                map.mapDrawer.RegenerateEverythingNow();
            }
        }
        catch (Exception e)
        {
            Log.Error($"Error regenerating map meshes after blueprint loading: {e}");
        }
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref doGeneration, "DoGeneration");
        Scribe_Values.Look(ref path, "path", "");
    }
}