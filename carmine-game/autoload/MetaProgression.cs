using System;
using System.Collections.Generic;
using CarmineGame.Resources;
using Godot;

namespace CarmineGame.Autoload;

public enum MetaUpgradeId
{
	VitalityReserve,
	TemporalStability,
	ArsenalPower,
	ThrusterSpeed,
	StartingShards,
	MagnetRange,
	CriticalEdge,
	ChronoCooldown
}

public readonly record struct MetaUpgradeDefinition(
	MetaUpgradeId Id,
	string Title,
	string Description,
	int MaxRank,
	int BaseCost,
	int CostStep);

/// <summary>
/// Persistent roguelike meta-progression saved to <c>user://meta_save.cfg</c>.
/// Tracks Void Echoes, run records, and permanent starting upgrades.
/// </summary>
public partial class MetaProgression : Node
{
	private const string SavePath = "user://meta_save.cfg";
	private const string MetaSection = "meta";
	private const string UpgradesSection = "upgrades";

	public static readonly MetaUpgradeDefinition[] Definitions =
	{
		new(MetaUpgradeId.VitalityReserve, "Riserva Vitale", "+10 Vitalita' Massima per rango", 5, 18, 12),
		new(MetaUpgradeId.TemporalStability, "Stabilita' Temporale", "-6% decadimento vitale per rango", 5, 22, 16),
		new(MetaUpgradeId.ArsenalPower, "Arsenale del Vuoto", "+10% Danno proiettili per rango", 5, 20, 14),
		new(MetaUpgradeId.ThrusterSpeed, "Propulsori Base", "+5% Velocita' di movimento per rango", 4, 18, 14),
		new(MetaUpgradeId.StartingShards, "Borsa di Frammenti", "+12 Frammenti iniziali per rango", 4, 15, 12),
		new(MetaUpgradeId.MagnetRange, "Campo Magnetico", "+35 px raggio raccolta frammenti", 3, 14, 12),
		new(MetaUpgradeId.CriticalEdge, "Istinto Letale", "+4% Probabilita' Critico base per rango", 4, 24, 18),
		new(MetaUpgradeId.ChronoCooldown, "Risonanza Crono", "-7% Ricarica Dash & Onda Crono per rango", 4, 22, 16)
	};

	public static MetaProgression Instance { get; private set; } = null!;

	private readonly int[] _ranks = new int[Enum.GetValues<MetaUpgradeId>().Length];

	public int VoidEchoes { get; private set; }
	public int TotalRuns { get; private set; }
	public int BestLevel { get; private set; }
	public int TotalKills { get; private set; }
	public int TotalBosses { get; private set; }

