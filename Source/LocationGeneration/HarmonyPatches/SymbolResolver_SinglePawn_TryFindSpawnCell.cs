using HarmonyLib;
using RimWorld.BaseGen;
using Verse;

namespace LocationGeneration;

[HarmonyPatch(typeof(SymbolResolver_SinglePawn), nameof(SymbolResolver_SinglePawn.TryFindSpawnCell))]
public static class SymbolResolver_SinglePawn_TryFindSpawnCell
{
    public static void Postfix(ResolveParams rp, ref IntVec3 cell)
    {
        if (!SettlementUtility_AttackNow.CustomSettlementGeneration &&
            SettlementUtility_AttackNow.locationData?.locationDef == null)
        {
            return;
        }

        var map = BaseGen.globalSettings?.map;
        if (map == null)
        {
            return;
        }

        if (CellFinder.TryFindRandomCellInsideWith(rp.rect,
                x => x.Standable(map) &&
                     (rp.singlePawnSpawnCellExtraPredicate == null || rp.singlePawnSpawnCellExtraPredicate(x)),
                out var customCell))
        {
            cell = customCell;
        }
    }
}