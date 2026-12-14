# Regole Architetturali del Progetto (Godot 4.8 C# .NET 10)

## Stack & Target
- **Motore:** Godot Engine 4.8 (`Godot.NET.Sdk/4.8.0`, `.NET 10`, C# 12, `<Nullable>enable</Nullable>`, `<RootNamespace>CarmineGame</RootNamespace>`).
- **Risoluzione base:** `640x360`, stretch mode `canvas_items`, scale mode `integer`.
- **Architettura:** Composition over inheritance, data-driven (`[GlobalClass] Resource`), fortemente tipizzata in C# (nessuno script GDScript).

## Struttura Attuale del Workspace
- `autoload/`: Singleton globali registrati in `project.godot` (`EventBus.cs`, `RunManager.cs`).
- `resources/`: Risorse dati riutilizzabili (`[GlobalClass] Resource`: `StatModifier.cs`).
- `components/`: Componenti riutilizzabili (`[GlobalClass] Node`: `StatSheet.cs`, `VitalityComponent.cs`).
- `scenes/`: Scene `.tscn` e relativi script C# di scena (`TestVitality.tscn` — main scene — e `TestVitality.cs`).
- `scripts/`: Script C# di gameplay/sistemi di supporto.
  - `scripts/levels/`: generazione procedurale dei livelli side-scroller (vedi sezione dedicata).
- `assets/`: Cartella predisposta per asset grafici, audio e font (attualmente vuota; `icon.svg` è nella root).

## Convenzioni C# & Performance
- Usa `PascalCase` per classi, metodi pubblici, proprietà, eventi, enum e `StringName`/`NodePath` memorizzati come campi `private static readonly`.
- Usa `event Action<...>` nativi C# per la comunicazione ad alta frequenza tra sistemi C# (es. `EventBus`, `StatSheet`, `VitalityComponent`), riservando `[Signal]` ai nodi che richiedono collegamenti nell'Inspector di Godot.
- **Zero allocazioni di memoria** (niente `new`, LINQ, boxing o allocazioni di array/stringhe) dentro `_Process` e `_PhysicsProcess`.
- Tutti i nodi e le risorse custom esportabili nell'editor devono avere `[GlobalClass]`, essere `partial class` ed ereditare da `Node`, `Node2D`, `CharacterBody2D`, `Area2D` o `Resource`.
- **Regola obbligatoria — Cleanup eventi in `_ExitTree()`:** ogni classe o nodo che si sottoscrive a eventi C# (`EventBus`, `StatSheet`, `VitalityComponent`, ecc.) tramite `+=` **deve sempre rimuovere tutte le sottoscrizioni (`-=`) in `_ExitTree()`**, prevenendo memory leak, riferimenti pendenti e `ObjectDisposedException` al cambio o ricaricamento delle scene.

## Contratti dei Sistemi Core

### `EventBus` (`CarmineGame.Autoload.EventBus`)
- Singleton Autoload: `public static EventBus Instance { get; }`
- **Eventi C# nativi (alta frequenza, zero boxing):**
  - `event Action<float, float>? OnVitalityChanged` `(current, maximum)`
  - `event Action? OnVitalityDepleted`
  - `event Action<Node2D, Vector2, float>? OnEnemyKilled` `(enemyNode, globalPos, overkillDamage)`
  - `event Action<Vector2>? OnPerfectDodgePerformed` `(globalPos)`
  - `event Action<float, Node2D?>? OnPlayerDamaged` `(amount, source)`
  - `event Action<Node2D>? OnProjectileFired` `(projectile)`
  - `event Action? OnRoomCleared`
  - `event Action<PerspectiveMode>? OnPerspectiveChanged` `(newMode)`
  - `event Action<Resource>? OnItemAcquired` `(itemResource)`
- **Segnali Godot (`[Signal]` per l'Inspector):**
  - `VitalityDepletedEventHandler()`
  - `RoomClearedEventHandler()`
  - `PerspectiveChangedEventHandler(StringName newMode)` (`"side_scroller"` / `"top_down"`)
  - `ItemAcquiredEventHandler(Resource itemResource)`
- **Metodi di emissione:** `EmitVitalityChanged`, `EmitVitalityDepleted`, `EmitEnemyKilled`, `EmitPerfectDodgePerformed`, `EmitPlayerDamaged`, `EmitProjectileFired`, `EmitRoomCleared`, `EmitPerspectiveChanged`, `EmitItemAcquired`.

### `RunManager` (`CarmineGame.Autoload.RunManager`)
- Enum: `PerspectiveMode` (`SideScroller`, `TopDown`).
- Singleton Autoload: `public static RunManager Instance { get; }`
- **Proprietà:**
  - `PerspectiveMode CurrentPerspective { get; }`
  - `ulong MasterSeed { get; }`
  - `RandomNumberGenerator RoomRng { get; }`
  - `RandomNumberGenerator LootRng { get; }`
  - `float CurrentVitality { get; set; }`
  - `float MaxVitality { get; set; }`
  - `IReadOnlyList<Resource> AcquiredItems { get; }`
  - `int EnemiesKilledCount { get; }`
  - `int RoomsClearedCount { get; }`
- **Metodi:** `StartNewRun(ulong? customSeed = null)`, `SetPerspective(PerspectiveMode mode)`, `TogglePerspective()`, `AcquireItem(Resource item)`.

### `StatModifier` (`CarmineGame.Resources.StatModifier`) & `StatSheet` (`CarmineGame.Components.StatSheet`)
- **`StatModifier` (`[GlobalClass] Resource`):**
  - `[Export] StatType Stat { get; set; }` (`MaxVitality`, `VitalityDecayRate`, `VitalityGainKill`, `VitalityGainDodge`, `MoveSpeed`, `SprintMultiplier`, `DashCooldown`, `FireRate`, `BulletDamage`, `BulletSpeed`)
  - `[Export] ModifierOperation Operation { get; set; }` (`FlatAdd`, `PercentAdd`, `Multiply`, `Override`)
  - `[Export] float Value { get; set; }`
  - `[Export] StringName SourceId { get; set; }`
- **`StatSheet` (`[GlobalClass] Node`):**
  - `[ExportGroup("Base Stats")]` (`[Export]`): `BaseMaxVitality`, `BaseVitalityDecayRate`, `BaseVitalityGainKill`, `BaseVitalityGainDodge`, `BaseMoveSpeed`, `BaseSprintMultiplier`, `BaseDashCooldown`, `BaseFireRate`, `BaseBulletDamage`, `BaseBulletSpeed`.
  - `[Export] Godot.Collections.Array<StatModifier> InitialModifiers { get; set; }`
  - **Eventi/Segnali:** `event Action<StatType, float>? OnStatChanged`, `[Signal] StatChangedEventHandler(int stat, float newValue)`.
  - **Metodi:** `GetBaseStat(StatType)`, `SetBaseStat(StatType, float)`, `GetStat(StatType)` (lookup O(1) da cache), `AddModifier(StatModifier)`, `RemoveModifier(StatModifier)`, `RemoveModifiersBySource(StringName)`, `ClearModifiers()`, `RecalculateAll()`.

### `VitalityComponent` (`CarmineGame.Components.VitalityComponent`)
- **Proprietà `[Export]`:**
  - `StatSheet? StatSheet { get; set; }`
  - `bool IsPlayer { get; set; }` (default `true`)
  - `float NoHitThreshold { get; set; }` (default `6.0f`)
  - `float NoHitDecayMultiplier { get; set; }` (`[Export(PropertyHint.Range, "0.0,1.0,0.05")]`, default `0.75f`)
  - `float RoomClearBonus { get; set; }` (default `15.0f`)
- **Proprietà runtime:**
  - `float CurrentVitality { get; }`
  - `bool IsDecayPaused { get; set; }`
  - `float NoHitTimer { get; }`
  - `float RemainingInvulnerability`
  - `bool IsInvulnerable`
  - `bool IsNoHitBonusActive`
- **Eventi locali:** `event Action<float, float>? OnVitalityChanged`, `event Action? OnVitalityDepleted`.
- **Metodi:** `StartInvulnerability(float duration)`, `SetManualInvulnerable(bool invulnerable)`, `ModifyVitality(float amount)`, `TakeDamage(float amount, Node2D? source = null)`.

### Generazione livelli casuali (`CarmineGame.Levels`, `scripts/levels/`)
- `LevelPlanner` (static, **C# puro senza tipi Godot**, testabile da console): `LevelPlanner.Generate(ulong seed, int levelNumber, PlayerMotion motion) -> LevelPlan`. Lo stesso seed produce sempre lo stesso livello (RNG SplitMix64 interno).
  - `PlayerMotion(MoveSpeed, JumpSpeed, Gravity)`: numeri fisici del player usati per garantire che ogni salto del percorso principale sia fattibile (gap <= ~60% della portata massima).
  - Garanzie: nessuna sovrapposizione (`Swept` = area percorsa dalla piattaforma in movimento, `Reserved` = Swept + margini + 100px di testa libera; i `Reserved` non si intersecano mai), `Corridors` = zone libere sugli archi di salto e sulle colonne dei trampolini, partenza/arrivo sempre `Static`, quota speciali ~16% (tetto ~30%), mai piu' di 2 speciali consecutivi, mai Blinking/Crumbling consecutivi.
- `PlatformKind`: `Static`, `MovingHorizontal`, `MovingVertical`, `Orbit`, `Blinking`, `Crumbling`, `Bouncy`, `Conveyor`, `OneWay`. Per aggiungerne uno: enum -> `SpecialKinds`/`SpecialWeights`/`MakeSpec`/`ComputeBoxes` in `LevelPlanner` -> comportamento e `_Draw` in `LevelPlatform`.
- `LevelPlatform` (`AnimatableBody2D`, layer 1 World): un'unica classe con `switch` sul `PlatformKind`; configurata via `Setup(PlatformSpec, Color)` PRIMA di `AddChild`. Sensori `Area2D` (mask 1|2) solo per `Crumbling`/`Bouncy`; gli handler registrano soltanto chi e' sopra, ogni cambio di stato avviene in `_PhysicsProcess`.
- `LevelGoal` (`Area2D`, layer 8 Interactables): portale d'uscita, evento C# `Reached`.
- `LevelGenerator` (`[GlobalClass] Node2D`): costruisce il livello, piazza il player (tiene conto dell'offset della sua `CollisionShape2D`), crea camera con limiti, sfondo e label HUD, gestisce caduta nel vuoto (penalita' vita `FallPenalty` + respawn all'ultima piattaforma statica toccata) e, all'arrivo al portale, emette `EventBus.EmitRoomCleared()` e genera (deferred) il livello successivo. Seed: `RunManager.RoomRng`. Parte con `CallDeferred` perche' la scena radice chiama `StartNewRun()` nel proprio `_Ready`. `PlayerMoveSpeed`/`PlayerJumpSpeed` (export) vanno tenuti allineati allo script del player. `DebugSeed != 0` fissa la sequenza; F9 salta al livello successivo.
- **Economia del tempo (la vita E' il tempo):** default attuali 100 vita, decadimento 3.5/s (~28s), +12 per kill, +15 a fine stanza (`RoomClearBonus`). La lunghezza del livello e' guidata da `TargetClearSeconds` (export di `LevelGenerator`, default 12s, +0.5s per livello fino a +6s): il planner calcola `LevelPlan.EstimatedClearSeconds` (distanza / (MoveSpeed*0.75)). Se cambiate decadimento o bonus, ritarate `TargetClearSeconds`. Caduta nel vuoto = `FallPenalty` (5) + ritorno al checkpoint. Fine tempo (`OnVitalityDepleted`) con `RestartOnTimeUp` ricarica la scena (nuova run, nuovi livelli).
- `VitalityComponent` mette `IsDecayPaused = true` a fine stanza: `LevelGenerator` lo riporta a `false` quando parte il livello successivo. Chi aggiungera' una schermata di transizione deve fare lo stesso.
- Scena principale attuale: `scenes/RandomLevels.tscn`.

## Physics Layers (Non modificare gli indici)
1. `World`
2. `PlayerBody`
3. `EnemyBody`
4. `PlayerHurtbox`
5. `EnemyHurtbox`
6. `PlayerProjectile`
7. `EnemyProjectile`
8. `Interactables`

## Input Map (Azioni configurate)
- **Movimento:** `move_left`, `move_right`, `move_up`, `move_down`
- **Azioni:** `jump`, `dash` (istantaneo con i-frames), `sprint` (corsa continua), `shoot`, `interact`

## Meccaniche Core
- **Fonte Vitale (Vitality-as-Time):** L'energia vitale decade costantemente nel tempo e si ricarica tramite kill, schivate perfette, bonus No-Hit (-25% decadimento dopo 6s senza danni) e fine stanza.
- **Cambio Prospettiva:** La run alterna stanze `SideScroller` e `TopDown` tramite botole, mantenendo persistenti statistiche, inventario e Fonte Vitale nel `RunManager` con RNG deterministici separati (`RoomRng` e `LootRng`) derivati da un `MasterSeed`.

### Sfondi parallax (`LevelGenerator`, `resources/sprites/backgrounds/`)
- Ogni palette/bioma ha una cartella con `sky.png`, `far.png`, `near.png` (480x270, scalati a altezza viewport, filtro Nearest): 01 Obsidian, 02 Graphite, 03 Void, 04 Monolith (stage normali, scelti a caso), 05 Crimson (`DeathRun`), 06 Inverse (`ReverseRun`). Il campo `BackgroundDir` di `MinimalPalette` sceglie la cartella.
- Disegnati in `DrawMinimalBackdrop` (CanvasLayer -10), scroll `SkyScroll`/`FarScroll`/`NearScroll` (0.05/0.3/0.6). `sky` si ripete a specchio (non e' seamless), `far`/`near` si ripetono in X.
- `VerticalTower`: solo `sky`, scroll verticale (`TowerSkyScroll`, ripetuto a specchio in Y).

### Piattaforme texturizzate, torre larga e portali a 2 scelte (`LevelGenerator`)
- **Texture piattaforme:** `resources/sprites/platforms/<BackgroundDir>/` (stesse cartelle numerate degli sfondi, 01..06). File per bioma: `body.png` (64x14, corpo tileabile in orizzontale), `cap_l.png` / `cap_r.png` (10x14, terminali), `plank.png` (32x7, asse sottile one-way). 1 pixel d'arte = 2x2 px di mondo (come lo sprite del personaggio). La riga d'accento in cima (2 px) NON e' nella texture: la disegna il codice con `Palette.Accent`, il colore della superficie speciale o quello del portale. Disegno centralizzato in `DrawPlatformSkin` (usato da statiche, mobili, blink e crumble); se le texture mancano si ricade sul vecchio disegno a tinta unita. Le texture si rigenerano con `tools/gen_platforms.py` (opzionale, richiede Pillow).
- **Torre verticale:** `TowerWidth` di default 1200 (era 680). Ogni piattaforma registra il proprio ingombro in `_towerSlots` (per le mobili include lo spazio percorso) e `IsTowerSlotFree` impedisce sovrapposizioni con margini `TowerClearX` (44 px) e `TowerClearY` (64 px). La seconda piattaforma di appoggio (`TryPlaceTowerAlternative`) va solo sul lato libero e, se non c'e' posto, non viene creata.
- **Portali di fine livello:** `PortalChoiceCount = 2`. `PickRandomPortalModes` estrae a caso (senza ripetizioni, deterministico dal seed) 2 modalita' da `HubExitModes` (livelli orizzontali: Standard, Inverso, Death Run, Torre) o da `TowerExitModes` (cima della torre: Standard, Inverso, Death Run).