	public event Action? OnMetaChanged;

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
			OnMetaChanged = null;
			Instance = null!;
		}
	}

	public int GetRank(MetaUpgradeId id) => _ranks[(int)id];

	public static MetaUpgradeDefinition GetDefinition(MetaUpgradeId id)
	{
		for (int i = 0; i < Definitions.Length; i++)
		{
			if (Definitions[i].Id == id)
			{
				return Definitions[i];
			}
		}

		return Definitions[0];
	}

	public int GetCost(MetaUpgradeId id)
	{
		MetaUpgradeDefinition def = GetDefinition(id);
		int rank = GetRank(id);
		if (rank >= def.MaxRank)
		{
			return int.MaxValue;
		}

		return def.BaseCost + rank * def.CostStep;
	}

	public bool CanAfford(MetaUpgradeId id)
	{
		MetaUpgradeDefinition def = GetDefinition(id);
		return GetRank(id) < def.MaxRank && VoidEchoes >= GetCost(id);
	}

	public bool TryBuyUpgrade(MetaUpgradeId id)
	{
		MetaUpgradeDefinition def = GetDefinition(id);
		int rank = GetRank(id);
		if (rank >= def.MaxRank)
		{
			return false;
		}

		int cost = GetCost(id);
		if (VoidEchoes < cost)
		{
			return false;
		}

		VoidEchoes -= cost;
		_ranks[(int)id] = rank + 1;
		SaveData();
		OnMetaChanged?.Invoke();
		return true;
	}

	public int AwardRunEchoes(int levelReached, int kills, int bosses, int orbs, int perfectDodges)
	{
		int earned = Math.Max(4, levelReached * 6 + kills * 2 + bosses * 22 + orbs + perfectDodges * 2);
		VoidEchoes += earned;
		TotalRuns++;
		if (levelReached > BestLevel)
		{
			BestLevel = levelReached;
		}

		TotalKills += kills;
		TotalBosses += bosses;
		SaveData();
		OnMetaChanged?.Invoke();
		return earned;
	}

	public float GetBonusMaxVitality() => GetRank(MetaUpgradeId.VitalityReserve) * 10f;
	public int GetStartingShards() => GetRank(MetaUpgradeId.StartingShards) * 12;
	public float GetMagnetBonusRadius() => GetRank(MetaUpgradeId.MagnetRange) * 35f;

	public void PopulateStartingModifiers(List<StatModifier> target)
	{
		int vitRank = GetRank(MetaUpgradeId.VitalityReserve);
		if (vitRank > 0)
		{
			target.Add(new StatModifier(StatType.MaxVitality, ModifierOperation.FlatAdd, vitRank * 10f, new StringName("meta_vit")));
		}

		int stabRank = GetRank(MetaUpgradeId.TemporalStability);
		if (stabRank > 0)
		{
			target.Add(new StatModifier(StatType.VitalityDecayRate, ModifierOperation.PercentAdd, -stabRank * 0.06f, new StringName("meta_decay")));
		}

		int dmgRank = GetRank(MetaUpgradeId.ArsenalPower);
		if (dmgRank > 0)
		{
			target.Add(new StatModifier(StatType.BulletDamage, ModifierOperation.PercentAdd, dmgRank * 0.10f, new StringName("meta_dmg")));
		}

		int spdRank = GetRank(MetaUpgradeId.ThrusterSpeed);
		if (spdRank > 0)
		{
			target.Add(new StatModifier(StatType.MoveSpeed, ModifierOperation.PercentAdd, spdRank * 0.05f, new StringName("meta_spd")));
		}

		int critRank = GetRank(MetaUpgradeId.CriticalEdge);
		if (critRank > 0)
		{
			target.Add(new StatModifier(StatType.CritChance, ModifierOperation.FlatAdd, critRank * 0.04f, new StringName("meta_crit")));
		}

		int cdRank = GetRank(MetaUpgradeId.ChronoCooldown);
		if (cdRank > 0)
		{
			target.Add(new StatModifier(StatType.DashCooldown, ModifierOperation.PercentAdd, -cdRank * 0.07f, new StringName("meta_dash_cd")));
			target.Add(new StatModifier(StatType.AbilityCooldownScale, ModifierOperation.PercentAdd, -cdRank * 0.07f, new StringName("meta_abi_cd")));
		}
	}

	public void LoadSave()
	{
		var cfg = new ConfigFile();
		if (cfg.Load(SavePath) != Error.Ok)
		{
			return;
		}

		VoidEchoes = Math.Max(0, (int)cfg.GetValue(MetaSection, "void_echoes", 0));
		TotalRuns = Math.Max(0, (int)cfg.GetValue(MetaSection, "total_runs", 0));
		BestLevel = Math.Max(0, (int)cfg.GetValue(MetaSection, "best_level", 0));
		TotalKills = Math.Max(0, (int)cfg.GetValue(MetaSection, "total_kills", 0));
		TotalBosses = Math.Max(0, (int)cfg.GetValue(MetaSection, "total_bosses", 0));

		foreach (MetaUpgradeDefinition def in Definitions)
		{
			int saved = (int)cfg.GetValue(UpgradesSection, def.Id.ToString(), 0);
			_ranks[(int)def.Id] = Math.Clamp(saved, 0, def.MaxRank);
		}
	}

	public void SaveData()
	{
		var cfg = new ConfigFile();
		cfg.SetValue(MetaSection, "void_echoes", VoidEchoes);
		cfg.SetValue(MetaSection, "total_runs", TotalRuns);
		cfg.SetValue(MetaSection, "best_level", BestLevel);
		cfg.SetValue(MetaSection, "total_kills", TotalKills);
		cfg.SetValue(MetaSection, "total_bosses", TotalBosses);

		foreach (MetaUpgradeDefinition def in Definitions)
		{
			cfg.SetValue(UpgradesSection, def.Id.ToString(), _ranks[(int)def.Id]);
		}

		Error err = cfg.Save(SavePath);
		if (err != Error.Ok)
		{
			GD.PushWarning($"MetaProgression: failed to save '{SavePath}' ({err}).");
		}
	}
}
