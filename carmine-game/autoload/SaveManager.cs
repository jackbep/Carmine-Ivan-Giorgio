using System;
using System.Collections.Generic;
using CarmineGame.Resources;
using Godot;

namespace CarmineGame.Autoload;

public enum DifficultyTier
{
	Standard,
	Veteran,
	CriticalProtocol,
	SingularityNightmare
}

public readonly record struct DifficultyProfile(
	DifficultyTier Tier,
	string Title,
	string Description,
	float EnemyHpScale,
	float EnemySpeedScale,
	float HazardScale,
	float ShopPriceScale,
	float CoreRewardMultiplier,
	int UnlockCostCores);

/// <summary>
/// Persistent progression manager saved to <c>user://save.cfg</c>.
/// Tracks Chrono Cores (Nuclei), unlocked characters, unlocked rare prosthetics/items,
/// difficulty ascensions, and lifetime run milestones.
/// </summary>
public partial class SaveManager : Node
{
	private const string SavePath = "user://save.cfg";
	private const string LegacyMetaPath = "user://meta_save.cfg";
	private const string CoreSection = "save";
	private const string UnlocksSection = "unlocks";

	public static readonly DifficultyProfile[] Difficulties =
	{
		new(DifficultyTier.Standard, "STANDARD", "Esperienza calibrata: parametri nemici e negozio standard.", 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0),
		new(DifficultyTier.Veteran, "VETERANO", "+25% HP nemici, +15% velocità nemica, +20% Nuclei.", 1.25f, 1.15f, 1.15f, 1.10f, 1.20f, 15),
		new(DifficultyTier.CriticalProtocol, "PROTOCOLLO CRITICO", "+55% HP nemici, più Élite, +25% prezzi, +45% Nuclei.", 1.55f, 1.22f, 1.35f, 1.25f, 1.45f, 30),
		new(DifficultyTier.SingularityNightmare, "INCUBO SINGOLARITÀ", "+90% HP nemici, +30% velocità, +50% prezzi, +80% Nuclei.", 1.90f, 1.30f, 1.60f, 1.50f, 1.80f, 50)
	};

	public static SaveManager Instance { get; private set; } = null!;

	private readonly HashSet<string> _unlockedCharacters = new(StringComparer.Ordinal) { "Vector", "Spectre", "Colossus", "Kronos" };
	private readonly HashSet<string> _unlockedProsthetics = new(StringComparer.Ordinal)
	{
		"pulse_arm", "scatter_cannon", "slash_blade", "prism_laser", "auto_turret", "kinetic_thruster"
	};
	private readonly HashSet<string> _unlockedDifficulties = new(StringComparer.Ordinal) { "Standard" };
	private readonly HashSet<string> _unlockedItemPools = new(StringComparer.Ordinal);

	public int ChronoCores { get; private set; }
	public int TotalRuns { get; private set; }
	public int BestLevel { get; private set; }
	public int TotalKills { get; private set; }
	public int TotalBosses { get; private set; }
	public int TotalSecrets { get; private set; }
	public CharacterId SelectedCharacter { get; set; } = CharacterId.Vector;
	public DifficultyTier SelectedDifficulty { get; set; } = DifficultyTier.Standard;

	public event Action? OnSaveChanged;

	public override void _EnterTree()
	{
		if (Instance is not null && Instance != this)
		{
			QueueFree();
			return;
		}

		Instance = this;
		LoadSave();
	}

	public override void _ExitTree()
	{
		if (Instance == this)
		{
			OnSaveChanged = null;
			Instance = null!;
		}
	}

	public static DifficultyProfile GetDifficultyProfile(DifficultyTier tier)
	{
		for (int i = 0; i < Difficulties.Length; i++)
		{
			if (Difficulties[i].Tier == tier)
			{
				return Difficulties[i];
			}
		}

		return Difficulties[0];
	}

