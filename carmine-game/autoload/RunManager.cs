using System.Collections.Generic;
using Godot;

namespace CarmineGame.Autoload;

/// <summary>
/// Gameplay perspective active in the current room.
/// </summary>
public enum PerspectiveMode
{
    SideScroller,
    TopDown
}

/// <summary>
/// Autoload managing persistent run state, perspective transitions, and deterministic RNG streams.
/// </summary>
public partial class RunManager : Node
{
    private const float DefaultMaxVitality = 100.0f;
    private const ulong LootSeedOffset = 1337UL;

    /// <summary>Singleton instance registered by the Godot Autoload system.</summary>
    public static RunManager Instance { get; private set; } = null!;

    private readonly List<Resource> _acquiredItems = new();

    public PerspectiveMode CurrentPerspective { get; private set; } = PerspectiveMode.SideScroller;
    public ulong MasterSeed { get; private set; }
    public RandomNumberGenerator RoomRng { get; } = new();
    public RandomNumberGenerator LootRng { get; } = new();

    // Persistent player data across room transitions
    public float CurrentVitality { get; set; } = DefaultMaxVitality;
    public float MaxVitality { get; set; } = DefaultMaxVitality;
    public IReadOnlyList<Resource> AcquiredItems => _acquiredItems;
    public int EnemiesKilledCount { get; private set; }
    public int RoomsClearedCount { get; private set; }

    public override void _EnterTree()
    {
        if (Instance is not null && Instance != this)
        {
            GD.PushWarning("RunManager: duplicate instance detected, freeing extra node.");
            QueueFree();
            return;
        }

        Instance = this;
    }

    public override void _Ready()
    {
        if (EventBus.Instance is not null)
        {
            EventBus.Instance.OnEnemyKilled += HandleEnemyKilled;
            EventBus.Instance.OnRoomCleared += HandleRoomCleared;
        }
    }

    public override void _ExitTree()
    {
        if (EventBus.Instance is not null)
        {
            EventBus.Instance.OnEnemyKilled -= HandleEnemyKilled;
            EventBus.Instance.OnRoomCleared -= HandleRoomCleared;
        }

        if (Instance == this)
        {
            Instance = null!;
        }
    }

    /// <summary>
    /// Initializes a new run with either a provided deterministic seed or a newly generated 64-bit seed.
    /// </summary>
    public void StartNewRun(ulong? customSeed = null)
    {
        MasterSeed = customSeed ?? (((ulong)GD.Randi() << 32) | GD.Randi());
        RoomRng.Seed = MasterSeed;
        LootRng.Seed = unchecked(MasterSeed + LootSeedOffset);

        CurrentPerspective = PerspectiveMode.SideScroller;
        MaxVitality = DefaultMaxVitality;
        CurrentVitality = MaxVitality;
        _acquiredItems.Clear();
        EnemiesKilledCount = 0;
        RoomsClearedCount = 0;
    }

    /// <summary>
    /// Switches the active room perspective and notifies listeners when it changes.
    /// </summary>
    public void SetPerspective(PerspectiveMode mode)
    {
        if (CurrentPerspective == mode)
        {
            return;
        }

        CurrentPerspective = mode;
        EventBus.Instance?.EmitPerspectiveChanged(mode);
    }

    /// <summary>
    /// Alternates between SideScroller and TopDown perspectives (e.g. via trapdoors).
    /// </summary>
    public void TogglePerspective()
    {
        PerspectiveMode next = CurrentPerspective == PerspectiveMode.SideScroller
            ? PerspectiveMode.TopDown
            : PerspectiveMode.SideScroller;
        SetPerspective(next);
    }

    /// <summary>
    /// Records an acquired item resource for the current run and broadcasts the acquisition event.
    /// </summary>
    public void AcquireItem(Resource item)
    {
        _acquiredItems.Add(item);
        EventBus.Instance?.EmitItemAcquired(item);
    }

    private void HandleEnemyKilled(Node2D _enemy, Vector2 _globalPos, float _overkillDamage)
    {
        EnemiesKilledCount++;
    }

    private void HandleRoomCleared()
    {
        RoomsClearedCount++;
    }
}
