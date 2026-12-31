using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace LocationGeneration;

public static class SettlementGeneration
{
    private static List<IntVec3> terrainKeys = [];
    private static List<TerrainDef> terrainValues = [];
    private static List<IntVec3> roofsKeys = [];
    private static List<RoofDef> roofsValues = [];
    private static readonly FieldInfo fogGridField = AccessTools.Field(typeof(FogGrid), "fogGrid");

    private static void EnsureBlueprintScribeLoading(string blueprintPath, string section)
    {
        if (Scribe.mode == LoadSaveMode.LoadingVars)
        {
            return;
        }

        throw new InvalidOperationException(
            $"[SaveMaps] Scribe loading was interrupted while reading '{section}' from blueprint '{blueprintPath}'. " +
            $"Expected mode {LoadSaveMode.LoadingVars}, but current mode is {Scribe.mode}. " +
            "Check earlier ExposeData errors from the serialized object or another mod's Harmony patch.");
    }

    private static LocationDef GetLocationDefForMapParent(MapParent mapParent)
    {
        if (SettlementUtility_AttackNow.locationData?.locationDef != null)
        {
            return SettlementUtility_AttackNow.locationData.locationDef;
        }

        foreach (var locationDef in DefDatabase<LocationDef>.AllDefs)
        {
            if (mapParent is Settlement && mapParent.Faction != null &&
                locationDef.factionBase == mapParent.Faction.def)
            {
                return locationDef;
            }
        }

        return null;
    }

    public static FileInfo GetPresetFor(MapParent mapParent, out LocationDef locationDef)
    {
        locationDef = GetLocationDefForMapParent(mapParent);
        return GetPresetFor(locationDef);
    }

    public static FileInfo GetPresetFor(LocationDef locationDef)
    {
        if (locationDef == null)
        {
            return null;
        }

        string path;
        FileInfo file = null;
        if (locationDef.filePreset is { Length: > 0 })
        {
            path = Path.GetFullPath($"{locationDef.modContentPack.RootDir}/{locationDef.filePreset}");
            file = new FileInfo(path);
        }
        else if (locationDef.folderWithPresets is { Length: > 0 })
        {
            path = Path.GetFullPath($"{locationDef.modContentPack.RootDir}/{locationDef.folderWithPresets}");
            var directoryInfo = new DirectoryInfo(path);
            if (directoryInfo.Exists)
            {
                file = directoryInfo.GetFiles().RandomElement();
            }
        }

        return file;
    }

    private static bool isChunk(Thing item)
    {
        if (item?.def?.thingCategories == null)
        {
            return false;
        }

        foreach (var category in item.def.thingCategories)
        {
            if (category == ThingCategoryDefOf.Chunks || category == ThingCategoryDefOf.StoneChunks)
            {
                return true;
            }
        }

        return false;
    }

    private static IntVec3 getCellCenterFor(List<IntVec3> cells)
    {
        if (cells is null || cells.Count == 0)
        {
            return IntVec3.Invalid;
        }

        var xAverages = cells.OrderBy(x => x.x);
        var xAverage = xAverages.ElementAt(xAverages.Count() / 2).x;
        var zAverages = cells.OrderBy(x => x.z);
        var zAverage = zAverages.ElementAt(zAverages.Count() / 2).z;
        var middleCell = new IntVec3(xAverage, 0, zAverage);
        return middleCell;
    }

    private static IntVec3 getOffsetPosition(LocationDef locationDef, IntVec3 cell, IntVec3 offset)
    {
        if (locationDef == null)
        {
            return cell + offset;
        }

        if (locationDef.disableCenterCellOffset)
        {
            return cell;
        }

        return cell + offset + locationDef.additionalCenterCellOffset;
    }

    public static void DoSettlementGeneration(Map map, string path, LocationDef locationDef,
        Faction faction, bool disableFog, bool destroyEverything = false, bool excludeColonists = false,
        bool excludePawns = false, BlueprintContents contents = BlueprintContents.All)
    {
        TryDoSettlementGeneration(map, path, locationDef, faction, disableFog, destroyEverything,
            excludeColonists, excludePawns, contents);
    }

