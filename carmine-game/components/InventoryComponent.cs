using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Combat;
using CarmineGame.Resources;
using CarmineGame.Roguelike;
using Godot;

namespace CarmineGame.Components;

/// <summary>
/// Tracks passive items, item tag counts, active prosthetics, and evaluates
/// explicit tag-based + duo synergies for the player.
/// </summary>
[GlobalClass]
public partial class InventoryComponent : Node
{
	private static readonly StringName GroupEnemies = new("enemies");
	private static readonly StringName GroupPlayer = new("player");

	private readonly List<ItemData> _items = new();
	private readonly Dictionary<ItemTag, int> _tagCounts = new();

	private StatSheet? _statSheet;
	private VitalityComponent? _vitality;
	private ProstheticRig? _prostheticRig;
	private float _slowMoTimer;

	public IReadOnlyList<ItemData> Items => _items;
	public bool HasHyperSlide => RunManager.Instance?.HasSynergy("iper_scivolata") == true;
	public bool HasVitalParadox => RunManager.Instance?.HasSynergy("paradosso_vitale") == true;
	public bool HasThermalOverload => RunManager.Instance?.HasSynergy("sovraccarico_termico") == true;
	public bool HasAbsoluteVoid => RunManager.Instance?.HasSynergy("vuoto_assoluto") == true;
	public bool HasDoublePulse => RunManager.Instance?.HasSynergy("doppio_impulso") == true;
	public bool HasInertiaFrost => RunManager.Instance?.HasSynergy("gelo_inerzia") == true;

	public event Action? OnInventoryChanged;

