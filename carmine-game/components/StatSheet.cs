using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Resources;
using Godot;

namespace CarmineGame.Components;

/// <summary>
/// Component maintaining entity base stats, modifier stacking, and cached O(1) stat lookups.
/// </summary>
[GlobalClass]
public partial class StatSheet : Node
{
	private static readonly int StatCount = Enum.GetValues<StatType>().Length;

	private readonly float[] _baseStats = CreateDefaultBaseStats();
	private readonly float[] _cachedValues = new float[StatCount];
	private readonly bool[] _hasCached = new bool[StatCount];
	private readonly List<StatModifier> _modifiers = new();
	private bool _isReady;

	/// <summary>High-frequency C# event emitted whenever a cached stat value changes.</summary>
	public event Action<StatType, float>? OnStatChanged;

	/// <summary>Godot signal for editor-connected listeners (passes <see cref="StatType"/> cast to int).</summary>
	[Signal]
	public delegate void StatChangedEventHandler(int stat, float newValue);

	[ExportGroup("Base Stats")]
	[Export]
	public float BaseMaxVitality
	{
		get => _baseStats[(int)StatType.MaxVitality];
		set => SetBaseStat(StatType.MaxVitality, value);
	}

	[Export]
	public float BaseVitalityDecayRate
	{
		get => _baseStats[(int)StatType.VitalityDecayRate];
		set => SetBaseStat(StatType.VitalityDecayRate, value);
	}

	[Export]
	public float BaseVitalityGainKill
	{
		get => _baseStats[(int)StatType.VitalityGainKill];
		set => SetBaseStat(StatType.VitalityGainKill, value);
	}

	[Export]
	public float BaseVitalityGainDodge
	{
		get => _baseStats[(int)StatType.VitalityGainDodge];
		set => SetBaseStat(StatType.VitalityGainDodge, value);
	}

	[Export]
	public float BaseMoveSpeed
	{
		get => _baseStats[(int)StatType.MoveSpeed];
		set => SetBaseStat(StatType.MoveSpeed, value);
	}

	[Export]
	public float BaseSprintMultiplier
	{
		get => _baseStats[(int)StatType.SprintMultiplier];
		set => SetBaseStat(StatType.SprintMultiplier, value);
	}

	[Export]
	public float BaseDashCooldown
	{
		get => _baseStats[(int)StatType.DashCooldown];
		set => SetBaseStat(StatType.DashCooldown, value);
	}

	[Export]
	public float BaseFireRate
	{
		get => _baseStats[(int)StatType.FireRate];
		set => SetBaseStat(StatType.FireRate, value);
	}

	[Export]
	public float BaseBulletDamage
	{
		get => _baseStats[(int)StatType.BulletDamage];
		set => SetBaseStat(StatType.BulletDamage, value);
	}

	[Export]
	public float BaseBulletSpeed
	{
		get => _baseStats[(int)StatType.BulletSpeed];
		set => SetBaseStat(StatType.BulletSpeed, value);
	}

	[Export]
	public float BaseCritChance
	{
		get => _baseStats[(int)StatType.CritChance];
		set => SetBaseStat(StatType.CritChance, value);
	}

	[Export]
	public float BaseCritDamage
	{
		get => _baseStats[(int)StatType.CritDamage];
		set => SetBaseStat(StatType.CritDamage, value);
	}

	[Export]
	public float BaseProjectileCount
	{
		get => _baseStats[(int)StatType.ProjectileCount];
		set => SetBaseStat(StatType.ProjectileCount, value);
	}

	[Export]
	public float BaseProjectilePierce
	{
		get => _baseStats[(int)StatType.ProjectilePierce];
		set => SetBaseStat(StatType.ProjectilePierce, value);
	}

	[Export]
	public float BaseProjectileBounce
	{
		get => _baseStats[(int)StatType.ProjectileBounce];
		set => SetBaseStat(StatType.ProjectileBounce, value);
	}