	public bool IsCharacterUnlocked(CharacterId id) => _unlockedCharacters.Contains(id.ToString());
	public bool IsProstheticUnlocked(string id) => _unlockedProsthetics.Contains(id);
	public bool IsDifficultyUnlocked(DifficultyTier tier) => _unlockedDifficulties.Contains(tier.ToString());
	public bool IsItemPoolUnlocked(string poolKey) => _unlockedItemPools.Contains(poolKey);

	public void AddCores(int amount)
	{
		if (amount <= 0)
		{
			return;
		}

		ChronoCores += amount;
		SaveData();
		OnSaveChanged?.Invoke();
	}

	public bool SpendCores(int amount)
	{
		if (amount <= 0)
		{
			return true;
		}

		if (ChronoCores < amount)
		{
			return false;
		}

		ChronoCores -= amount;
		SaveData();
		OnSaveChanged?.Invoke();
		return true;
	}

	public bool TryUnlockCharacter(CharacterId id, int cost)
	{
		if (IsCharacterUnlocked(id) || !SpendCores(cost))
		{
			return false;
		}

		_unlockedCharacters.Add(id.ToString());
		SaveData();
		OnSaveChanged?.Invoke();
		return true;
	}

	public bool TryUnlockProsthetic(string id, int cost)
	{
		if (IsProstheticUnlocked(id) || !SpendCores(cost))
		{
			return false;
		}

		_unlockedProsthetics.Add(id);
		SaveData();
		OnSaveChanged?.Invoke();
		return true;
	}

	public bool TryUnlockDifficulty(DifficultyTier tier, int cost)
	{
		if (IsDifficultyUnlocked(tier) || !SpendCores(cost))
		{
			return false;
		}

		_unlockedDifficulties.Add(tier.ToString());
		SaveData();
		OnSaveChanged?.Invoke();
		return true;
	}

	public bool TryUnlockItemPool(string poolKey, int cost)
	{
		if (IsItemPoolUnlocked(poolKey) || !SpendCores(cost))
		{
			return false;
		}

		_unlockedItemPools.Add(poolKey);
		SaveData();
		OnSaveChanged?.Invoke();
		return true;
	}

	public int RecordRunCompleted(int levelReached, int kills, int bosses, int orbs, int perfectDodges, int secrets, float coreMultiplier = 1f)
	{
		int baseCores = Math.Max(3, levelReached * 3 + bosses * 12 + secrets * 4 + kills / 3 + perfectDodges);
		DifficultyProfile diff = GetDifficultyProfile(SelectedDifficulty);
		int earned = Mathf.Max(3, Mathf.RoundToInt(baseCores * diff.CoreRewardMultiplier * coreMultiplier));

		ChronoCores += earned;
		TotalRuns++;
		if (levelReached > BestLevel) BestLevel = levelReached;
		TotalKills += kills;
		TotalBosses += bosses;
		TotalSecrets += secrets;

		// Auto-unlock Veteran after defeating at least 1 boss in a run
		if (bosses >= 1 && !IsDifficultyUnlocked(DifficultyTier.Veteran))
		{
			_unlockedDifficulties.Add(DifficultyTier.Veteran.ToString());
		}

		if (bosses >= 2 && !IsDifficultyUnlocked(DifficultyTier.CriticalProtocol))
		{
			_unlockedDifficulties.Add(DifficultyTier.CriticalProtocol.ToString());
		}

		if (bosses >= 3 && !IsDifficultyUnlocked(DifficultyTier.SingularityNightmare))
		{
			_unlockedDifficulties.Add(DifficultyTier.SingularityNightmare.ToString());
		}

		SaveData();
		OnSaveChanged?.Invoke();
		return earned;
	}

