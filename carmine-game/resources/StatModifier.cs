using Godot;

namespace CarmineGame.Resources;

/// <summary>
/// Strongly-typed gameplay statistics affected by modifiers and queried by components.
/// </summary>
public enum StatType
{
	MaxVitality,
	VitalityDecayRate,
	VitalityGainKill,
	VitalityGainDodge,
	MoveSpeed,
	SprintMultiplier,
	DashCooldown,
	FireRate,
	BulletDamage,
	BulletSpeed,
	CritChance,
	CritDamage,
	ProjectileCount,
	ProjectilePierce,
	ProjectileBounce,
	ExtraJumps,
	ExtraDashCharges,
	ExplosionRadius,
	ChainLightningCount,
	DamageTakenMultiplier,
	EchoShotChance,
	CryoDuration,
	AbilityCooldownScale
}

/// <summary>
/// Arithmetic operation applied during the StatSheet calculation pipeline.
/// </summary>
public enum ModifierOperation
{
	FlatAdd,
	PercentAdd,
	Multiply,
	Override
}

/// <summary>
/// Data-driven stat modifier resource assignable in the Godot Inspector or instantiated by items/rules.
/// </summary>
[GlobalClass]
public partial class StatModifier : Resource
{
	private static readonly StringName EmptySourceId = new(string.Empty);

	[Export]
	public StatType Stat { get; set; } = StatType.MaxVitality;

	[Export]
	public ModifierOperation Operation { get; set; } = ModifierOperation.FlatAdd;

	[Export]
	public float Value { get; set; }

	[Export]
	public StringName SourceId { get; set; } = EmptySourceId;

	public StatModifier()
	{
	}

	public StatModifier(StatType stat, ModifierOperation operation, float value, StringName sourceId)
	{
		Stat = stat;
		Operation = operation;
		Value = value;
		SourceId = sourceId;
	}
}
