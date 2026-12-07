using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace OP12SlotPatch
{
    [BepInPlugin("com.tuanb.op12slotpatch", "OP 12 Slot Patch", "1.3.0")]
    public class OP12SlotPatchPlugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        private const int MaxSupportedSlots = 12;

        private void Awake()
        {
            Log = Logger;
            var harmony = new Harmony("com.tuanb.op12slotpatch");
            harmony.PatchAll(typeof(CardOpeningSequencePatch));
            PatchEplGeneratePackContent(harmony);
            Log.LogMessage("OP12SlotPatch v1.3.0 loaded (12-card generation + Update transpiler + dynamic 7/12 slot pool).");
        }

        private void PatchEplGeneratePackContent(Harmony harmony)
        {
            try
            {
                var itemServiceType = AccessTools.TypeByName("EnhancedPrefabLoader.Core.Services.ItemService");
                if (itemServiceType == null)
                {
                    Log.LogWarning("EnhancedPrefabLoader ItemService not found; 12-card generation hook skipped.");
                    return;
                }
                var target = AccessTools.Method(itemServiceType, "GeneratePackContent", new Type[] { typeof(EItemType) });
                var postfix = AccessTools.Method(typeof(OP12SlotPatchPlugin), "GeneratePackContent_Postfix");
                if (target != null && postfix != null)
                {
                    harmony.Patch(target, null, new HarmonyMethod(postfix));
                    Log.LogMessage("Patched EnhancedPrefabLoader ItemService.GeneratePackContent for 12-card packs.");
                }
            }
            catch (Exception ex)
            {
                Log.LogError("Failed to patch ItemService.GeneratePackContent: " + ex);
            }
        }

        private static void GeneratePackContent_Postfix(EItemType pack, ref List<CardData> __result)
        {
            try
            {
                if (__result == null || __result.Count == 0 || __result.Count >= 12)
                    return;

                // Check EPL LookupLibrary for this pack's GenerationData
                var runtimeType = AccessTools.TypeByName("EnhancedPrefabLoader.Core.EplRuntimeData");
                if (runtimeType == null) return;

                var assets = Traverse.Create(runtimeType).Property("Assets").GetValue();
                if (assets == null) return;

                var lookupLib = Traverse.Create(assets).Property("LookupLibrary").GetValue();
                var genLookup = Traverse.Create(lookupLib).Property("GenerationDataLookup").GetValue() as System.Collections.IDictionary;
                if (genLookup == null || !genLookup.Contains(pack)) return;

                var genData = genLookup[pack];
                var slotWeights = Traverse.Create(genData).Property("PackSlotWeights").GetValue() as System.Collections.IDictionary;
                int slotCount = slotWeights != null ? slotWeights.Count : 0;

                // Only expand to 12 if the pack is configured for >7 slots (or is an OP/EB/PRB/ST pack)
                string itemName = pack.ToString();
                bool isOpPack = itemName.StartsWith("op", StringComparison.OrdinalIgnoreCase)
                             || itemName.StartsWith("eb", StringComparison.OrdinalIgnoreCase)
                             || itemName.StartsWith("prb", StringComparison.OrdinalIgnoreCase)
                             || itemName.StartsWith("ykST", StringComparison.OrdinalIgnoreCase);

                if (slotCount <= 7 && !isOpPack)
                    return;

                int initialCount = __result.Count;
                var expansion = (ECardExpansionType)Traverse.Create(genData).Property("Expansion").GetValue();
                var cardExpLib = Traverse.Create(assets).Property("CardExpansionLibrary").GetValue();
                var expDataDict = Traverse.Create(cardExpLib).Property("CardExpansionData").GetValue() as System.Collections.IDictionary;
                if (expDataDict == null || !expDataDict.Contains(expansion)) return;

                var modExpData = expDataDict[expansion];
                var monsterList = Traverse.Create(modExpData).Property("MonsterDataList").GetValue() as List<MonsterData>;
                var cardsDict = Traverse.Create(modExpData).Property("Cards").GetValue() as System.Collections.IDictionary;
                bool hasRandomFoils = (bool)Traverse.Create(modExpData).Property("HasRandomFoils").GetValue();
                float foilChance = (float)Traverse.Create(modExpData).Property("FoilChance").GetValue();

                if (monsterList == null || monsterList.Count == 0 || cardsDict == null)
                    return;

                // Filter strictly to Common / Uncommon cards for filler slots so rare/chase/hit rates are NEVER inflated
                var commonPool = new List<MonsterData>();
                var fallbackPool = new List<MonsterData>();
                for (int i = 0; i < monsterList.Count; i++)
                {
                    var m = monsterList[i];
                    if (m == null || !cardsDict.Contains(m.MonsterType)) continue;
                    fallbackPool.Add(m);

                    string rName = m.Rarity.ToString();
                    if (rName == "Common" || rName == "Uncommon" || rName == "ykCommon" || rName == "ykUncommon")
                        commonPool.Add(m);
                }
                var pool = commonPool.Count > 0 ? commonPool : fallbackPool;
                if (pool.Count == 0) return;

                // Insert filler Common/Uncommon cards at the front so the last slots remain the Rare & Hit cards
                int needed = 12 - __result.Count;
                for (int i = 0; i < needed; i++)
                {
                    var picked = pool[UnityEngine.Random.Range(0, pool.Count)];
                    var modCard = cardsDict[picked.MonsterType];
                    var cardData = Traverse.Create(modCard).Method("ToCardData").GetValue() as CardData;
                    if (cardData != null)
                    {
                        if (hasRandomFoils && UnityEngine.Random.value < foilChance)
                            cardData.isFoil = true;
                        __result.Insert(0, cardData);
                    }
                    else
                    {
                        break;
                    }
                }

                if (Log != null)
                {
                    Log.LogMessage("GeneratePackContent_Postfix: item=" + itemName + ", slotWeights=" + slotCount + ", expanded " + initialCount + " -> " + __result.Count);
                }
            }
            catch (Exception ex)
            {
                if (Log != null) Log.LogError("GeneratePackContent_Postfix failed: " + ex);
            }
        }

        public static int GetActiveCardCount(CardOpeningSequence seq)
        {
            var manual = AccessTools.Field(typeof(CardOpeningSequence), "m_ManualOpenCardDataList").GetValue(seq) as List<CardData>;
            if (manual != null && manual.Count > 0)
                return manual.Count;
            var ui = AccessTools.Field(typeof(CardOpeningSequence), "m_Card3dUIList").GetValue(seq) as List<Card3dUIGroup>;
            return ui != null && ui.Count > 0 ? ui.Count : 7;
        }

        public static int GetActiveCardCountMinusOne(CardOpeningSequence seq)
        {
            return Math.Max(0, GetActiveCardCount(seq) - 1);
        }

        [HarmonyPatch(typeof(CardOpeningSequence))]
        private static class CardOpeningSequencePatch
        {
            private static readonly List<Card3dUIGroup> PoolCards = new List<Card3dUIGroup>();
            private static readonly List<Animation> PoolAnims = new List<Animation>();
            private static readonly List<Transform> PoolPositions = new List<Transform>();
            private static readonly List<Vector3> OrigPositions = new List<Vector3>();
            private static readonly List<Vector3> OrigCardLocalPositions = new List<Vector3>();
            private static bool _poolInitialized = false;

            [HarmonyPatch("Start")]
            [HarmonyPostfix]
            private static void Start_Postfix(CardOpeningSequence __instance)
            {
                EnsurePool(__instance);
            }

            [HarmonyPatch("OpenScreen")]
            [HarmonyPrefix]
            [HarmonyPriority(Priority.First)]
            private static void OpenScreen_Prefix(CardOpeningSequence __instance)
            {
                // Always restore full 12-slot capacity BEFORE OpenScreenPrefix runs so EPL doesn't cap at 7!
                EnsurePool(__instance);
                var card3dList = AccessTools.Field(typeof(CardOpeningSequence), "m_Card3dUIList").GetValue(__instance) as List<Card3dUIGroup>;
                var animList = AccessTools.Field(typeof(CardOpeningSequence), "m_CardAnimList").GetValue(__instance) as List<Animation>;
                var posList = AccessTools.Field(typeof(CardOpeningSequence), "m_ShowAllCardPosList").GetValue(__instance) as List<Transform>;

                if (card3dList != null && animList != null && posList != null && PoolCards.Count >= MaxSupportedSlots)
                {
                    card3dList.Clear();
                    animList.Clear();
                    posList.Clear();
                    for (int i = 0; i < PoolCards.Count; i++)
                    {
                        card3dList.Add(PoolCards[i]);
                        animList.Add(PoolAnims[i]);
                        posList.Add(PoolPositions[i]);
                        if (PoolCards[i] != null)
                        {
                            PoolCards[i].gameObject.SetActive(false);
                            if (i < OrigCardLocalPositions.Count)
                                PoolCards[i].transform.localPosition = OrigCardLocalPositions[i];
                        }
                    }
                }
            }

            [HarmonyPatch("OpenScreen")]
            [HarmonyPostfix]
            private static void OpenScreen_Postfix(CardOpeningSequence __instance)
            {
                try
                {
                    EnsurePool(__instance);

                    var manual = AccessTools.Field(typeof(CardOpeningSequence), "m_ManualOpenCardDataList").GetValue(__instance) as List<CardData>;
                    var rolled = AccessTools.Field(typeof(CardOpeningSequence), "m_RolledCardDataList").GetValue(__instance) as List<CardData>;
                    var card3dList = AccessTools.Field(typeof(CardOpeningSequence), "m_Card3dUIList").GetValue(__instance) as List<Card3dUIGroup>;
                    var animList = AccessTools.Field(typeof(CardOpeningSequence), "m_CardAnimList").GetValue(__instance) as List<Animation>;
                    var posList = AccessTools.Field(typeof(CardOpeningSequence), "m_ShowAllCardPosList").GetValue(__instance) as List<Transform>;

                    int targetCount = (manual != null && manual.Count > 0) ? manual.Count : 7;
                    if (targetCount > PoolCards.Count) targetCount = PoolCards.Count;

                    // Sync active lists to exact card count for this pack (7 for vanilla, 12 for OP)
                    card3dList.Clear();
                    animList.Clear();
                    posList.Clear();

                    for (int i = 0; i < PoolCards.Count; i++)
                    {
                        if (i < targetCount)
                        {
                            card3dList.Add(PoolCards[i]);
                            animList.Add(PoolAnims[i]);
                            posList.Add(PoolPositions[i]);
                        }
                        else
                        {
                            if (PoolCards[i] != null) PoolCards[i].gameObject.SetActive(false);
                        }
                    }

                    // Arrange ShowAllCardPosList: original layout for <=7, 2x6 grid for >7
                    if (targetCount <= OrigPositions.Count)
                    {
                        for (int i = 0; i < targetCount; i++)
                            posList[i].localPosition = OrigPositions[i];
                    }
                    else
                    {
                        float minX = OrigPositions[0].x;
                        float maxX = OrigPositions[OrigPositions.Count - 1].x;
                        float spanX = Math.Abs(maxX - minX);
                        if (spanX < 0.01f) spanX = 1.2f;
                        float midX = (minX + maxX) * 0.5f;
                        float baseY = OrigPositions[0].y;
                        float baseZ = OrigPositions[0].z;
                        float dx = spanX / 5.0f;
                        float dy = spanX * 0.28f;
                        int cols = 6;
                        for (int i = 0; i < targetCount; i++)
                        {
                            int row = i / cols;
                            int col = i % cols;
                            float x = midX + (col - 2.5f) * dx;
                            float y = baseY + (0.5f - row) * dy;
                            posList[i].localPosition = new Vector3(x, y, baseZ);
                            posList[i].localRotation = PoolPositions[0].localRotation;
                            posList[i].localScale = PoolPositions[0].localScale;
                        }
                    }

                    if (manual != null)
                    {
                        for (int i = 0; i < Math.Min(manual.Count, card3dList.Count); i++)
                        {
                            if (card3dList[i] != null && card3dList[i].m_CardUI != null)
                            {
                                card3dList[i].m_CardUI.SetCardUI(manual[i]);
                            }
                        }
                    }

                    if (Log != null)
                    {
                        Log.LogMessage("OpenScreen_Postfix: rolled=" + (rolled != null ? rolled.Count : -1)
                            + ", manual=" + (manual != null ? manual.Count : -1)
                            + ", ui=" + card3dList.Count + ", anim=" + animList.Count + ", pos=" + posList.Count);
                    }
                }
                catch (Exception ex)
                {
                    if (Log != null) Log.LogError("OpenScreen_Postfix failed: " + ex);
                }
            }

            [HarmonyPatch("Update")]
            [HarmonyTranspiler]
            private static IEnumerable<CodeInstruction> Update_Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var codes = new List<CodeInstruction>(instructions);
                var openedField = AccessTools.Field(typeof(CardOpeningSequence), "m_CurrentOpenedCardIndex");
                var getCount = AccessTools.Method(typeof(OP12SlotPatchPlugin), "GetActiveCardCount");
                var getCountMinusOne = AccessTools.Method(typeof(OP12SlotPatchPlugin), "GetActiveCardCountMinusOne");

                int replaced6 = 0;
                int replaced7 = 0;

                for (int i = 1; i < codes.Count; i++)
                {
                    if (codes[i - 1].opcode == OpCodes.Ldfld && Equals(codes[i - 1].operand, openedField))
                    {
                        if (codes[i].opcode == OpCodes.Ldc_I4_6)
                        {
                            codes[i] = new CodeInstruction(OpCodes.Call, getCountMinusOne);
                            codes.Insert(i, new CodeInstruction(OpCodes.Ldarg_0));
                            replaced6++;
                            i++;
                        }
                        else if (codes[i].opcode == OpCodes.Ldc_I4_7)
                        {
                            codes[i] = new CodeInstruction(OpCodes.Call, getCount);
                            codes.Insert(i, new CodeInstruction(OpCodes.Ldarg_0));
                            replaced7++;
                            i++;
                        }
                    }
                }

                if (Log != null)
                    Log.LogMessage("Update_Transpiler patched m_CurrentOpenedCardIndex bounds: replaced6=" + replaced6 + ", replaced7=" + replaced7);

                return codes;
            }

            private static void EnsurePool(CardOpeningSequence seq)
            {
                if (_poolInitialized && PoolCards.Count >= MaxSupportedSlots && PoolCards[0] != null)
                    return;

                var card3dList = AccessTools.Field(typeof(CardOpeningSequence), "m_Card3dUIList").GetValue(seq) as List<Card3dUIGroup>;
                var animList = AccessTools.Field(typeof(CardOpeningSequence), "m_CardAnimList").GetValue(seq) as List<Animation>;
                var posList = AccessTools.Field(typeof(CardOpeningSequence), "m_ShowAllCardPosList").GetValue(seq) as List<Transform>;

                if (card3dList == null || animList == null || posList == null)
                    return;
                if (card3dList.Count == 0 || animList.Count == 0 || posList.Count == 0)
                    return;

                PoolCards.Clear();
                PoolAnims.Clear();
                PoolPositions.Clear();
                OrigPositions.Clear();
                OrigCardLocalPositions.Clear();

                for (int i = 0; i < card3dList.Count; i++)
                {
                    PoolCards.Add(card3dList[i]);
                    OrigCardLocalPositions.Add(card3dList[i].transform.localPosition);
                }
                for (int i = 0; i < animList.Count; i++) PoolAnims.Add(animList[i]);
                for (int i = 0; i < posList.Count; i++)
                {
                    PoolPositions.Add(posList[i]);
                    OrigPositions.Add(posList[i].localPosition);
                }

                var templateCard = PoolCards[0];
                var templateAnim = PoolAnims[0];
                bool animIsParent = templateCard.transform.IsChildOf(templateAnim.transform) && templateAnim.gameObject != templateCard.gameObject;

                while (PoolCards.Count < MaxSupportedSlots || PoolAnims.Count < MaxSupportedSlots)
                {
                    int slotNum = Math.Max(PoolCards.Count, PoolAnims.Count) + 1;
                    if (animIsParent)
                    {
                        var animGo = UnityEngine.Object.Instantiate(templateAnim.gameObject, templateAnim.transform.parent) as GameObject;
                        animGo.name = templateAnim.gameObject.name + "_Slot" + slotNum;
                        animGo.SetActive(false);

                        var cloneAnim = animGo.GetComponent<Animation>();
                        var cloneCard = animGo.GetComponentInChildren<Card3dUIGroup>(true);
                        if (cloneCard != null)
                        {
                            cloneCard.gameObject.SetActive(false);
                            if (cloneCard.m_CardUI != null)
                                cloneCard.m_CardUI.InitCard3dUIGroup(cloneCard);
                        }

                        if (PoolAnims.Count < MaxSupportedSlots) PoolAnims.Add(cloneAnim);
                        if (PoolCards.Count < MaxSupportedSlots && cloneCard != null) PoolCards.Add(cloneCard);
                    }
                    else
                    {
                        var cloneGo = UnityEngine.Object.Instantiate(templateCard.gameObject, templateCard.transform.parent) as GameObject;
                        cloneGo.name = templateCard.gameObject.name + "_Slot" + slotNum;
                        cloneGo.SetActive(false);

                        var cloneCard = cloneGo.GetComponent<Card3dUIGroup>();
                        if (cloneCard != null && cloneCard.m_CardUI != null)
                            cloneCard.m_CardUI.InitCard3dUIGroup(cloneCard);

                        var cloneAnim = cloneGo.GetComponent<Animation>() ?? cloneGo.GetComponentInChildren<Animation>(true);

                        if (PoolCards.Count < MaxSupportedSlots && cloneCard != null) PoolCards.Add(cloneCard);
                        if (PoolAnims.Count < MaxSupportedSlots)
                        {
                            if (cloneAnim != null)
                            {
                                PoolAnims.Add(cloneAnim);
                            }
                            else
                            {
                                var animGo = UnityEngine.Object.Instantiate(templateAnim.gameObject, templateAnim.transform.parent) as GameObject;
                                animGo.name = templateAnim.gameObject.name + "_Slot" + slotNum;
                                animGo.SetActive(false);
                                PoolAnims.Add(animGo.GetComponent<Animation>());
                            }
                        }
                    }
                }

                var basePos = PoolPositions[0];
                while (PoolPositions.Count < MaxSupportedSlots)
                {
                    var posGo = new GameObject("ShowAllCardPos_" + (PoolPositions.Count + 1));
                    posGo.transform.SetParent(basePos.parent, false);
                    posGo.transform.localRotation = basePos.localRotation;
                    posGo.transform.localScale = basePos.localScale;
                    PoolPositions.Add(posGo.transform);
                }

                // Fit all 12 cards into the exact same Z-span as the original 7 cards (0.0000 .. 0.0060) so the stack never pokes through the pack mesh
                int origCardCount = OrigCardLocalPositions.Count;
                if (origCardCount >= 2)
                {
                    Vector3 startPos = OrigCardLocalPositions[0];
                    Vector3 endPos = OrigCardLocalPositions[origCardCount - 1];
                    OrigCardLocalPositions.Clear();
                    for (int i = 0; i < PoolCards.Count; i++)
                    {
                        float t = (PoolCards.Count > 1) ? ((float)i / (float)(PoolCards.Count - 1)) : 0f;
                        Vector3 pos = Vector3.Lerp(startPos, endPos, t);
                        OrigCardLocalPositions.Add(pos);
                        if (PoolCards[i] != null)
                            PoolCards[i].transform.localPosition = pos;
                    }
                }

                _poolInitialized = true;
                if (Log != null)
                {
                    string posDump = "";
                    for (int i = 0; i < OrigPositions.Count; i++)
                        posDump += "[" + i + "]=" + OrigPositions[i].ToString("F3") + " ";
                    Log.LogMessage("EnsurePool ready: cards=" + PoolCards.Count + ", anims=" + PoolAnims.Count + ", pos=" + PoolPositions.Count
                        + ", card0Pos=" + OrigCardLocalPositions[0].ToString("F4")
                        + ", card6Pos=" + OrigCardLocalPositions[Math.Min(6, OrigCardLocalPositions.Count - 1)].ToString("F4")
                        + ", card11Pos=" + OrigCardLocalPositions[OrigCardLocalPositions.Count - 1].ToString("F4"));
                    Log.LogMessage("OrigPositions: " + posDump);
                }
            }
        }
    }
}