	public override void _Ready()
	{
		Node? parent = GetParent();
		_statSheet = parent?.GetNodeOrNull<StatSheet>("StatSheet");
		_vitality = parent?.GetNodeOrNull<VitalityComponent>("VitalityComponent");
		_prostheticRig = parent?.GetNodeOrNull<ProstheticRig>("ProstheticRig");

		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnEnemyKilled += HandleEnemyKilled;
			EventBus.Instance.OnPerfectDodgePerformed += HandlePerfectDodge;
		}
	}

	public override void _ExitTree()
	{
		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnEnemyKilled -= HandleEnemyKilled;
			EventBus.Instance.OnPerfectDodgePerformed -= HandlePerfectDodge;
		}

		if (_slowMoTimer > 0f)
		{
			Engine.TimeScale = 1.0;
		}

		OnInventoryChanged = null;
	}

	public override void _Process(double delta)
	{
		if (_slowMoTimer > 0f)
		{
			// Unscaled real-time countdown so tactical slow-mo resolves reliably
			float unscaledDt = (float)(delta / Math.Max(0.1, Engine.TimeScale));
			_slowMoTimer -= unscaledDt;
			if (_slowMoTimer <= 0f)
			{
				_slowMoTimer = 0f;
				Engine.TimeScale = 1.0;
			}
		}
	}

	public void BindProstheticRig(ProstheticRig rig)
	{
		_prostheticRig = rig;
		EvaluateAllSynergies();
	}

	public int GetTagCount(ItemTag tag) => _tagCounts.GetValueOrDefault(tag, 0);

	public void RegisterItem(ItemData item)
	{
		_items.Add(item);
		IncrementTagIfSet(item.Tags, ItemTag.Kinetic);
		IncrementTagIfSet(item.Tags, ItemTag.Thermal);
		IncrementTagIfSet(item.Tags, ItemTag.Chrono);
		IncrementTagIfSet(item.Tags, ItemTag.Void);
		IncrementTagIfSet(item.Tags, ItemTag.Vampiric);
		IncrementTagIfSet(item.Tags, ItemTag.Mobility);

		EvaluateAllSynergies();
		OnInventoryChanged?.Invoke();
	}

	public void EvaluateAllSynergies()
	{
		RunManager? rm = RunManager.Instance;
		if (rm is null)
		{
			return;
		}

		int kinetic = GetTagCount(ItemTag.Kinetic);
		int thermal = GetTagCount(ItemTag.Thermal);
		int chrono = GetTagCount(ItemTag.Chrono);
		int voidCount = GetTagCount(ItemTag.Void);
		int vampiric = GetTagCount(ItemTag.Vampiric);
		int mobility = GetTagCount(ItemTag.Mobility);

		bool hasCorrupted = false;
		for (int i = 0; i < _items.Count; i++)
		{
			if (_items[i].Rarity == RelicRarity.Cursed)
			{
				hasCorrupted = true;
				break;
			}
		}

		if (mobility >= 1 && kinetic >= 1)
		{
			if (rm.RegisterSynergy("iper_scivolata", "Iper-Scivolata"))
			{
				_statSheet?.AddModifier(new StatModifier(StatType.MoveSpeed, ModifierOperation.PercentAdd, 0.10f, new StringName("syn_iperscivolata")));
			}
		}

		if (chrono >= 1 && vampiric >= 1)
		{
			if (rm.RegisterSynergy("paradosso_vitale", "Paradosso Vitale"))
			{
				_statSheet?.AddModifier(new StatModifier(StatType.VitalityGainKill, ModifierOperation.FlatAdd, 3f, new StringName("syn_paradossovitale")));
			}
		}

		if (thermal >= 2)
		{
			if (rm.RegisterSynergy("sovraccarico_termico", "Sovraccarico Termico"))
			{
				_statSheet?.AddModifier(new StatModifier(StatType.ExplosionRadius, ModifierOperation.FlatAdd, 48f, new StringName("syn_termico")));
			}
		}

		if (voidCount >= 1 && hasCorrupted)
		{
			if (rm.RegisterSynergy("vuoto_assoluto", "Vuoto Assoluto"))
			{
				_statSheet?.AddModifier(new StatModifier(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.15f, new StringName("syn_vuotoassoluto")));
			}
		}

		int offensiveProsthetics = _prostheticRig?.GetOffensiveProstheticCount() ?? rm.EquippedProstheticsCount;
		if (offensiveProsthetics >= 2)
		{
			if (rm.RegisterSynergy("doppio_impulso", "Doppio Impulso"))
			{
				_statSheet?.AddModifier(new StatModifier(StatType.FireRate, ModifierOperation.PercentAdd, 0.20f, new StringName("syn_doppioimpulso")));
			}
		}

		if (kinetic >= 2)
		{
			if (rm.RegisterSynergy("gelo_inerzia", "Gelo d'Inerzia"))
			{
				_statSheet?.AddModifier(new StatModifier(StatType.CryoDuration, ModifierOperation.FlatAdd, 1.2f, new StringName("syn_geloinerzia")));
			}
		}
	}

	private void IncrementTagIfSet(ItemTag mask, ItemTag flag)
	{
		if ((mask & flag) == flag)
		{
			_tagCounts[flag] = _tagCounts.GetValueOrDefault(flag, 0) + 1;
		}
	}

	private void HandleEnemyKilled(Node2D enemyNode, Vector2 globalPos, float _overkill)
	{
		if (HasVitalParadox && !GetTree().Paused)
		{
			TriggerTacticalSlowMo(0.30f, 0.55f);
		}

		if (HasThermalOverload && _statSheet is not null && IsInstanceValid(_statSheet))
		{
			float blastDmg = _statSheet.GetStat(StatType.BulletDamage) * 1.35f;
			var enemies = GetTree()?.GetNodesInGroup(GroupEnemies);
			if (enemies is not null)
			{
				const float rSq = 110f * 110f;
				foreach (Node n in enemies)
				{
					if (n is IDamageableEnemy other && other.IsAlive && other.EnemyNode != enemyNode)
					{
						if (other.EnemyNode.GlobalPosition.DistanceSquaredTo(globalPos) <= rSq)
						{
							other.TakeDamage(blastDmg, true, (other.EnemyNode.GlobalPosition - globalPos).Normalized() * 200f);
						}
					}
				}
			}

			EventBus.Instance?.EmitWorldPopup(globalPos + new Vector2(0f, -18f), "ESPLOSIONE TERMICA!", new Color("#ff7a38"));
		}
	}

	private void HandlePerfectDodge(Vector2 globalPos)
	{
		if (!HasAbsoluteVoid || _statSheet is null || !IsInstanceValid(_statSheet))
		{
			return;
		}

		float novaDmg = _statSheet.GetStat(StatType.BulletDamage) * 2.1f;
		var enemies = GetTree()?.GetNodesInGroup(GroupEnemies);
		if (enemies is not null)
		{
			const float rSq = 175f * 175f;
			foreach (Node n in enemies)
			{
				if (n is IDamageableEnemy enemy && enemy.IsAlive)
				{
					if (enemy.EnemyNode.GlobalPosition.DistanceSquaredTo(globalPos) <= rSq)
					{
						enemy.TakeDamage(novaDmg, true, (enemy.EnemyNode.GlobalPosition - globalPos).Normalized() * 260f);
					}
				}
			}
		}

		if (GetParent() is CharacterBody2d player)
		{
			player.Weapon?.TriggerDashShockwave(globalPos, 175f, 0f);
		}

		EventBus.Instance?.EmitWorldPopup(globalPos + new Vector2(0f, -44f), "VUOTO ASSOLUTO!", new Color("#b88cff"));
	}

	public void TriggerTacticalSlowMo(float durationSeconds, float scale)
	{
		if (GetTree().Paused)
		{
			return;
		}

		_slowMoTimer = MathF.Max(_slowMoTimer, durationSeconds);
		Engine.TimeScale = Math.Clamp(scale, 0.25f, 1.0f);
	}
}
