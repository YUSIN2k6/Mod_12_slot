# OP 12 Slot Patch (`OP12SlotPatch`)

A BepInEx 5 plugin for **TCG Card Shop Simulator** that expands **One Piece TCG** (`ykOnePieceTCG_prefabLoader`) booster packs from the vanilla 7-card limit to the authentic English **12-card booster pack** experience—without modifying base game files or requiring `TextureReplacer` / `PTCGO EPL API Extender`.

---

## Features

- **Authentic 12-Card One Piece Packs**: Expands `OP*`, `EB*`, `PRB*`, and `ykST*` packs to 12 cards per pack.
- **Preserves Original Pull Rates**: Extra filler slots are strictly drawn from `Common` / `Uncommon` pools and inserted at the front of the pack, keeping the Rare (`Slot 11`) and Main Hit (`Slot 12`) slots at their exact original probabilities (SR, Leader, SEC, AA, Manga Rare).
- **2x6 Summary Grid & Full 12-Card Reveal**:
  - Dynamically clones and pools 12 `Card3dUIGroup` + `Animation` + `ShowAllCardPos` slots.
  - Compresses the card stack Z-depth (`0.0000`–`0.0060`) so 12 cards fit cleanly inside the unopened pack mesh without clipping.
  - Transpiles `CardOpeningSequence.Update` to replace hardcoded `6`/`7` loop bounds with dynamic card count checks, revealing all 12 cards one-by-one and displaying them in a clean **2 rows x 6 columns** grid.
- **Auto Pack Opener Machine Support**: Hooks `EnhancedPrefabLoader.Core.Services.ItemService.GeneratePackContent`, so both manual opening and `InteractableAutoPackOpener` machines dispense all 12 cards.
- **Zero Impact on Vanilla Packs**: Base game 7-card packs (Tetramon, Destiny, etc.) automatically resize back to 7 slots with their original layout.

---

## Requirements

- **TCG Card Shop Simulator**
- **BepInEx 5.x** (tested on `5.4.23.2`)
- **EnhancedPrefabLoader** (`EnhancedPrefabLoader.dll` & `EnhancedPrefabLoader.API.dll`)
- **ykOnePieceTCG_prefabLoader** (One Piece TCG mod)

---

## Installation

1. Download and extract the release archive.
2. Copy the `BepInEx` folder into your game's root directory (where `Card Shop Simulator.exe` is located), so the final path is:
   ```text
   <GameRoot>\BepInEx\plugins\OP12SlotPatch\OP12SlotPatch.dll
   ```
3. Launch the game. No JSON edits or manual DLL patching are required.

### Uninstallation

Delete `<GameRoot>\BepInEx\plugins\OP12SlotPatch\`.

---

## Technical Architecture (How It Works)

1. **`ItemService.GeneratePackContent` (Postfix)**:
   - Detects `ykOnePieceTCG_prefabLoader` packs (`op*`, `eb*`, `prb*`, `ykST*`, or packs with >7 configured slots).
   - If the generator returns fewer than 12 cards, rolls remaining slots from `Common`/`Uncommon` `MonsterData` and inserts them at index `0`.
2. **`CardOpeningSequence.Start` & `OpenScreen` (Prefix / Postfix)**:
   - Initializes a reusable 12-slot pool (`m_Card3dUIList`, `m_CardAnimList`, `m_ShowAllCardPosList`) with proper `CardUI.InitCard3dUIGroup` bindings and compressed Z-stacking.
   - Ensures 12 slots are active before `EnhancedPrefabLoader`'s `OpenScreenPrefix` runs (`Priority.First`), then resizes active lists to `m_ManualOpenCardDataList.Count` (7 or 12) and arranges the 2x6 summary grid.
3. **`CardOpeningSequence.Update` (Transpiler)**:
   - Replaces the 4 hardcoded `ldc.i4.6` / `ldc.i4.7` comparisons against `m_CurrentOpenedCardIndex` with dynamic calls to `GetActiveCardCountMinusOne` / `GetActiveCardCount`.

---

## Building from Source

Source files are included in `src/` (`OP12SlotPatchPlugin.cs`, `OP12SlotPatch.csproj`).

You can compile with .NET Framework's `csc.exe` (C# 5 compatible) or MSBuild/Visual Studio targeting `net472`, referencing:
- `0Harmony.dll`, `BepInEx.dll`
- `Assembly-CSharp.dll`, `netstandard.dll`
- `UnityEngine.dll`, `UnityEngine.CoreModule.dll`, `UnityEngine.AnimationModule.dll`

---

## Future Roadmap

- [ ] **BepInEx Config File (`OP12SlotPatch.cfg`)**: Allow users to customize slot count (e.g., 6 cards for Japanese-style packs or 12 cards for English-style packs), toggle grid spacing (`dx`/`dy`), and configure custom pack prefixes.
- [ ] **Exact Per-Slot Weighting**: Support custom `Slot8`–`Slot12` JSON weights without needing `EnhancedPrefabLoader.API.dll` enum edits.
- [ ] **God Pack Enhancement**: Dedicated 12-card God Pack pool configuration for high-rarity chases.
