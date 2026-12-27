using System;
using System.Collections.Generic;
using CarmineGame.Resources;
using Godot;

namespace CarmineGame.Autoload;

public enum StyleRank
{
	D = 0,
	C = 1,
	B = 2,
	A = 3,
	S = 4,
	SS = 5
}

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
	private CharacterId _scheduledCharacter = CharacterId.Vector;
	private DifficultyTier _scheduledDifficulty = DifficultyTier.Standard;
	private bool _hasScheduledCharacter;

	private readonly List<Resource> _acquiredItems = new();
	private readonly Dictionary<string, int> _relicStacks = new(StringComparer.Ordinal);
	private readonly List<WeaponKind> _unlockedWeapons = new() { WeaponKind.PulseCarbine };
	private readonly HashSet<string> _activeSynergies = new(StringComparer.Ordinal);
	private readonly Dictionary<ProstheticSlot, string> _equippedProsthetics = new();
	private float _comboTimer;
	private float _stylePoints;
	private float _styleDecayDelay;

	public event Action<WeaponKind>? OnWeaponChanged;
	public event Action<string, string>? OnSynergyAwakened;
	public event Action<StyleRank, float>? OnStyleChanged;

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

	public CharacterId ActiveCharacter { get; private set; } = CharacterId.Vector;
	public DifficultyTier ActiveDifficulty { get; private set; } = DifficultyTier.Standard;
	public StyleRank CurrentStyleRank { get; private set; } = StyleRank.D;
	public StyleRank HighestStyleRank { get; private set; } = StyleRank.D;
	public int SecretsFoundCount { get; private set; }
	public float RunElapsedSeconds { get; set; }
	public int EquippedProstheticsCount => _equippedProsthetics.Count;
	public IReadOnlyDictionary<ProstheticSlot, string> EquippedProsthetics => _equippedProsthetics;
	public float WorldTimeScale { get; private set; } = 1.0f;
	public float TimeDilationRemaining { get; private set; }
	public float TimeDilationCooldownRemaining { get; private set; }
	public bool IsTimeDilationActive => TimeDilationRemaining > 0f;
	public const float TimeDilationDuration = 3.0f;
	public const float TimeDilationCooldown = 9.0f;
	public float StyleProgressNormalized
	{
		get
		{
			float[] thresholds = { 0f, 15f, 35f, 65f, 100f, 145f, 200f };
			int r = (int)CurrentStyleRank;
			float lo = thresholds[r];
			float hi = thresholds[Math.Min(thresholds.Length - 1, r + 1)];
			return hi > lo ? Mathf.Clamp((_stylePoints - lo) / (hi - lo), 0f, 1f) : 1f;
		}
	}
	public float StyleShardMultiplier => 1.0f + (int)CurrentStyleRank * 0.15f;
	public float StyleDashCooldownMultiplier => 1.0f - (int)CurrentStyleRank * 0.05f;
	public float StyleChroniclerBonus => CharacterArchetype.Get(ActiveCharacter).StyleScalingPerRank * (int)CurrentStyleRank;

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
			EventBus.Instance.OnPlayerDamaged += HandlePlayerDamagedStyle;
		}
	}

	public override void _ExitTree()
	{
		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnEnemyKilled -= HandleEnemyKilled;
			EventBus.Instance.OnRoomCleared -= HandleRoomCleared;
			EventBus.Instance.OnPerfectDodgePerformed -= HandlePerfectDodge;
			EventBus.Instance.OnPlayerDamaged -= HandlePlayerDamagedStyle;
		}

		if (Instance == this)
		{
			OnWeaponChanged = null;
			OnSynergyAwakened = null;
			OnStyleChanged = null;
			Instance = null!;
		}
	}

	public override void _Process(double delta)
	{
		float dt = (float)delta;
		if (ComboCount > 0)
		{
			_comboTimer -= dt;
			if (_comboTimer <= 0f)
			{
				_comboTimer = 0f;
				ComboCount = 0;
				EventBus.Instance?.EmitComboChanged(0, 0f);
			}
		}

		if (_stylePoints > 0f)
		{
			if (_styleDecayDelay > 0f)
			{
				_styleDecayDelay -= dt;
			}
			else
			{
				float decayPerSec = 4.5f + (int)CurrentStyleRank * 2.2f;
				_stylePoints = MathF.Max(0f, _stylePoints - decayPerSec * dt);
				RecalculateStyleRank();
			}
		}

		if (TimeDilationRemaining > 0f)
		{
			TimeDilationRemaining = MathF.Max(0f, TimeDilationRemaining - dt);
			WorldTimeScale = TimeDilationRemaining > 0f ? 0.32f : 1.0f;
			SoundManager.Instance?.SetSlowTimeFactor(WorldTimeScale);
		}
		else if (!Mathf.IsEqualApprox(WorldTimeScale, 1.0f))
		{
			WorldTimeScale = 1.0f;
			SoundManager.Instance?.SetSlowTimeFactor(1.0f);
		}

		if (TimeDilationCooldownRemaining > 0f)
		{
			TimeDilationCooldownRemaining = MathF.Max(0f, TimeDilationCooldownRemaining - dt);
		}
	}

	public bool TryActivateTimeDilation()
	{
		if (TimeDilationRemaining > 0f || TimeDilationCooldownRemaining > 0f)
		{
			return false;
		}

		TimeDilationRemaining = TimeDilationDuration;
		TimeDilationCooldownRemaining = TimeDilationCooldown;
		WorldTimeScale = 0.32f;
		SoundManager.Instance?.SetSlowTimeFactor(WorldTimeScale);
		SoundManager.Instance?.PlayChronoBurst();
		return true;
	}

	public void ScheduleNextRun(ulong? customSeed, WeaponKind starterWeapon)
	{
		_hasScheduledRun = true;
		_scheduledSeed = customSeed;
		_scheduledWeapon = starterWeapon;
		_hasScheduledCharacter = false;
	}

	public void ScheduleNextRun(ulong? customSeed, CharacterId characterId, DifficultyTier difficulty)
	{
		_hasScheduledRun = true;
		_scheduledSeed = customSeed;
		_scheduledCharacter = characterId;
		_scheduledDifficulty = difficulty;
		_hasScheduledCharacter = true;
	}

	public void StartScheduledOrNewRun()
	{
		if (_hasScheduledRun)
		{
			_hasScheduledRun = false;
			ulong? seed = _scheduledSeed;
			WeaponKind wep = _scheduledWeapon;
			bool useChar = _hasScheduledCharacter;
			CharacterId charId = _scheduledCharacter;
			DifficultyTier diff = _scheduledDifficulty;
			_scheduledSeed = null;
			_scheduledWeapon = WeaponKind.PulseCarbine;
			_hasScheduledCharacter = false;

			if (useChar)
			{
				ActiveCharacter = charId;
				ActiveDifficulty = diff;
				if (SaveManager.Instance is not null)
				{
					SaveManager.Instance.SelectedCharacter = charId;
					SaveManager.Instance.SelectedDifficulty = diff;
				}
			}

			StartNewRun(seed);
			if (!useChar)
			{
				UnlockOrSelectWeapon(wep);
			}
			return;
		}

		if (SaveManager.Instance is not null)
		{
			ActiveCharacter = SaveManager.Instance.SelectedCharacter;
			ActiveDifficulty = SaveManager.Instance.SelectedDifficulty;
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
		CharacterArchetype arch = CharacterArchetype.Get(ActiveCharacter);
		float bonusVitality = MetaProgression.Instance?.GetBonusMaxVitality() ?? 0f;
		MaxVitality = arch.MaxVitality + bonusVitality;
		CurrentVitality = MaxVitality;
		_acquiredItems.Clear();
		_relicStacks.Clear();
		_unlockedWeapons.Clear();
		_unlockedWeapons.Add(WeaponKind.PulseCarbine);
		_activeSynergies.Clear();
		_equippedProsthetics.Clear();
		ActiveWeapon = WeaponKind.PulseCarbine;
		WeaponUpgradeLevel = 0;
		PhoenixUsed = false;
		EnemiesKilledCount = 0;
		RoomsClearedCount = 0;
		BossesDefeatedCount = 0;
		PerfectDodgesCount = 0;
		SecretsFoundCount = 0;
		RunElapsedSeconds = 0f;
		ComboCount = 0;
		HighestCombo = 0;
		_comboTimer = 0f;
		_stylePoints = 0f;
		_styleDecayDelay = 0f;
		CurrentStyleRank = StyleRank.D;
		HighestStyleRank = StyleRank.D;
		StarterDraftClaimed = false;
		WorldTimeScale = 1.0f;
		TimeDilationRemaining = 0f;
		TimeDilationCooldownRemaining = 0f;
		SoundManager.Instance?.SetSlowTimeFactor(1.0f);

		int startShards = MetaProgression.Instance?.GetStartingShards() ?? 0;
		ChronoShards = startShards;
		TotalShardsEarned = startShards;

		EventBus.Instance?.EmitShardsChanged(ChronoShards);
		EventBus.Instance?.EmitComboChanged(0, 0f);
		OnStyleChanged?.Invoke(CurrentStyleRank, 0f);
	}

	public void RegisterEquippedProsthetic(ProstheticData data)
	{
		_equippedProsthetics[data.Slot] = data.ProstheticId;
	}

	public void RegisterSecretFound()
	{
		SecretsFoundCount++;
		AddStylePoints(14f);
	}

	public void AddStylePoints(float pts)
	{
		if (pts <= 0f)
		{
			return;
		}

		_stylePoints = Mathf.Clamp(_stylePoints + pts, 0f, 200f);
		_styleDecayDelay = 2.6f;
		RecalculateStyleRank();
	}

	public static string GetStyleRankName(StyleRank rank) => rank switch
	{
		StyleRank.SS => "SS",
		StyleRank.S => "S",
		StyleRank.A => "A",
		StyleRank.B => "B",
		StyleRank.C => "C",
		_ => "D"
	};

	private void RecalculateStyleRank()
	{
		StyleRank next = _stylePoints switch
		{
			>= 145f => StyleRank.SS,
			>= 100f => StyleRank.S,
			>= 65f => StyleRank.A,
			>= 35f => StyleRank.B,
			>= 15f => StyleRank.C,
			_ => StyleRank.D
		};

		CurrentStyleRank = next;
		if (next > HighestStyleRank)
		{
			HighestStyleRank = next;
		}

		OnStyleChanged?.Invoke(CurrentStyleRank, StyleProgressNormalized);
	}

	private void HandlePlayerDamagedStyle(float _amount, Node2D? _source)
	{
		_stylePoints = MathF.Max(0f, _stylePoints - 38f);
		RecalculateStyleRank();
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

		float charMult = CharacterArchetype.Get(ActiveCharacter).CurrencyMultiplier;
		float styleMult = StyleShardMultiplier;
		int finalAmount = Mathf.Max(1, Mathf.RoundToInt(amount * charMult * styleMult));

		ChronoShards += finalAmount;
		TotalShardsEarned += finalAmount;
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
		AddStylePoints(14f);
	}

	private void HandlePerfectDodge(Vector2 _globalPos)
	{
		PerfectDodgesCount++;
		IncrementCombo();
		AddStylePoints(18f);
	}

	private void HandleRoomCleared()
	{
		RoomsClearedCount++;
	}
}
