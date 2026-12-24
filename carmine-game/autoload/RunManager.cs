using System;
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
/// Player weapon archetypes unlockable and switchable mid-run.
/// </summary>
public enum WeaponKind
{
	PulseCarbine,
	ScatterNova,
	RailLance,
	VoidGlaive
}

/// <summary>
/// Autoload managing persistent run state, perspective transitions, and deterministic RNG streams.
/// </summary>
public partial class RunManager : Node
{
	private const float DefaultMaxVitality = 100.0f;
	private const ulong LootSeedOffset = 1337UL;
	private const float ComboDuration = 5.0f;

	/// <summary>Singleton instance registered by the Godot Autoload system.</summary>
	public static RunManager Instance { get; private set; } = null!;
	public static bool SkipTitleOnNextLoad { get; set; }

	private bool _hasScheduledRun;
	private ulong? _scheduledSeed;
	private WeaponKind _scheduledWeapon = WeaponKind.PulseCarbine;

	private readonly List<Resource> _acquiredItems = new();
	private readonly Dictionary<string, int> _relicStacks = new(StringComparer.Ordinal);
	private readonly List<WeaponKind> _unlockedWeapons = new() { WeaponKind.PulseCarbine };
	private readonly HashSet<string> _activeSynergies = new(StringComparer.Ordinal);
	private float _comboTimer;

	public event Action<WeaponKind>? OnWeaponChanged;
	public event Action<string, string>? OnSynergyAwakened;

	public PerspectiveMode CurrentPerspective { get; private set; } = PerspectiveMode.SideScroller;
	public ulong MasterSeed { get; private set; }
	public RandomNumberGenerator RoomRng { get; } = new();
	public RandomNumberGenerator LootRng { get; } = new();