	public void LoadSave()
	{
		var cfg = new ConfigFile();
		Error err = cfg.Load(SavePath);
		if (err != Error.Ok)
		{
			// Migrate legacy meta_save.cfg if present
			var legacy = new ConfigFile();
			if (legacy.Load(LegacyMetaPath) == Error.Ok)
			{
				ChronoCores = Math.Max(0, (int)legacy.GetValue("meta", "void_echoes", 0));
				TotalRuns = Math.Max(0, (int)legacy.GetValue("meta", "total_runs", 0));
				BestLevel = Math.Max(0, (int)legacy.GetValue("meta", "best_level", 0));
				TotalKills = Math.Max(0, (int)legacy.GetValue("meta", "total_kills", 0));
				TotalBosses = Math.Max(0, (int)legacy.GetValue("meta", "total_bosses", 0));
			}
			SaveData();
			return;
		}

		ChronoCores = Math.Max(0, (int)cfg.GetValue(CoreSection, "chrono_cores", 0));
		TotalRuns = Math.Max(0, (int)cfg.GetValue(CoreSection, "total_runs", 0));
		BestLevel = Math.Max(0, (int)cfg.GetValue(CoreSection, "best_level", 0));
		TotalKills = Math.Max(0, (int)cfg.GetValue(CoreSection, "total_kills", 0));
		TotalBosses = Math.Max(0, (int)cfg.GetValue(CoreSection, "total_bosses", 0));
		TotalSecrets = Math.Max(0, (int)cfg.GetValue(CoreSection, "total_secrets", 0));

		int selChar = (int)cfg.GetValue(CoreSection, "selected_character", 0);
		SelectedCharacter = Enum.IsDefined(typeof(CharacterId), selChar) ? (CharacterId)selChar : CharacterId.Vector;

		int selDiff = (int)cfg.GetValue(CoreSection, "selected_difficulty", 0);
		SelectedDifficulty = Enum.IsDefined(typeof(DifficultyTier), selDiff) ? (DifficultyTier)selDiff : DifficultyTier.Standard;

		LoadStringList(cfg, UnlocksSection, "characters", _unlockedCharacters);
		LoadStringList(cfg, UnlocksSection, "prosthetics", _unlockedProsthetics);
		LoadStringList(cfg, UnlocksSection, "difficulties", _unlockedDifficulties);
		LoadStringList(cfg, UnlocksSection, "item_pools", _unlockedItemPools);

		if (!IsCharacterUnlocked(SelectedCharacter))
		{
			SelectedCharacter = CharacterId.Vector;
		}

		if (!IsDifficultyUnlocked(SelectedDifficulty))
		{
			SelectedDifficulty = DifficultyTier.Standard;
		}
	}

	public void SaveData()
	{
		var cfg = new ConfigFile();
		cfg.SetValue(CoreSection, "chrono_cores", ChronoCores);
		cfg.SetValue(CoreSection, "total_runs", TotalRuns);
		cfg.SetValue(CoreSection, "best_level", BestLevel);
		cfg.SetValue(CoreSection, "total_kills", TotalKills);
		cfg.SetValue(CoreSection, "total_bosses", TotalBosses);
		cfg.SetValue(CoreSection, "total_secrets", TotalSecrets);
		cfg.SetValue(CoreSection, "selected_character", (int)SelectedCharacter);
		cfg.SetValue(CoreSection, "selected_difficulty", (int)SelectedDifficulty);

		cfg.SetValue(UnlocksSection, "characters", string.Join(",", _unlockedCharacters));
		cfg.SetValue(UnlocksSection, "prosthetics", string.Join(",", _unlockedProsthetics));
		cfg.SetValue(UnlocksSection, "difficulties", string.Join(",", _unlockedDifficulties));
		cfg.SetValue(UnlocksSection, "item_pools", string.Join(",", _unlockedItemPools));

		Error err = cfg.Save(SavePath);
		if (err != Error.Ok)
		{
			GD.PushWarning($"SaveManager: failed to save '{SavePath}' ({err}).");
		}
	}

	private static void LoadStringList(ConfigFile cfg, string section, string key, HashSet<string> target)
	{
		string raw = (string)cfg.GetValue(section, key, string.Empty);
		if (string.IsNullOrWhiteSpace(raw))
		{
			return;
		}

		string[] parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		for (int i = 0; i < parts.Length; i++)
		{
			target.Add(parts[i]);
		}
	}
}
