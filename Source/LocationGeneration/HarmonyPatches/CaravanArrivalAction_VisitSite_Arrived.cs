using System;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace LocationGeneration;

[HarmonyPatch(typeof(CaravanArrivalAction_VisitSite), nameof(CaravanArrivalAction_VisitSite.Arrived))]
public static class CaravanArrivalAction_VisitSite_Arrived
{
    public static void Prefix(out bool __state)
    {
        __state = SettlementUtility_AttackNow.CaravanArrival;
        SettlementUtility_AttackNow.CaravanArrival = true;
    }

    public static void Postfix(Caravan caravan, Site ___site)
    {
        if (___site.HasMap)
        {
            return;
        }

        LongEventHandler.QueueLongEvent(delegate
        {
            var previousArrival = SettlementUtility_AttackNow.CaravanArrival;
            var previousCustomGeneration = SettlementUtility_AttackNow.CustomSettlementGeneration;
            var previousLocationData = SettlementUtility_AttackNow.locationData;
            try
            {
                var filePreset = SettlementGeneration.GetPresetFor(___site, out var locationDef);
                if (filePreset != null)
                {
                    SettlementUtility_AttackNow.CustomSettlementGeneration = true;
                    SettlementUtility_AttackNow.locationData = new SettlementUtility_AttackNow.LocationData
                        { file = filePreset, locationDef = locationDef };
                }

                SettlementUtility_AttackNow.CaravanArrival = true;
                var orGenerateMap = GetOrGenerateMapUtility.GetOrGenerateMap(___site.Tile, null);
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
    }

    public static Exception Finalizer(Exception __exception, bool __state)
    {
        SettlementUtility_AttackNow.CaravanArrival = __state;
        return __exception;
    }
}