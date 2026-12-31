using System;
using System.IO;
using HarmonyLib;
using RimWorld.Planet;

namespace LocationGeneration;

[HarmonyPatch(typeof(SettlementUtility), "AttackNow")]
public static class SettlementUtility_AttackNow
{
    public static bool CustomSettlementGeneration;
    public static bool CaravanArrival;
    public static LocationData locationData;

    private sealed class CustomGenerationState
    {
        public bool WasCustomGeneration;
        public LocationData PreviousLocationData;
    }

    public static void Prefix(ref Settlement settlement, out CustomGenerationState __state)
    {
        __state = new CustomGenerationState
        {
            WasCustomGeneration = CustomSettlementGeneration,
            PreviousLocationData = locationData
        };

        var filePreset = SettlementGeneration.GetPresetFor(settlement, out var locationDef);
        if (filePreset == null)
        {
            return;
        }

        locationData = new LocationData { file = filePreset, locationDef = locationDef };
        CustomSettlementGeneration = true;
    }

    public static void Postfix(CustomGenerationState __state)
    {
        RestoreCustomGenerationState(__state);
    }

    public static Exception Finalizer(Exception __exception, CustomGenerationState __state)
    {
        RestoreCustomGenerationState(__state);
        return __exception;
    }

    private static void RestoreCustomGenerationState(CustomGenerationState state)
    {
        if (state == null)
        {
            return;
        }

        CustomSettlementGeneration = state.WasCustomGeneration;
        locationData = state.PreviousLocationData;
    }

    public class LocationData
    {
        public FileInfo file;
        public LocationDef locationDef;
    }
}