	// Persistent player data across room transitions
	public float CurrentVitality { get; set; } = DefaultMaxVitality;
	public float MaxVitality { get; set; } = DefaultMaxVitality;
	public IReadOnlyList<Resource> AcquiredItems => _acquiredItems;
	public IReadOnlyDictionary<string, int> RelicStacks => _relicStacks;
	public IReadOnlyList<WeaponKind> UnlockedWeapons => _unlockedWeapons;
	public IReadOnlyCollection<string> ActiveSynergies => _activeSynergies;
	public WeaponKind ActiveWeapon { get; private set; } = WeaponKind.PulseCarbine;
	public int WeaponUpgradeLevel { get; private set; }
	public bool PhoenixUsed { get; set; }
	public int EnemiesKilledCount { get; private set; }
	public int RoomsClearedCount { get; private set; }
	public int ChronoShards { get; private set; }
	public int TotalShardsEarned { get; private set; }
	public int ComboCount { get; private set; }
	public int HighestCombo { get; private set; }
	public int BossesDefeatedCount { get; private set; }
	public int PerfectDodgesCount { get; private set; }
	public bool StarterDraftClaimed { get; set; }
	public float ComboTimerRemaining => _comboTimer;
	public float ComboNormalized => ComboCount > 0 ? Mathf.Clamp(_comboTimer / ComboDuration, 0f, 1f) : 0f;
	public float ComboDamageMultiplier => 1.0f + Mathf.Min(0.60f, ComboCount * 0.04f);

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
		if (Instance != this)
		{
			return;
		}

		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnEnemyKilled += HandleEnemyKilled;
			EventBus.Instance.OnRoomCleared += HandleRoomCleared;
			EventBus.Instance.OnPerfectDodgePerformed += HandlePerfectDodge;
		}
	}

	public override void _ExitTree()
	{
		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnEnemyKilled -= HandleEnemyKilled;
			EventBus.Instance.OnRoomCleared -= HandleRoomCleared;
			EventBus.Instance.OnPerfectDodgePerformed -= HandlePerfectDodge;
		}

		if (Instance == this)
		{
			OnWeaponChanged = null;
			OnSynergyAwakened = null;
			Instance = null!;
		}
	}

	public override void _Process(double delta)
	{
		if (ComboCount <= 0)
		{
			return;
		}

		_comboTimer -= (float)delta;
		if (_comboTimer <= 0f)
		{
			_comboTimer = 0f;
			ComboCount = 0;
			EventBus.Instance?.EmitComboChanged(0, 0f);
		}
	}

	public void ScheduleNextRun(ulong? customSeed, WeaponKind starterWeapon)
	{
		_hasScheduledRun = true;
		_scheduledSeed = customSeed;
		_scheduledWeapon = starterWeapon;
	}

	public void StartScheduledOrNewRun()
	{
		if (_hasScheduledRun)
		{
			_hasScheduledRun = false;
			ulong? seed = _scheduledSeed;
			WeaponKind wep = _scheduledWeapon;
			_scheduledSeed = null;
			_scheduledWeapon = WeaponKind.PulseCarbine;
			StartNewRun(seed);
			UnlockOrSelectWeapon(wep);
			return;
		}

		StartNewRun();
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
		float bonusVitality = MetaProgression.Instance?.GetBonusMaxVitality() ?? 0f;
		MaxVitality = DefaultMaxVitality + bonusVitality;
		CurrentVitality = MaxVitality;
		_acquiredItems.Clear();
		_relicStacks.Clear();
		_unlockedWeapons.Clear();
		_unlockedWeapons.Add(WeaponKind.PulseCarbine);
		_activeSynergies.Clear();
		ActiveWeapon = WeaponKind.PulseCarbine;
		WeaponUpgradeLevel = 0;
		PhoenixUsed = false;
		EnemiesKilledCount = 0;
		RoomsClearedCount = 0;
		BossesDefeatedCount = 0;
		PerfectDodgesCount = 0;
		ComboCount = 0;
		HighestCombo = 0;
		_comboTimer = 0f;
		StarterDraftClaimed = false;

		int startShards = MetaProgression.Instance?.GetStartingShards() ?? 0;
		ChronoShards = startShards;
		TotalShardsEarned = startShards;

		EventBus.Instance?.EmitShardsChanged(ChronoShards);
		EventBus.Instance?.EmitComboChanged(0, 0f);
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
		ArgumentNullException.ThrowIfNull(item);
		_acquiredItems.Add(item);
		EventBus.Instance?.EmitItemAcquired(item);
	}

	public void RegisterRelicStack(string relicId)
	{
		if (string.IsNullOrEmpty(relicId))
		{
			return;
		}

		_relicStacks[relicId] = _relicStacks.GetValueOrDefault(relicId, 0) + 1;
	}

	public int GetRelicStacks(string relicId) => _relicStacks.GetValueOrDefault(relicId, 0);
	public bool HasRelic(string relicId) => GetRelicStacks(relicId) > 0;
	public bool HasSynergy(string synergyId) => _activeSynergies.Contains(synergyId);

	public bool RegisterSynergy(string synergyId, string title)
	{
		if (!_activeSynergies.Add(synergyId))
		{
			return false;
		}

		OnSynergyAwakened?.Invoke(synergyId, title);
		return true;
	}

	public bool UnlockOrSelectWeapon(WeaponKind weapon)
	{
		bool added = false;
		if (!_unlockedWeapons.Contains(weapon))
		{
			_unlockedWeapons.Add(weapon);
			added = true;
		}

		ActiveWeapon = weapon;
		OnWeaponChanged?.Invoke(weapon);
		return added;
	}

	public void CycleWeapon(int step = 1)
	{
		if (_unlockedWeapons.Count <= 1)
		{
			return;
		}

		int idx = _unlockedWeapons.IndexOf(ActiveWeapon);
		int next = (idx + step % _unlockedWeapons.Count + _unlockedWeapons.Count) % _unlockedWeapons.Count;
		ActiveWeapon = _unlockedWeapons[next];
		OnWeaponChanged?.Invoke(ActiveWeapon);
	}

	public void UpgradeWeapon()
	{
		WeaponUpgradeLevel++;
		OnWeaponChanged?.Invoke(ActiveWeapon);
	}

	public float WeaponDamageBonusMultiplier => 1.0f + WeaponUpgradeLevel * 0.16f;

	public static string GetWeaponDisplayName(WeaponKind kind) => kind switch
	{
		WeaponKind.ScatterNova => "FUCILE NOVA",
		WeaponKind.RailLance => "LANCIA A RAGGI",
		WeaponKind.VoidGlaive => "DISCO DEL VUOTO",
		_ => "IMPULSO CINETICO"
	};

	public void AddShards(int amount)
	{
		if (amount <= 0)
		{
			return;
		}

		ChronoShards += amount;
		TotalShardsEarned += amount;
		EventBus.Instance?.EmitShardsChanged(ChronoShards);
	}

	public bool SpendShards(int amount)
	{
		if (amount <= 0)
		{
			return true;
		}

		if (ChronoShards < amount)
		{
			return false;
		}

		ChronoShards -= amount;
		EventBus.Instance?.EmitShardsChanged(ChronoShards);
		return true;
	}

	public void IncrementCombo(int amount = 1)
	{
		ComboCount += amount;
		_comboTimer = ComboDuration;
		if (ComboCount > HighestCombo)
		{
			HighestCombo = ComboCount;
		}

		EventBus.Instance?.EmitComboChanged(ComboCount, 1.0f);
	}

	public void RegisterBossDefeated()
	{
		BossesDefeatedCount++;
	}

	private void HandleEnemyKilled(Node2D _enemy, Vector2 _globalPos, float _overkillDamage)
	{
		EnemiesKilledCount++;
		IncrementCombo();
	}

	private void HandlePerfectDodge(Vector2 _globalPos)
	{
		PerfectDodgesCount++;
		IncrementCombo();
	}

	private void HandleRoomCleared()
	{
		RoomsClearedCount++;
	}
}
