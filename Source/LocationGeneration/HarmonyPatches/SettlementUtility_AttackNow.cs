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

    public static void Prefix(ref Settlement settlement)
    {
        var filePreset = SettlementGeneration.GetPresetFor(settlement, out var locationDef);
        if (filePreset == null)
        {
            return;
        }

        locationData = new LocationData { file = filePreset, locationDef = locationDef };
        CustomSettlementGeneration = true;
    }

    public static void Postfix()
    {
        ResetCustomGenerationState();
    }

    public static Exception Finalizer(Exception __exception)
    {
        ResetCustomGenerationState();
        return __exception;
    }

    private static void ResetCustomGenerationState()
    {
        CustomSettlementGeneration = false;
        locationData = null;
    }

    public class LocationData
    {
        public FileInfo file;
        public LocationDef locationDef;
    }
}