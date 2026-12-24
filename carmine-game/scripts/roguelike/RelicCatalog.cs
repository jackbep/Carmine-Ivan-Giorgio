using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Components;
using CarmineGame.Resources;
using Godot;

namespace CarmineGame.Roguelike;

public readonly record struct RelicSummary(
	string Id,
	string Title,
	string Description,
	string CategoryTag,
	RelicRarity Rarity,
	Color AccentColor);

public readonly record struct SynergySummary(
	string Id,
	string Title,
	string RelicA,
	string RelicB,
	string BonusDescription);

/// <summary>
/// Master catalog of 33 stackable roguelike relics and 5 Duo Synergies
/// spanning stats, weapon mods, dodge/dash synergies, and high-risk Void Pacts.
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

	private sealed record SynergyDef(
		string Id,
		string Title,
		string RelicA,
		string RelicB,
		string Description,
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

		new("cryo_rounds", "Proiettili Criogenici", "I colpi rallentano i nemici del 45% per 2.2s", "ARMA", RelicRarity.Common, ColCommon, 0f,
			(StatType.CryoDuration, ModifierOperation.FlatAdd, 2.2f)),

		new("chrono_magnet", "Singolarita' Magnetica", "+12% Danno e +45% probabilita' Frammenti bonus", "ECONOMIA", RelicRarity.Common, ColCommon, 0f,
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.12f)),

		new("temporal_capacitor", "Condensatore Crono", "-22% Ricarica Onda Crono [F] e +10 Vitalita' Max", "ABILITA'", RelicRarity.Common, ColCommon, 10f,
			(StatType.AbilityCooldownScale, ModifierOperation.PercentAdd, -0.22f),
			(StatType.MaxVitality, ModifierOperation.FlatAdd, 10f)),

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

		new("aftershock_slam", "Onda Sismica", "Atterrare da una discesa rapida scatena un'onda d'urto", "SINERGIA", RelicRarity.Rare, ColRare, 0f),

		new("dash_reload", "Scatto Raffica", "Ogni Dash lancia dardi a ricerca verso i nemici", "SINERGIA", RelicRarity.Rare, ColRare, 0f),

		new("orbital_satellites", "Satelliti Orbitali", "Sfere orbitanti intercettano i proiettili nemici", "DIFESA", RelicRarity.Rare, ColRare, 0f),

		new("momentum_capacitor", "Dinamo Cinetica", "L'alta velocita' aumenta i danni fino a +45%", "SINERGIA", RelicRarity.Rare, ColRare, 0f),

		new("executioner_edge", "Lama del Carnefice", "+45% Danno sui nemici feriti e +1 Frammento per kill", "ARMA", RelicRarity.Rare, ColRare, 0f),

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

		new("void_echo_charm", "Amuleto dell'Eco", "+28% probabilita' di sparare un colpo Eco extra", "ARMA+", RelicRarity.Epic, ColEpic, 0f,
			(StatType.EchoShotChance, ModifierOperation.FlatAdd, 0.28f)),

		new("phoenix_hourglass", "Clessidra della Fenice", "1 volta per run, evita la morte tornando al 50% Vitalita'", "LEGGENDA", RelicRarity.Epic, ColEpic, 0f),

		// ---- CURSED (PATTI DEL VUOTO) ----
		new("blood_pact", "Patto di Sangue", "+75% Danno e +25% Rateo, ma +28% decadimento", "PATTO", RelicRarity.Cursed, ColCursed, 0f,
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.75f),
			(StatType.FireRate, ModifierOperation.PercentAdd, 0.25f),
			(StatType.VitalityDecayRate, ModifierOperation.PercentAdd, 0.28f)),

		new("glass_cannon", "Vetro Fragile", "+90% Danno e +1 Dash, ma -25 Vitalita' Max", "PATTO", RelicRarity.Cursed, ColCursed, 0f,
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.90f),
			(StatType.ExtraDashCharges, ModifierOperation.FlatAdd, 1f),
			(StatType.MaxVitality, ModifierOperation.FlatAdd, -25f)),

		new("glass_hyperdrive", "Iperguida Instabile", "+42% Rateo e +20% Velocita', ma +25% Danno subito", "PATTO", RelicRarity.Cursed, ColCursed, 0f,
			(StatType.FireRate, ModifierOperation.PercentAdd, 0.42f),
			(StatType.MoveSpeed, ModifierOperation.PercentAdd, 0.20f),
			(StatType.DamageTakenMultiplier, ModifierOperation.FlatAdd, 0.25f))
	};

	private static readonly SynergyDef[] AllSynergies =
	{
		new("tempesta_plasma", "Tempesta al Plasma", "prism_scatter", "voltaic_arc",
			"+2 Catene Fulmine extra & +15% Rateo di fuoco",
			(StatType.ChainLightningCount, ModifierOperation.FlatAdd, 2f),
			(StatType.FireRate, ModifierOperation.PercentAdd, 0.15f)),

		new("zero_assoluto", "Zero Assoluto", "unstable_warhead", "cryo_rounds",
			"+32 px Raggio Esplosione & +1.5s Durata Gelo",
			(StatType.ExplosionRadius, ModifierOperation.FlatAdd, 32f),
			(StatType.CryoDuration, ModifierOperation.FlatAdd, 1.5f)),

		new("fantasma_crono", "Fantasma Temporale", "temporal_parry", "dash_reload",
			"-25% Ricarica Dash & +15% Probabilita' Critico",
			(StatType.DashCooldown, ModifierOperation.PercentAdd, -0.25f),
			(StatType.CritChance, ModifierOperation.FlatAdd, 0.15f)),

		new("mietitore_vuoto", "Mietitore del Vuoto", "void_hunger", "executioner_edge",
			"+25% Danno Proiettili & +10% Probabilita' Critico",
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.25f),
			(StatType.CritChance, ModifierOperation.FlatAdd, 0.10f)),

		new("bastione_orbitale", "Bastione Orbitale", "kinetic_shield", "orbital_satellites",
			"-18% Danno subito & +20 Vitalita' Massima",
			(StatType.DamageTakenMultiplier, ModifierOperation.FlatAdd, -0.18f),
			(StatType.MaxVitality, ModifierOperation.FlatAdd, 20f))
	};

	public static int TotalRelicCount => AllRelics.Length;

	public static void GetAllSummaries(List<RelicSummary> output)
	{
		output.Clear();
		for (int i = 0; i < AllRelics.Length; i++)
		{
			RelicDef d = AllRelics[i];
			output.Add(new RelicSummary(d.Id, d.Title, d.Description, d.Tag, d.Rarity, d.Color));
		}
	}

	public static void GetAllSynergies(List<SynergySummary> output)
	{
		output.Clear();
		for (int i = 0; i < AllSynergies.Length; i++)
		{
			SynergyDef s = AllSynergies[i];
			output.Add(new SynergySummary(s.Id, s.Title, s.RelicA, s.RelicB, s.Description));
		}
	}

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
			// Phoenix Hourglass should only appear if not already owned
			if (AllRelics[i].Id == "phoenix_hourglass" && RunManager.Instance?.HasRelic("phoenix_hourglass") == true)
			{
				continue;
			}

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
		EvaluateSynergies(stats);
		SoundManager.Instance?.PlayRelicPickup();
	}

	private static void EvaluateSynergies(StatSheet? stats)
	{
		if (RunManager.Instance is null)
		{
			return;
		}

		for (int i = 0; i < AllSynergies.Length; i++)
		{
			SynergyDef syn = AllSynergies[i];
			if (RunManager.Instance.HasRelic(syn.RelicA)
				&& RunManager.Instance.HasRelic(syn.RelicB)
				&& RunManager.Instance.RegisterSynergy(syn.Id, syn.Title))
			{
				if (stats is not null && GodotObject.IsInstanceValid(stats))
				{
					var src = new StringName($"synergy_{syn.Id}");
					for (int m = 0; m < syn.Mods.Length; m++)
					{
						(StatType stat, ModifierOperation op, float val) = syn.Mods[m];
						stats.AddModifier(new StatModifier(stat, op, val, src));
					}
				}
			}
		}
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
