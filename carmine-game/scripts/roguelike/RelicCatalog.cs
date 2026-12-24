using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Components;
using CarmineGame.Resources;
using Godot;

namespace CarmineGame.Roguelike;

/// <summary>
/// Master catalog of 22 stackable roguelike relics spanning stats, weapon mods,
/// dodge/dash synergies, and high-risk Void Pacts.
/// </summary>
public static class RelicCatalog
{
	private sealed record RelicDef(
		string Id,
		string Title,
		string Description,
		string Tag,
		RelicRarity Rarity,
		Color Color,
		float InstantHeal,
		params (StatType Stat, ModifierOperation Op, float Value)[] Mods);

	private static readonly Color ColCommon = new("#38f2ff");
	private static readonly Color ColRare = new("#4ef29b");
	private static readonly Color ColEpic = new("#ffbe3b");
	private static readonly Color ColCursed = new("#ff3b5c");

	private static readonly RelicDef[] AllRelics =
	{
		// ---- COMMON ----
		new("broken_chrono", "Cronometro Infranto", "-18% decadimento vitale nel tempo", "TEMPO", RelicRarity.Common, ColCommon, 6f,
			(StatType.VitalityDecayRate, ModifierOperation.PercentAdd, -0.18f)),

		new("quantum_battery", "Batteria Quantica", "+25 Vitalita' Massima e cura +25s", "TEMPO", RelicRarity.Common, ColCommon, 25f,
			(StatType.MaxVitality, ModifierOperation.FlatAdd, 25f)),

		new("plasma_boots", "Stivali al Plasma", "+16% Velocita' di movimento", "MOBILITA'", RelicRarity.Common, ColCommon, 0f,
			(StatType.MoveSpeed, ModifierOperation.PercentAdd, 0.16f)),

		new("hyper_trigger", "Grilletto Iperattivo", "+28% Rateo di fuoco", "ARMA", RelicRarity.Common, ColCommon, 0f,
			(StatType.FireRate, ModifierOperation.PercentAdd, 0.28f)),

		new("heavy_caliber", "Calibro Pesante", "+32% Danno e +15% Velocita' proiettile", "ARMA", RelicRarity.Common, ColCommon, 0f,
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.32f),
			(StatType.BulletSpeed, ModifierOperation.PercentAdd, 0.15f)),

		new("temporal_siphon", "Sifone Temporale", "+6s Vitalita' per ogni nemico ucciso", "TEMPO", RelicRarity.Common, ColCommon, 0f,
			(StatType.VitalityGainKill, ModifierOperation.FlatAdd, 6f)),

		new("ghost_reflex", "Riflessi Fantasma", "+10s extra su Schivata Perfetta", "SCHIVATA", RelicRarity.Common, ColCommon, 0f,
			(StatType.VitalityGainDodge, ModifierOperation.FlatAdd, 10f)),

		// ---- RARE ----
		new("phase_capacitor", "Condensatore di Fase", "+1 Carica Dash e -20% ricarica Dash", "MOBILITA'", RelicRarity.Rare, ColRare, 0f,
			(StatType.ExtraDashCharges, ModifierOperation.FlatAdd, 1f),
			(StatType.DashCooldown, ModifierOperation.PercentAdd, -0.20f)),

		new("aero_thrusters", "Propulsori Aerei", "+1 Salto extra a mezz'aria", "MOBILITA'", RelicRarity.Rare, ColRare, 0f,
			(StatType.ExtraJumps, ModifierOperation.FlatAdd, 1f)),

		new("ricochet_core", "Nucleo Rimbalzante", "I proiettili rimbalzano +1 volta sui muri", "ARMA", RelicRarity.Rare, ColRare, 0f,
			(StatType.ProjectileBounce, ModifierOperation.FlatAdd, 1f),
			(StatType.BulletSpeed, ModifierOperation.PercentAdd, 0.12f)),

		new("piercing_charge", "Carica Perforante", "I colpi trapassano +2 nemici", "ARMA", RelicRarity.Rare, ColRare, 0f,
			(StatType.ProjectilePierce, ModifierOperation.FlatAdd, 2f)),

		new("lethal_crit", "Critico Letale", "+22% Probabilita' Critico e +0.45x Danno Crit", "ARMA", RelicRarity.Rare, ColRare, 0f,
			(StatType.CritChance, ModifierOperation.FlatAdd, 0.22f),
			(StatType.CritDamage, ModifierOperation.FlatAdd, 0.45f)),

		new("kinetic_shield", "Scudo Cinetico", "Blocca 1 colpo ogni 10s salvando il No-Hit", "DIFESA", RelicRarity.Rare, ColRare, 10f),

		new("explosive_step", "Passo Esplosivo", "Il Dash genera un'onda d'urto attorno a te", "SINERGIA", RelicRarity.Rare, ColRare, 0f),

		new("vampiric_hourglass", "Clessidra Vampirica", "Ogni 4 colpi a segno cura +1.6s Vitalita'", "TEMPO", RelicRarity.Rare, ColRare, 8f),

		// ---- EPIC ----
		new("prism_scatter", "Prisma Divergente", "+2 Proiettili simultanei a ventaglio", "ARMA+", RelicRarity.Epic, ColEpic, 0f,
			(StatType.ProjectileCount, ModifierOperation.FlatAdd, 2f),
			(StatType.BulletDamage, ModifierOperation.PercentAdd, -0.10f)),