	[Export]
	public float BaseExtraJumps
	{
		get => _baseStats[(int)StatType.ExtraJumps];
		set => SetBaseStat(StatType.ExtraJumps, value);
	}

	[Export]
	public float BaseExtraDashCharges
	{
		get => _baseStats[(int)StatType.ExtraDashCharges];
		set => SetBaseStat(StatType.ExtraDashCharges, value);
	}

	[Export]
	public float BaseExplosionRadius
	{
		get => _baseStats[(int)StatType.ExplosionRadius];
		set => SetBaseStat(StatType.ExplosionRadius, value);
	}

	[Export]
	public float BaseChainLightningCount
	{
		get => _baseStats[(int)StatType.ChainLightningCount];
		set => SetBaseStat(StatType.ChainLightningCount, value);
	}

	[Export]
	public float BaseDamageTakenMultiplier
	{
		get => _baseStats[(int)StatType.DamageTakenMultiplier];
		set => SetBaseStat(StatType.DamageTakenMultiplier, value);
	}

	[Export]
	public float BaseEchoShotChance
	{
		get => _baseStats[(int)StatType.EchoShotChance];
		set => SetBaseStat(StatType.EchoShotChance, value);
	}

	[Export]
	public float BaseCryoDuration
	{
		get => _baseStats[(int)StatType.CryoDuration];
		set => SetBaseStat(StatType.CryoDuration, value);
	}

	[Export]
	public float BaseAbilityCooldownScale
	{
		get => _baseStats[(int)StatType.AbilityCooldownScale];
		set => SetBaseStat(StatType.AbilityCooldownScale, value);
	}

	[Export]
	public Godot.Collections.Array<StatModifier> InitialModifiers { get; set; } = new();

	public override void _Ready()
	{
		if (InitialModifiers is not null)
		{
			for (int i = 0; i < InitialModifiers.Count; i++)
			{
				StatModifier? mod = InitialModifiers[i];
				if (mod is not null)
				{
					_modifiers.Add(mod);
				}
			}
		}

		if (GetParent() is CharacterBody2d && MetaProgression.Instance is not null)
		{
			MetaProgression.Instance.PopulateStartingModifiers(_modifiers);
		}

		_isReady = true;
		RecalculateAll();
	}

	public override void _ExitTree()
	{
		OnStatChanged = null;
	}

	public float GetBaseStat(StatType stat)
	{
		return _baseStats[(int)stat];
	}

	public void SetBaseStat(StatType stat, float value)
	{
		int index = (int)stat;
		_baseStats[index] = value;

		if (_isReady)
		{
			RecalculateStat(stat);
		}
		else
		{
			_hasCached[index] = false;
		}
	}

	/// <summary>
	/// Returns the cached final value for <paramref name="stat"/> in O(1) with zero heap allocations.
	/// </summary>
	public float GetStat(StatType stat)
	{
		int index = (int)stat;
		if (!_hasCached[index])
		{
			RecalculateStat(stat);
		}

		return _cachedValues[index];
	}

	public void AddModifier(StatModifier modifier)
	{
		ArgumentNullException.ThrowIfNull(modifier);
		_modifiers.Add(modifier);
		RecalculateStat(modifier.Stat);
	}

	public bool RemoveModifier(StatModifier modifier)
	{
		ArgumentNullException.ThrowIfNull(modifier);
		if (!_modifiers.Remove(modifier))
		{
			return false;
		}

		RecalculateStat(modifier.Stat);
		return true;
	}

	/// <summary>
	/// Removes all modifiers matching <paramref name="sourceId"/> and recalculates only affected stats.
	/// </summary>
	public int RemoveModifiersBySource(StringName sourceId)
	{
		if (sourceId is null || sourceId.IsEmpty)
		{
			return 0;
		}

		int removedCount = 0;
		Span<bool> affectedStats = stackalloc bool[StatCount];

		for (int i = _modifiers.Count - 1; i >= 0; i--)
		{
			StatModifier mod = _modifiers[i];
			if (mod.SourceId == sourceId)
			{
				affectedStats[(int)mod.Stat] = true;
				_modifiers.RemoveAt(i);
				removedCount++;
			}
		}

		if (removedCount > 0)
		{
			for (int i = 0; i < StatCount; i++)
			{
				if (affectedStats[i])
				{
					RecalculateStat((StatType)i);
				}
			}
		}

		return removedCount;
	}

