# Regole Architetturali del Progetto (Godot 4.8 C# .NET 8)

## Stack & Target
- **Motore:** Godot Engine 4.8 (.NET / C# 12, `.NET 8`).
- **Risoluzione base:** `640x360`, stretch mode `canvas_items` (`keep` aspect / integer scale).
- **Architettura:** Composition over inheritance, data-driven (`[GlobalClass] Resource`), fortemente tipizzata in C# (nessuno script GDScript).

## Struttura Cartelle
- `autoload/`: Singleton globali registrati in `project.godot` (`EventBus.cs`, `RunManager.cs`).
- `resources/`: Risorse dati riutilizzabili (`[GlobalClass] Resource`, es. `StatModifier.cs`).
- `components/`: Componenti riutilizzabili (`[GlobalClass] Node`, es. `StatSheet.cs`, `VitalityComponent.cs`).
- `scenes/`: Scene `.tscn` e relativi script C# di scena.
- `scripts/`: Script C# di gameplay/sistemi di supporto.
- `assets/`: Asset grafici, audio e font.

## Convenzioni C# & Performance
- Usa `PascalCase` per classi, metodi pubblici, proprietà, eventi, enum e `StringName`/`NodePath` memorizzati come campi `private static readonly`.
- Usa `event Action<...>` nativi C# per la comunicazione ad alta frequenza tra sistemi C# (es. `EventBus`), riservando `[Signal]` ai nodi che richiedono collegamenti nell'Inspector di Godot.
- **Zero allocazioni di memoria** (niente `new`, LINQ, boxing o allocazioni di array/stringhe) dentro `_Process` e `_PhysicsProcess`.
- Tutti i nodi e le risorse custom esportabili nell'editor devono avere `[GlobalClass]`, essere `partial class` ed ereditare da `Node`, `Node2D`, `CharacterBody2D`, `Area2D` o `Resource`.
- Disiscriviti sempre dagli eventi C# (`EventBus`, `StatSheet`, ecc.) in `_ExitTree()` per evitare riferimenti pendenti a nodi distrutti.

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
