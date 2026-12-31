using System;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace LocationGeneration;

[HarmonyPatch(typeof(CaravanArrivalAction_VisitSettlement), nameof(CaravanArrivalAction_VisitSettlement.Arrived))]
public static class CaravanArrivalAction_VisitSettlement_Arrived
{
    public static void Prefix(out bool __state)
    {
        __state = SettlementUtility_AttackNow.CaravanArrival;
        if (LocationGenerationMod.Settings is null || !LocationGenerationMod.Settings.allowVisitingSettlements)
        {
            return;
        }

        SettlementUtility_AttackNow.CaravanArrival = true;
    }

    public static void Postfix(Caravan caravan, Settlement ___settlement)
    {
        if (LocationGenerationMod.Settings is null || !LocationGenerationMod.Settings.allowVisitingSettlements)
        {
            return;
        }

        if (!___settlement.HasMap)
        {
            LongEventHandler.QueueLongEvent(delegate
            {
                var previousArrival = SettlementUtility_AttackNow.CaravanArrival;
                var previousCustomGeneration = SettlementUtility_AttackNow.CustomSettlementGeneration;
                var previousLocationData = SettlementUtility_AttackNow.locationData;
                try
                {
                    var filePreset = SettlementGeneration.GetPresetFor(___settlement, out var locationDef);
                    if (filePreset != null)
                    {
                        SettlementUtility_AttackNow.CustomSettlementGeneration = true;
                        SettlementUtility_AttackNow.locationData = new SettlementUtility_AttackNow.LocationData
                            { file = filePreset, locationDef = locationDef };
                    }

                    // Prevent MapGenerator's postfix from starting a second pass for this caravan encounter.
                    SettlementUtility_AttackNow.CaravanArrival = true;
                    var orGenerateMap = GetOrGenerateMapUtility.GetOrGenerateMap(___settlement.Tile, null);
                    CaravanEnterMapUtility.Enter(caravan, orGenerateMap, CaravanEnterMode.Edge, 0, true);

                    if (filePreset != null)
                    {
                        SettlementGeneration.InitialiseLocationGeneration(orGenerateMap, filePreset, locationDef);
                    }
                }
                finally
                {
                    SettlementUtility_AttackNow.CaravanArrival = previousArrival;
                    SettlementUtility_AttackNow.CustomSettlementGeneration = previousCustomGeneration;
                    SettlementUtility_AttackNow.locationData = previousLocationData;
                }
            }, "GeneratingMapForNewEncounter", false, null);
            return;
        }

        var orGenerateMap2 = GetOrGenerateMapUtility.GetOrGenerateMap(___settlement.Tile, null);
        CaravanEnterMapUtility.Enter(caravan, orGenerateMap2, CaravanEnterMode.Edge, 0, true);
    }

    public static Exception Finalizer(Exception __exception, bool __state)
    {
        SettlementUtility_AttackNow.CaravanArrival = __state;
        return __exception;
    }
}