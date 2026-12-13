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
- `scripts/`: Cartella predisposta per script C# di gameplay/sistemi di supporto (attualmente vuota).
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