	public void ClearModifiers()
	{
		if (_modifiers.Count == 0)
		{
			return;
		}

		_modifiers.Clear();
		RecalculateAll();
	}

	public void RecalculateAll()
	{
		for (int i = 0; i < StatCount; i++)
		{
			RecalculateStat((StatType)i);
		}
	}

	private void RecalculateStat(StatType stat)
	{
		int index = (int)stat;
		float baseValue = _baseStats[index];
		float flatSum = 0.0f;
		float percentSum = 0.0f;
		float multiplier = 1.0f;
		bool hasOverride = false;
		float overrideValue = 0.0f;

		for (int i = 0; i < _modifiers.Count; i++)
		{
			StatModifier mod = _modifiers[i];
			if (mod.Stat != stat)
			{
				continue;
			}

			switch (mod.Operation)
			{
				case ModifierOperation.FlatAdd:
					flatSum += mod.Value;
					break;
				case ModifierOperation.PercentAdd:
					percentSum += mod.Value;
					break;
				case ModifierOperation.Multiply:
					multiplier *= mod.Value;
					break;
				case ModifierOperation.Override:
					hasOverride = true;
					overrideValue = mod.Value;
					break;
			}
		}

		float finalValue = hasOverride
			? overrideValue
			: (baseValue + flatSum) * (1.0f + percentSum) * multiplier;
		finalValue = MathF.Max(0.0f, finalValue);

		bool wasCached = _hasCached[index];
		float oldValue = _cachedValues[index];

		_cachedValues[index] = finalValue;
		_hasCached[index] = true;

		if (!wasCached || !Mathf.IsEqualApprox(oldValue, finalValue))
		{
			OnStatChanged?.Invoke(stat, finalValue);
			EmitSignal(SignalName.StatChanged, index, finalValue);
		}
	}

	private static float[] CreateDefaultBaseStats()
	{
		float[] stats = new float[StatCount];
		stats[(int)StatType.MaxVitality] = 100.0f;
		stats[(int)StatType.VitalityDecayRate] = 1.0f;
		stats[(int)StatType.VitalityGainKill] = 12.0f;
		stats[(int)StatType.VitalityGainDodge] = 18.0f;
		stats[(int)StatType.MoveSpeed] = 200.0f;
		stats[(int)StatType.SprintMultiplier] = 1.4f;
		stats[(int)StatType.DashCooldown] = 0.65f;
		stats[(int)StatType.FireRate] = 4.5f;
		stats[(int)StatType.BulletDamage] = 14.0f;
		stats[(int)StatType.BulletSpeed] = 760.0f;
		stats[(int)StatType.CritChance] = 0.06f;
		stats[(int)StatType.CritDamage] = 1.8f;
		stats[(int)StatType.ProjectileCount] = 1.0f;
		stats[(int)StatType.ProjectilePierce] = 0.0f;
		stats[(int)StatType.ProjectileBounce] = 0.0f;
		stats[(int)StatType.ExtraJumps] = 0.0f;
		stats[(int)StatType.ExtraDashCharges] = 0.0f;
		stats[(int)StatType.ExplosionRadius] = 0.0f;
		stats[(int)StatType.ChainLightningCount] = 0.0f;
		stats[(int)StatType.DamageTakenMultiplier] = 1.0f;
		stats[(int)StatType.EchoShotChance] = 0.0f;
		stats[(int)StatType.CryoDuration] = 0.0f;
		stats[(int)StatType.AbilityCooldownScale] = 1.0f;
		return stats;
	}
}