		new("unstable_warhead", "Testata Instabile", "I colpi esplodono ad area (raggio 68 px)", "ARMA+", RelicRarity.Epic, ColEpic, 0f,
			(StatType.ExplosionRadius, ModifierOperation.FlatAdd, 68f),
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.18f)),

		new("voltaic_arc", "Arco Voltaico", "I colpi rimbalzano come fulmini su +2 nemici", "ARMA+", RelicRarity.Epic, ColEpic, 0f,
			(StatType.ChainLightningCount, ModifierOperation.FlatAdd, 2f),
			(StatType.FireRate, ModifierOperation.PercentAdd, 0.15f)),

		new("temporal_parry", "Parata Temporale", "Schivata Perfetta lancia 4 dardi a ricerca e +1 Dash", "SINERGIA+", RelicRarity.Epic, ColEpic, 0f,
			(StatType.VitalityGainDodge, ModifierOperation.FlatAdd, 8f)),

		new("void_hunger", "Fame del Vuoto", "La Combo moltiplica i danni (fino a +60%)", "SINERGIA+", RelicRarity.Epic, ColEpic, 0f,
			(StatType.CritChance, ModifierOperation.FlatAdd, 0.10f)),

		// ---- CURSED (PATTI DEL VUOTO) ----
		new("blood_pact", "Patto di Sangue", "+75% Danno e +25% Rateo, ma +28% decadimento", "PATTO", RelicRarity.Cursed, ColCursed, 0f,
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.75f),
			(StatType.FireRate, ModifierOperation.PercentAdd, 0.25f),
			(StatType.VitalityDecayRate, ModifierOperation.PercentAdd, 0.28f)),

		new("glass_cannon", "Vetro Fragile", "+90% Danno e +1 Dash, ma -25 Vitalita' Max", "PATTO", RelicRarity.Cursed, ColCursed, 0f,
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.90f),
			(StatType.ExtraDashCharges, ModifierOperation.FlatAdd, 1f),
			(StatType.MaxVitality, ModifierOperation.FlatAdd, -25f))
	};

	public static RelicResource CreateResource(string id)
	{
		for (int i = 0; i < AllRelics.Length; i++)
		{
			if (AllRelics[i].Id == id)
			{
				return BuildResource(AllRelics[i]);
			}
		}

		return BuildResource(AllRelics[0]);
	}

	public static void RollChoices(int count, List<RelicResource> output, bool boostRarity = false)
	{
		output.Clear();
		RandomNumberGenerator? rng = RunManager.Instance?.LootRng;

		var pool = new List<int>(AllRelics.Length);
		for (int i = 0; i < AllRelics.Length; i++)
		{
			pool.Add(i);
		}

		for (int c = 0; c < count && pool.Count > 0; c++)
		{
			float totalWeight = 0f;
			for (int i = 0; i < pool.Count; i++)
			{
				totalWeight += GetWeight(AllRelics[pool[i]].Rarity, boostRarity);
			}

			float roll = (rng is not null ? rng.Randf() : GD.Randf()) * MathF.Max(0.001f, totalWeight);
			float acc = 0f;
			int pickedIdx = 0;

			for (int i = 0; i < pool.Count; i++)
			{
				acc += GetWeight(AllRelics[pool[i]].Rarity, boostRarity);
				if (roll <= acc)
				{
					pickedIdx = i;
					break;
				}
			}

			RelicDef def = AllRelics[pool[pickedIdx]];
			pool.RemoveAt(pickedIdx);
			output.Add(BuildResource(def));
		}
	}

	public static void ApplyRelic(RelicResource relic, StatSheet? stats, VitalityComponent? vitality)
	{
		if (stats is not null && GodotObject.IsInstanceValid(stats))
		{
			for (int i = 0; i < relic.Modifiers.Count; i++)
			{
				StatModifier mod = relic.Modifiers[i];
				if (mod is not null)
				{
					stats.AddModifier(mod);
				}
			}
		}

		if (relic.InstantVitalityHeal > 0f && vitality is not null && GodotObject.IsInstanceValid(vitality))
		{
			vitality.ModifyVitality(relic.InstantVitalityHeal);
		}

		RunManager.Instance?.RegisterRelicStack(relic.RelicId);
		RunManager.Instance?.AcquireItem(relic);
		SoundManager.Instance?.PlayRelicPickup();
	}

	public static string GetRarityLabel(RelicRarity rarity) => rarity switch
	{
		RelicRarity.Common => "COMUNE",
		RelicRarity.Rare => "RARA",
		RelicRarity.Epic => "EPICA",
		RelicRarity.Cursed => "PATTO",
		_ => "RELIQUIA"
	};

	private static float GetWeight(RelicRarity rarity, bool boostRarity)
	{
		if (boostRarity)
		{
			return rarity switch
			{
				RelicRarity.Common => 0.45f,
				RelicRarity.Rare => 1.4f,
				RelicRarity.Epic => 1.2f,
				RelicRarity.Cursed => 0.65f,
				_ => 1f
			};
		}

		return rarity switch
		{
			RelicRarity.Common => 1.6f,
			RelicRarity.Rare => 1.15f,
			RelicRarity.Epic => 0.60f,
			RelicRarity.Cursed => 0.40f,
			_ => 1f
		};
	}

	private static RelicResource BuildResource(RelicDef def)
	{
		var res = new RelicResource
		{
			RelicId = def.Id,
			Title = def.Title,
			Description = def.Description,
			CategoryTag = def.Tag,
			Rarity = def.Rarity,
			AccentColor = def.Color,
			InstantVitalityHeal = def.InstantHeal
		};

		var source = new StringName($"relic_{def.Id}");
		for (int i = 0; i < def.Mods.Length; i++)
		{
			(StatType stat, ModifierOperation op, float val) = def.Mods[i];
			res.Modifiers.Add(new StatModifier(stat, op, val, source));
		}

		return res;
	}
}
