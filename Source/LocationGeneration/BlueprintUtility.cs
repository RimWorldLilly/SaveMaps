using System;
using System.Collections.Generic;
using System.IO;
using RimWorld;
using UnityEngine;
using Verse;

namespace LocationGeneration;

public static class BlueprintUtility
{
    private static List<IntVec3> terrainKeys = [];
    private static List<IntVec3> roofsKeys = [];
    private static List<TerrainDef> terrainValues = [];
    private static List<RoofDef> roofsValues = [];

    public static string GetConfigPath()
    {
        return Path.Combine(GenFilePaths.ConfigFolderPath, "SavedMapPresets");
    }

    public static string GetConfigPath(string fileName)
    {
        var safeName = GenText.SanitizeFilename(fileName ?? string.Empty);
        if (safeName.NullOrEmpty() || safeName == "." || safeName == "..")
        {
            throw new ArgumentException("Blueprint name is invalid.", nameof(fileName));
        }

        var root = Path.GetFullPath(GetConfigPath());
        var rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(root, safeName + ".xml"));
        if (!candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Blueprint path must remain inside the SavedMapPresets folder.", nameof(fileName));
        }

        return candidate;
    }

    public static string GetThumbnailPath(string blueprintPath)
    {
        return Path.ChangeExtension(blueprintPath, ".png");
    }

    public static void SaveThumbnail(string blueprintPath, Map map, bool homeAreaOnly, BlueprintContents contents)
    {
        const int maxDimension = 256;
        var width = Math.Min(maxDimension, map.Size.x);
        var height = Math.Min(maxDimension, map.Size.z);
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        try
        {
            var pixels = new Color[width * height];
            var background = new Color(0.12f, 0.12f, 0.12f, 1f);
            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var mapX = Math.Min(map.Size.x - 1, x * map.Size.x / width);
                    var mapZ = Math.Min(map.Size.z - 1, z * map.Size.z / height);
                    var cell = new IntVec3(mapX, 0, mapZ);
                    var color = background;
                    if (!homeAreaOnly || map.areaManager.Home[cell])
                    {
                        var terrain = cell.GetTerrain(map);
                        if (terrain != null)
                        {
                            color = terrain.DrawColor;
                        }

                        var thingsAtCell = map.thingGrid.ThingsListAt(cell);
                        foreach (var thing in thingsAtCell)
                        {
                            if ((thing is Building && (contents & BlueprintContents.Buildings) != 0) ||
                                (thing is Plant && (contents & BlueprintContents.Plants) != 0) ||
                                (thing is Pawn && (contents & BlueprintContents.Pawns) != 0) ||
                                (!(thing is Building || thing is Plant || thing is Pawn) &&
                                 (contents & BlueprintContents.Items) != 0))
                            {
                                color = thing.DrawColor;
                                break;
                            }
                        }
                    }

                    pixels[z * width + x] = color;
                }
            }

            texture.SetPixels(pixels);
            texture.Apply();
            File.WriteAllBytes(GetThumbnailPath(blueprintPath), texture.EncodeToPNG());
        }
        finally
        {
            UnityEngine.Object.Destroy(texture);
        }
    }

    public static void SaveEverything(string path, Map map, bool includeColonists = true,
        BlueprintContents contents = BlueprintContents.All)
    {
        SaveBlueprint(path, map, includeColonists, contents, false);
    }

    public static void SaveHomeArea(string path, Map map, bool includeColonists = true,
        BlueprintContents contents = BlueprintContents.All)
    {
        SaveBlueprint(path, map, includeColonists, contents, true);
    }

    private static void SaveBlueprint(string path, Map map, bool includeColonists, BlueprintContents contents,
        bool homeAreaOnly)
    {
        if (map == null)
        {
            throw new ArgumentNullException(nameof(map));
        }

        var destinationPath = Path.GetFullPath(path);
        var configRoot = Path.GetFullPath(GetConfigPath());
        var configRootPrefix = configRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        if (!destinationPath.StartsWith(configRootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Blueprint destination must remain inside the SavedMapPresets folder.", nameof(path));
        }

        var directoryPath = Path.GetDirectoryName(destinationPath) ?? configRoot;
        Directory.CreateDirectory(directoryPath);
        var temporaryPath = Path.Combine(directoryPath,
            $".{Path.GetFileName(destinationPath)}.{Guid.NewGuid():N}.tmp");

        var pawns = new List<Pawn>();
        var pawnCorpses = new List<Pawn>();
        var corpses = new List<Corpse>();
        var filths = new List<Filth>();
        var buildings = new List<Building>();
        var things = new List<Thing>();
        var plants = new List<Plant>();
        var terrains = new Dictionary<IntVec3, TerrainDef>();
        var roofs = new Dictionary<IntVec3, RoofDef>();
        var tilesToSpawnPawnsOnThem = new HashSet<IntVec3>();
        var mapSeed = Gen.HashCombineInt(Find.World.info.Seed, map.Tile);
        var hilliness = Find.WorldGrid[map.Tile].hilliness;
        var mapSize = homeAreaOnly ? IntVec3.Invalid : map.Size;

        var savePawns = (contents & BlueprintContents.Pawns) != 0;
        var saveBuildings = (contents & BlueprintContents.Buildings) != 0;
        var saveItems = (contents & BlueprintContents.Items) != 0;
        var saveFilth = (contents & BlueprintContents.Filth) != 0;
        var savePlants = (contents & BlueprintContents.Plants) != 0;
        var saveTerrain = (contents & BlueprintContents.Terrain) != 0;
        var saveRoofs = (contents & BlueprintContents.Roofs) != 0;

        foreach (var thing in map.listerThings.AllThings)
        {
            if (thing is Gas or Mote)
            {
                continue;
            }

            var inSelectedArea = !homeAreaOnly || map.areaManager.Home[thing.Position];
            if (!inSelectedArea)
            {
                continue;
            }

            switch (thing)
            {
                case Corpse corpse:
                    if (savePawns && (includeColonists || corpse.InnerPawn?.Faction != Faction.OfPlayer))
                    {
                        corpses.Add(corpse);
                        if (corpse.InnerPawn != null)
                        {
                            pawnCorpses.Add(corpse.InnerPawn);
                        }
                    }
                    break;
                case Pawn pawn:
                    if (savePawns && (includeColonists || pawn.Faction != Faction.OfPlayer))
                    {
                        pawns.Add(pawn);
                    }
                    break;
                case Filth filth:
                    if (saveFilth)
                    {
                        filths.Add(filth);
                    }
                    break;
                case Plant plant:
                    if (savePlants && (!homeAreaOnly || map.zoneManager.ZoneAt(plant.Position) is Zone_Growing))
                    {
                        plants.Add(plant);
                    }
                    break;
                case Building building:
                    if (saveBuildings)
                    {
                        buildings.Add(building);
                    }
                    break;
                default:
                    if (saveItems && (!homeAreaOnly || thing.IsInAnyStorage()))
                    {
                        things.Add(thing);
                    }
                    break;
            }
        }

        if (homeAreaOnly && saveBuildings && saveItems)
        {
            var pendingRocks = new Queue<Thing>();
            var processedRocks = new HashSet<Thing>();
            foreach (var building in buildings)
            {
                foreach (var cell in GenAdj.CellsAdjacent8Way(building))
                {
                    if (!cell.InBounds(map))
                    {
                        continue;
                    }

                    foreach (var adjacentThing in map.thingGrid.ThingsListAt(cell))
                    {
                        if (adjacentThing is Mineable && processedRocks.Add(adjacentThing))
                        {
                            pendingRocks.Enqueue(adjacentThing);
                        }
                    }
                }
            }

            while (pendingRocks.Count > 0)
            {
                var rock = pendingRocks.Dequeue();
                if (!things.Contains(rock))
                {
                    things.Add(rock);
                }

                foreach (var cell in GenAdj.CellsAdjacent8Way(rock))
                {
                    if (!cell.InBounds(map))
                    {
                        continue;
                    }

                    foreach (var adjacentThing in map.thingGrid.ThingsListAt(cell))
                    {
                        if (adjacentThing is Mineable && processedRocks.Add(adjacentThing))
                        {
                            pendingRocks.Enqueue(adjacentThing);
                        }
                    }
                }
            }
        }

        if (saveTerrain || saveRoofs)
        {
            foreach (var cell in map.AllCells)
            {
                if (homeAreaOnly && !map.areaManager.Home[cell])
                {
                    continue;
                }

                if (saveTerrain)
                {
                    var terrain = cell.GetTerrain(map);
                    if (terrain != null && (!homeAreaOnly || map.terrainGrid.CanRemoveTopLayerAt(cell)))
                    {
                        terrains[cell] = terrain;
                    }
                }

                if (saveRoofs)
                {
                    var roof = cell.GetRoof(map);
                    if (roof != null && (!homeAreaOnly || !roof.isNatural))
                    {
                        roofs[cell] = roof;
                    }
                }
            }
        }

        foreach (var homeCell in map.areaManager.Home.ActiveCells)
        {
            tilesToSpawnPawnsOnThem.Add(homeCell);
        }

        terrainKeys = [];
        terrainValues = [];
        roofsKeys = [];
        roofsValues = [];

        try
        {
            Scribe.saver.InitSaving(temporaryPath, "Blueprint");
            var savedContents = (int)contents;
            Scribe_Values.Look(ref savedContents, "SavedContents", (int)BlueprintContents.All);
            Scribe_Collections.Look(ref pawnCorpses, "PawnCorpses", LookMode.Deep);
            Scribe_Collections.Look(ref corpses, "Corpses", LookMode.Deep);
            Scribe_Collections.Look(ref pawns, "Pawns", LookMode.Deep);
            Scribe_Collections.Look(ref buildings, "Buildings", LookMode.Deep);
            Scribe_Collections.Look(ref filths, "Filths", LookMode.Deep);
            Scribe_Collections.Look(ref things, "Things", LookMode.Deep);
            Scribe_Collections.Look(ref plants, "Plants", LookMode.Deep);
            Scribe_Collections.Look(ref terrains, "Terrains", LookMode.Value, LookMode.Def, ref terrainKeys,
                ref terrainValues);
            Scribe_Collections.Look(ref roofs, "Roofs", LookMode.Value, LookMode.Def, ref roofsKeys, ref roofsValues);
            Scribe_Collections.Look(ref tilesToSpawnPawnsOnThem, "tilesToSpawnPawnsOnThem", LookMode.Value);
            Scribe_Values.Look(ref mapSeed, "mapSeed");
            Scribe_Values.Look(ref hilliness, "hilliness");
            Scribe_Values.Look(ref mapSize, "mapSize");
            Scribe.saver.FinalizeSaving();

            // The temporary file is in the same directory, so replacing an existing blueprint is atomic.
            // The previous valid file remains untouched unless serialization has fully completed.
            if (File.Exists(destinationPath))
            {
                File.Replace(temporaryPath, destinationPath, null);
            }
            else
            {
                File.Move(temporaryPath, destinationPath);
            }
        }
        catch
        {
            if (Scribe.mode != LoadSaveMode.Inactive)
            {
                try
                {
                    Scribe.ForceStop();
                }
                catch (Exception recoveryException)
                {
                    Log.Error($"[SaveMaps] Failed to reset Scribe after blueprint save failure: {recoveryException}");
                }
            }

            throw;
        }
        finally
        {
            terrainKeys = [];
            terrainValues = [];
            roofsKeys = [];
            roofsValues = [];

            if (File.Exists(temporaryPath))
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception cleanupException)
                {
                    Log.Warning($"[SaveMaps] Could not remove temporary blueprint '{temporaryPath}': {cleanupException}");
                }
            }
        }
    }
}