    public static bool TryDoSettlementGeneration(Map map, string path, LocationDef locationDef,
        Faction faction, bool disableFog, bool destroyEverything, bool excludeColonists,
        bool excludePawns, BlueprintContents contents)
    {
        var previousLocationData = SettlementUtility_AttackNow.locationData;
        var previousCaravanArrival = SettlementUtility_AttackNow.CaravanArrival;
        var previousCustomGeneration = SettlementUtility_AttackNow.CustomSettlementGeneration;

        SettlementUtility_AttackNow.locationData = null;
        SettlementUtility_AttackNow.CaravanArrival = false;
        SettlementUtility_AttackNow.CustomSettlementGeneration = false;
        var mapComp = map.GetComponent<MapComponentGeneration>();
        mapComp?.RequestMapMeshRegeneration();
        var scribeSessionStarted = false;
        try
        {
            if (locationDef is { factionDefForNPCsAndTurrets: not null })
            {
                faction = Find.FactionManager.FirstFactionOfDef(locationDef.factionDefForNPCsAndTurrets);
            }

            var thingsToDestroy = new List<Thing>();
            var tilesToProcess = new HashSet<IntVec3>();
            var mapSize = IntVec3.Invalid;
            var corpses = new List<Corpse>();
            var pawnCorpses = new List<Pawn>();
            var pawns = new List<Pawn>();
            var buildings = new List<Building>();
            var things = new List<Thing>();
            var filths = new List<Filth>();
            var plants = new List<Plant>();
            var terrains = new Dictionary<IntVec3, TerrainDef>();
            var roofs = new Dictionary<IntVec3, RoofDef>();
            var tilesToSpawnPawnsOnThem = new HashSet<IntVec3>();
            var mapSeed = -1;
            var hilliness = Hilliness.Flat;
            if (Scribe.mode != LoadSaveMode.Inactive)
            {
                throw new InvalidOperationException(
                    $"[SaveMaps] Cannot start blueprint loading while Scribe is already in mode {Scribe.mode}.");
            }

            Scribe.loader.InitLoading(path);
            scribeSessionStarted = true;
            EnsureBlueprintScribeLoading(path, "blueprint root");

            var savedContents = (int)BlueprintContents.All;
            Scribe_Values.Look(ref savedContents, "SavedContents", (int)BlueprintContents.All);
            EnsureBlueprintScribeLoading(path, "SavedContents");
            contents &= (BlueprintContents)savedContents;

            if ((contents & BlueprintContents.Pawns) != 0)
            {
                Scribe_Collections.Look(ref pawnCorpses, "PawnCorpses", LookMode.Deep);
                EnsureBlueprintScribeLoading(path, "PawnCorpses");
                Scribe_Collections.Look(ref corpses, "Corpses", LookMode.Deep);
                EnsureBlueprintScribeLoading(path, "Corpses");
                Scribe_Collections.Look(ref pawns, "Pawns", LookMode.Deep);
                EnsureBlueprintScribeLoading(path, "Pawns");
            }

            if ((contents & BlueprintContents.Buildings) != 0)
            {
                Scribe_Collections.Look(ref buildings, "Buildings", LookMode.Deep);
                EnsureBlueprintScribeLoading(path, "Buildings");
            }

            if ((contents & BlueprintContents.Filth) != 0)
            {
                Scribe_Collections.Look(ref filths, "Filths", LookMode.Deep);
                EnsureBlueprintScribeLoading(path, "Filths");
            }

            if ((contents & BlueprintContents.Items) != 0)
            {
                Scribe_Collections.Look(ref things, "Things", LookMode.Deep);
                EnsureBlueprintScribeLoading(path, "Things");
            }

            if ((contents & BlueprintContents.Plants) != 0)
            {
                Scribe_Collections.Look(ref plants, "Plants", LookMode.Deep);
                EnsureBlueprintScribeLoading(path, "Plants");
            }

            if ((contents & BlueprintContents.Terrain) != 0)
            {
                Scribe_Collections.Look(ref terrains, "Terrains", LookMode.Value, LookMode.Def, ref terrainKeys,
                    ref terrainValues);
                EnsureBlueprintScribeLoading(path, "Terrains");
            }

            if ((contents & BlueprintContents.Roofs) != 0)
            {
                Scribe_Collections.Look(ref roofs, "Roofs", LookMode.Value, LookMode.Def, ref roofsKeys, ref roofsValues);
                EnsureBlueprintScribeLoading(path, "Roofs");
            }

            Scribe_Collections.Look(ref tilesToSpawnPawnsOnThem, "tilesToSpawnPawnsOnThem", LookMode.Value);
            EnsureBlueprintScribeLoading(path, "tilesToSpawnPawnsOnThem");
            Scribe_Values.Look(ref mapSeed, "mapSeed");
            EnsureBlueprintScribeLoading(path, "mapSeed");
            Scribe_Values.Look(ref hilliness, "hilliness");
            EnsureBlueprintScribeLoading(path, "hilliness");
            Scribe_Values.Look(ref mapSize, "mapSize", IntVec3.Invalid);
            EnsureBlueprintScribeLoading(path, "mapSize");
            var riverOffsetSize = 0;
            Scribe_Values.Look(ref riverOffsetSize, "riverOffsetSize");
            EnsureBlueprintScribeLoading(path, "riverOffsetSize");
            if (riverOffsetSize < 0 || riverOffsetSize > 1000000)
            {
                throw new InvalidDataException(
                    $"[SaveMaps] Invalid riverOffsetSize {riverOffsetSize} in blueprint '{path}'.");
            }

            var riverOffsetMap = new byte[riverOffsetSize];
            DataExposeUtility.LookByteArray(ref riverOffsetMap, "riverOffsetMap");
            EnsureBlueprintScribeLoading(path, "riverOffsetMap");
            EnsureBlueprintScribeLoading(path, "before FinalizeLoading");
            Scribe.loader.FinalizeLoading();
            if (Scribe.mode != LoadSaveMode.Inactive)
            {
                throw new InvalidOperationException(
                    $"[SaveMaps] Scribe did not return to Inactive after loading blueprint '{path}'. Current mode: {Scribe.mode}.");
            }

            scribeSessionStarted = false;

            if (locationDef is { destroyEverythingOnTheMapBeforeGeneration: true } || destroyEverything)
            {
                var thingsToDespawn = map.listerThings.AllThings;
                if (thingsToDespawn is { Count: > 0 })
                {
                    for (var i = thingsToDespawn.Count - 1; i >= 0; i--)
                    {
                        try
                        {
                            if (excludeColonists && thingsToDespawn[i] is Pawn &&
                                (thingsToDespawn[i].Faction?.IsPlayer ?? false))
                            {
                                continue;
                            }

                            if (thingsToDespawn[i].Spawned)
                            {
                                thingsToDespawn[i].DeSpawn(DestroyMode.WillReplace);
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.Error(
                                $"4 Cant despawn: {thingsToDespawn[i]} - {thingsToDespawn[i].Position}error: {ex}");
                        }
                    }
                }

                var rooves = map.AllCells.Where(x => x.Roofed(map)).ToList();
                foreach (var cell in rooves)
                {
                    map.roofGrid.SetRoof(cell, null);
                }
            }

            if (excludePawns)
            {
                pawns?.Clear();
                pawnCorpses?.Clear();
                corpses?.Clear();
            }

            if (mapSize.IsValid && map.info.Size != mapSize)
            {
                map.info.Size = mapSize;
                var otherPawns = map.mapPawns.AllPawns;
                var toSpawn = new List<Pawn>();
                for (var i = otherPawns.Count - 1; i >= 0; i--)
                {
                    var pawn = otherPawns[i];
                    if (pawn.IsColonistPlayerControlled && (excludeColonists || !destroyEverything))
                    {
                        toSpawn.Add(pawn);
                    }

                    if (pawn.Spawned)
                    {
                        pawn.DeSpawn();
                    }
                }

                map.ConstructComponents();
                var cellIndices = map.cellIndices;
                if (fogGridField == null)
                {
                    throw new MissingFieldException(typeof(FogGrid).FullName, "fogGrid");
                }

                var fogGrid = fogGridField.GetValue(map.fogGrid) as bool[];
                if (fogGrid == null || fogGrid.Length != cellIndices.NumGridCells)
                {
                    fogGrid = new bool[cellIndices.NumGridCells];
                }

                Array.Fill(fogGrid, true);
                fogGridField.SetValue(map.fogGrid, fogGrid);

                if (Current.ProgramState == ProgramState.Playing)
                {
                    map.roofGrid.Drawer.SetDirty();
                }

                var terrainGrid = map.terrainGrid;
                foreach (var allCell in map.AllCells)
                {
                    try
                    {
                        terrainGrid.SetTerrain(allCell, TerrainDefOf.Sand);
                    }
                    catch
                    {
                        // ignored
                    }
                }

                map.areaManager.AddStartingAreas();
                map.weatherDecider.StartInitialWeather();
                map.FinalizeInit();

                foreach (var pawn in toSpawn)
                {
                    GenSpawn.Spawn(pawn, pawn.Position, map);
                }
            }

            if (corpses is null)
            {
                corpses = [];
            }
            else
            {
                corpses.RemoveAll(x => x is null);
            }

            pawnCorpses?.RemoveAll(x => x is null);

            if (pawns is null)
            {
                pawns = [];
            }
            else
            {
                pawns.RemoveAll(x => x is null);
            }

            if (buildings is null)
            {
                buildings = [];
            }
            else
            {
                buildings.RemoveAll(x => x is null);
            }

            if (things is null)
            {
                things = [];
            }
            else
            {
                things.RemoveAll(x => x is null);
            }

            if (filths is null)
            {
                filths = [];
            }
            else
            {
                filths.RemoveAll(x => x is null);
            }

            if (plants is null)
            {
                plants = [];
            }
            else
            {
                plants.RemoveAll(x => x is null);
            }

            var cells = new List<IntVec3>(tilesToSpawnPawnsOnThem);
            cells.AddRange(buildings.Select(x => x.Position).ToList());
            var centerCell = getCellCenterFor(cells);
            if (!centerCell.IsValid)
            {
                centerCell = map.Center;
            }

            var offset = locationDef is { disableCenterCellOffset: false }
                ? map.Center - centerCell
                : IntVec3.Zero;

            if (corpses is { Count: > 0 })
            {
                foreach (var corpse in corpses)
                {
                    try
                    {
                        var position = getOffsetPosition(locationDef, corpse.Position, offset);
                        if (position.InBounds(map))
                        {
                            GenSpawn.Spawn(corpse, position, map);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"1 Error in map generating, cant spawn {corpse} - {ex}");
                    }
                }
            }

            if (pawns is { Count: > 0 })
            {
                foreach (var pawn in pawns)
                {
                    var spawnPosition = IntVec3.Invalid;
                    try
                    {
                        spawnPosition = getOffsetPosition(locationDef, pawn.Position, offset);
                        if (!spawnPosition.InBounds(map))
                        {
                            continue;
                        }

                        pawn.SetFaction(Faction.OfPlayer);
                        pawn.pather = new Pawn_PathFollower(pawn);
                        GenSpawn.Spawn(pawn, spawnPosition, map);
                    }
                    catch (Exception ex)
                    {
                        // A Harmony postfix from another mod can throw after the pawn has
                        // been registered on the map. Do not leave that half-initialized
                        // pawn spawned when cleanup can safely be attempted.
                        var pawnId = pawn?.ThingID ?? "<null>";
                        var pawnDef = pawn?.def?.defName ?? "<unknown>";
                        if (pawn != null && pawn.Spawned && pawn.Map == map)
                        {
                            try
                            {
                                pawn.DeSpawn(DestroyMode.Vanish);
                            }
                            catch (Exception cleanupException)
                            {
                                Log.Error(
                                    $"[SaveMaps] Failed to remove partially spawned pawn {pawnId} ({pawnDef}) " +
                                    $"after spawn error: {cleanupException}");
                            }
                        }

                        Log.Error(
                            $"[SaveMaps] Failed to spawn imported pawn {pawnId} ({pawnDef}) at {spawnPosition}; " +
                            $"skipping this pawn and continuing the blueprint load: {ex}");
                    }
                }
            }

            foreach (var pawn in map.mapPawns.AllPawns)
            {
                pawn.jobs?.StopAll();
                pawn.pather?.StopDead();
            }

            if (tilesToSpawnPawnsOnThem is { Count: > 0 })
            {
                foreach (var tile in tilesToSpawnPawnsOnThem)
                {
                    var position = getOffsetPosition(locationDef, tile, offset);
                    try
                    {
                        if (position.InBounds(map))
                        {
                            var things2 = map.thingGrid.ThingsListAt(position);
                            foreach (var thing in things2)
                            {
                                if ((thing is Building && (contents & BlueprintContents.Buildings) != 0) ||
                                    (thing is Plant plant && plant.def != ThingDefOf.Plant_Grass &&
                                     (contents & BlueprintContents.Plants) != 0) ||
                                    (isChunk(thing) && (contents & BlueprintContents.Items) != 0))
                                {
                                    thingsToDestroy.Add(thing);
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"3 Error in map generating, cant spawn {position} - {ex}");
                    }
                }
            }

            if (thingsToDestroy is { Count: > 0 })
            {
                for (var i = thingsToDestroy.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        if (!thingsToDestroy[i].Spawned)
                        {
                            continue;
                        }

                        thingsToDestroy[i].DeSpawn(DestroyMode.WillReplace);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(
                            $"4 Cant despawn: {thingsToDestroy[i]} - {thingsToDestroy[i].Position}error: {ex}");
                    }
                }
            }

            if (buildings is { Count: > 0 })
            {
                foreach (var building in buildings)
                {
                    var position = getOffsetPosition(locationDef, building.Position, offset);
                    try
                    {
                        if (position.InBounds(map))
                        {
                            GenSpawn.Spawn(building, position, map, building.Rotation);
                            if (building.Faction != Faction.OfPlayer)
                            {
                                building.SetFaction(Faction.OfPlayer);
                            }

                            if (building is IThingHolder holder)
                            {
                                var innerThings = holder.GetDirectlyHeldThings();
                                foreach (var thing in innerThings)
                                {
                                    if (thing is Corpse { InnerPawn: null } corpse)
                                    {
                                        corpse.InnerPawn = PawnGenerator.GeneratePawn(
                                            new PawnGenerationRequest(PawnKindDefOf.Villager, faction));
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"5 Error in map generating, cant spawn {building} - {position} - {ex}");
                    }
                }
            }

            if (filths is { Count: > 0 })
            {
                foreach (var filth in filths)
                {
                    try
                    {
                        var position = getOffsetPosition(locationDef, filth.Position, offset);
                        if (position.InBounds(map))
                        {
                            GenSpawn.Spawn(filth, position, map);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"6.5 Error in map generating, cant spawn {filth} - {ex}");
                    }
                }
            }

            if (plants is { Count: > 0 })
            {
                foreach (var plant in plants)
                {
                    try
                    {
                        var position = getOffsetPosition(locationDef, plant.Position, offset);
                        if (position.InBounds(map) &&
                            map.fertilityGrid.FertilityAt(position) >= plant.def.plant.fertilityMin)
                        {
                            GenSpawn.Spawn(plant, position, map);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"6 Error in map generating, cant spawn {plant} - {ex}");
                    }
                }
            }

            var containers = map.listerThings.AllThings.Where(x => x is Building_Storage).ToList();
            if (things is { Count: > 0 })
            {
                foreach (var thing in things)
                {
                    try
                    {
                        var position = getOffsetPosition(locationDef, thing.Position, offset);
                        if (!position.InBounds(map))
                        {
                            continue;
                        }

                        GenSpawn.Spawn(thing, position, map);
                        if (locationDef is { moveThingsToShelves: true })
                        {
                            tryDistributeTo(thing, map, containers, faction != Faction.OfPlayer);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"7 Error in map generating, cant spawn {thing} - {ex}");
                    }
                }
            }

            if (locationDef is { moveThingsToShelves: true })
            {
                foreach (var item in map.listerThings.AllThings.Where(item => item.IsForbidden(Faction.OfPlayer)))
                {
                    tryDistributeTo(item, map, containers, faction != Faction.OfPlayer);
                }
            }

            if (terrains is { Count: > 0 })
            {
                foreach (var terrain in terrains)
                {
                    try
                    {
                        var position = getOffsetPosition(locationDef, terrain.Key, offset);
                        if (position.InBounds(map))
                        {
                            map.terrainGrid.SetTerrain(position, terrain.Value);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"8 Error in map generating, cant spawn {terrain.Key} - {ex}");
                    }
                }
            }

            if (roofs is { Count: > 0 })
            {
                foreach (var roof in roofs)
                {
                    try
                    {
                        var position = getOffsetPosition(locationDef, roof.Key, offset);
                        if (position.InBounds(map))
                        {
                            map.roofGrid.SetRoof(position, roof.Value);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"9 Error in map generating, cant spawn {roof.Key} - {ex}");
                    }
                }
            }

            if (mapSeed != -1 && (contents & BlueprintContents.Items) != 0)
            {
                var previousMapBeingGenerated = MapGenerator.mapBeingGenerated;
                Rand.PushState();
                try
                {
                    var seed = Rand.Seed = mapSeed;
                    Rand.Seed = seed;
                    RockNoises.Init(map);
                    var mapGeneratorDef = map.Parent.MapGeneratorDef;
                    var tmpGenSteps = (from x in mapGeneratorDef.genSteps orderby x.order, x.index select x).ToList();
                    MapGenerator.mapBeingGenerated = map;
                    foreach (var genStepDef in tmpGenSteps)
                    {
                        DeepProfiler.Start($"GenStep - {genStepDef}");
                        try
                        {
                            if (genStepDef == DefDatabase<GenStepDef>.GetNamed("RocksFromGrid"))
                            {
                                Rand.Seed = Gen.HashCombineInt(seed, getSeedPart(mapGeneratorDef, genStepDef));
                                GenStep_RocksFromGridCustom.Hilliness = hilliness;
                                var genStep = new GenStep_RocksFromGridCustom();
                                genStep.Generate(map, default);
                            }
                        }
                        catch (Exception arg)
                        {
                            Log.Error($"Error in GenStep: {arg}");
                        }
                        finally
                        {
                            DeepProfiler.End();
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Error($"Failed to generate gen steps: {ex}");
                }
                finally
                {
                    MapGenerator.mapBeingGenerated = previousMapBeingGenerated;
                    Rand.PopState();
                }
            }

            if (locationDef != null && (locationDef.percentOfDamagedWalls.HasValue ||
                                        locationDef.percentOfDestroyedWalls.HasValue ||
                                        locationDef.percentOfDamagedFurnitures.HasValue))
            {
                var walls = map.listerThings.AllThings
                    .Where(x => x.def.IsEdifice() && x.def.defName.ToLower().Contains("wall")).ToList();
                if (locationDef.percentOfDestroyedWalls.HasValue)
                {
                    var percent = locationDef.percentOfDestroyedWalls.Value.RandomInRange * 100f;
                    var countToTake = (int)(percent * walls.Count / 100f);
                    var wallsToDestroy = walls.InRandomOrder().Take(countToTake).ToList();
                    for (var num = wallsToDestroy.Count - 1; num >= 0; num--)
                    {
                        walls.Remove(wallsToDestroy[num]);
                        wallsToDestroy[num].DeSpawn();
                    }
                }

                if (locationDef.percentOfDamagedWalls.HasValue)
                {
                    var percent = locationDef.percentOfDamagedWalls.Value.RandomInRange * 100f;
                    var countToTake = (int)(percent * walls.Count / 100f);
                    var wallsToDamage = walls.InRandomOrder().Take(countToTake).ToList();
                    for (var num = wallsToDamage.Count - 1; num >= 0; num--)
                    {
                        var damagePercent = Rand.Range(0.3f, 0.6f);
                        var hitpointsToTake = (int)(wallsToDamage[num].MaxHitPoints * damagePercent);
                        wallsToDamage[num].HitPoints = hitpointsToTake;
                    }
                }

                if (locationDef.percentOfDamagedFurnitures.HasValue)
                {
                    var furnitures = map.listerThings.AllThings
                        .Where(x => !walls.Contains(x) && x.def.IsBuildingArtificial).ToList();
                    var percent = locationDef.percentOfDamagedFurnitures.Value.RandomInRange * 100f;
                    var countToTake = (int)(percent * furnitures.Count / 100f);
                    var furnituresToDamage = furnitures.InRandomOrder().Take(countToTake).ToList();
                    for (var num = furnituresToDamage.Count - 1; num >= 0; num--)
                    {
                        var damagePercent = Rand.Range(0.3f, 0.6f);
                        var hitpointsToTake = (int)(furnituresToDamage[num].MaxHitPoints * damagePercent);
                        furnituresToDamage[num].HitPoints = hitpointsToTake;
                    }
                }
            }

            if (faction.def.HasModExtension<SettlementOptionModExtension>())
            {
                var options = faction.def.GetModExtension<SettlementOptionModExtension>();
                if (options.removeVanillaGeneratedPawns)
                {
                    for (var i = map.mapPawns.PawnsInFaction(faction).Count - 1; i >= 0; i--)
                    {
                        map.mapPawns.PawnsInFaction(faction)[i].DeSpawn();
                    }
                }

                if (options.pawnsToGenerate is { Count: > 0 } &&
                    tilesToSpawnPawnsOnThem is { Count: > 0 })
                {
                    foreach (var pawn in options.pawnsToGenerate)
                    {
                        foreach (var unused in Enumerable.Range(1, (int)pawn.selectionWeight))
                        {
                            var settler = PawnGenerator.GeneratePawn(new PawnGenerationRequest(pawn.kind, faction));
                            try
                            {
                                var pos = tilesToSpawnPawnsOnThem.Where(x => map.thingGrid
                                    .ThingsListAt(x).Count(y => y is Building) == 0).RandomElement();
                                GenSpawn.Spawn(settler, pos, map);
                            }
                            catch (Exception ex)
                            {
                                Log.Error($"10 Error in map generating, cant spawn {settler} - {ex}");
                            }
                        }
                    }
                }
            }

            if (!disableFog)
            {
                try
                {
                    FloodFillerFog.DebugRefogMap(map);
                }
                catch
                {
                    foreach (var cell in map.AllCells)
                    {
                        if (tilesToProcess.Contains(cell) || cell.GetFirstBuilding(map) is Mineable)
                        {
                            continue;
                        }

                        var item = cell.GetFirstItem(map);

                        var room = item?.GetRoom();
                        if (room is { PsychologicallyOutdoors: true })
                        {
                            FloodFillerFog.FloodUnfog(cell, map);
                        }
                    }
                }

                mapComp.reFog = true;
            }

            mapComp.doGeneration = false;
            mapComp.path = null;
            SettlementUtility_AttackNow.CaravanArrival = false;
            map.regionAndRoomUpdater.Enabled = true;
            mapComp?.RequestMapMeshRegeneration();
            return true;
        }
        catch (Exception ex)
        {
            if (scribeSessionStarted)
            {
                // A failed ExposeData call may already have stopped the global Scribe session.
                // ForceStop also clears any remaining cross-reference/post-load state.
                Scribe.ForceStop();
            }

            Log.Error($"Error in DoSettlementGeneration: {ex}");

            // The map may have been resized or partially rebuilt before the error.
            // Defer a full mesh rebuild until the next map update, after any pending fog refresh.
            mapComp?.RequestMapMeshRegeneration();
            return false;
        }
        finally
        {
            if (mapComp != null)
            {
                mapComp.doGeneration = false;
                mapComp.path = "";
            }

            try
            {
                if (map?.regionAndRoomUpdater != null)
                {
                    map.regionAndRoomUpdater.Enabled = true;
                }
            }
            catch (Exception recoveryException)
            {
                Log.Error($"[SaveMaps] Could not restore region updates after blueprint loading: {recoveryException}");
            }

            mapComp?.RequestMapMeshRegeneration();
            // Restore the caller's state instead of clearing shared flags. Map generation may
            // be nested inside AttackNow or a caravan arrival scope.
            SettlementUtility_AttackNow.CaravanArrival = previousCaravanArrival;
            SettlementUtility_AttackNow.CustomSettlementGeneration = previousCustomGeneration;
            SettlementUtility_AttackNow.locationData = previousLocationData;
        }
    }

    private static int getSeedPart(MapGeneratorDef def, GenStepDef genStepDef)
    {
        var seedPart = genStepDef.genStep.SeedPart;
        var num = 0;
        var firstDef = def.genSteps.OrderBy(x => x.index).FirstOrDefault(x => x == genStepDef);
        var index = def.genSteps.OrderBy(x => x.index).ToList().IndexOf(firstDef);
        for (var i = 0; i < index; i++)
        {
            if (def.genSteps[i].genStep.SeedPart == seedPart)
            {
                num++;
            }
        }

        return seedPart + num;
    }

    public static void InitialiseLocationGeneration(Map map, FileInfo file, LocationDef locationDef)
    {
        if (locationDef == null || file == null)
        {
            return;
        }

        var comp = map.GetComponent<MapComponentGeneration>();
        if (comp.path.Length != 0)
        {
            return;
        }

        comp.doGeneration = true;
        comp.path = file.FullName;
        comp.locationDef = locationDef;
    }

    private static void tryDistributeTo(Thing thing, Map map, List<Thing> containers, bool setForbidden)
    {
        var containerPlaces = new Dictionary<Thing, List<IntVec3>>();
        for (var num = containers.Count - 1; num >= 0; num--)
        {
            var c = containers[num];
            foreach (var pos in c.OccupiedRect().Cells)
            {
                var canPlace = true;
                foreach (var t in pos.GetThingList(map))
                {
                    if (t == c || t is Filth)
                    {
                        continue;
                    }

                    canPlace = false;
                    break;
                }

                if (!canPlace)
                {
                    continue;
                }

                if (containerPlaces.ContainsKey(c))
                {
                    containerPlaces[c].Add(pos);
                }
                else
                {
                    containerPlaces[c] = [pos];
                }
            }
        }

        if (!containerPlaces.Any())
        {
            return;
        }

        var container =
            (Building_Storage)GenClosest.ClosestThing_Global(thing.Position, containerPlaces.Keys, 9999f);
        if (container == null || !containerPlaces.TryGetValue(container, out var positions))
        {
            return;
        }

        var randomPosition = positions.RandomElement();
        containerPlaces[container].Remove(randomPosition);
        thing.Position = randomPosition;
        if (setForbidden)
        {
            thing.SetForbidden(true);
        }

        if (!containerPlaces[container].Any())
        {
            containerPlaces.Remove(container);
        }
    }
}