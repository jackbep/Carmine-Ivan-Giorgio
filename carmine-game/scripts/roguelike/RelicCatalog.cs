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
		ItemTag Tags,
		params (StatType Stat, ModifierOperation Op, float Value)[] Mods);

	private sealed record SynergyDef(
		string Id,
		string Title,
		string RelicA,
		string RelicB,
		string Description,
		bool IsTagSynergy,
		params (StatType Stat, ModifierOperation Op, float Value)[] Mods);

	private static readonly Color ColCommon = new("#38f2ff");
	private static readonly Color ColRare = new("#4ef29b");
	private static readonly Color ColEpic = new("#ffbe3b");
	private static readonly Color ColCursed = new("#ff3b5c");

	private static readonly RelicDef[] AllRelics =
	{
		// ---- COMMON ----
		new("broken_chrono", "Cronometro Infranto", "-18% decadimento vitale nel tempo", "CHRONO", RelicRarity.Common, ColCommon, 6f, ItemTag.Chrono,
			(StatType.VitalityDecayRate, ModifierOperation.PercentAdd, -0.18f)),

		new("quantum_battery", "Batteria Quantica", "+25 Vitalità Massima e cura +25s", "CHRONO", RelicRarity.Common, ColCommon, 25f, ItemTag.Chrono,
			(StatType.MaxVitality, ModifierOperation.FlatAdd, 25f)),

		new("plasma_boots", "Stivali al Plasma", "+16% Velocità di movimento", "MOBILITY", RelicRarity.Common, ColCommon, 0f, ItemTag.Mobility,
			(StatType.MoveSpeed, ModifierOperation.PercentAdd, 0.16f)),

		new("hyper_trigger", "Grilletto Iperattivo", "+28% Rateo di fuoco", "KINETIC", RelicRarity.Common, ColCommon, 0f, ItemTag.Kinetic,
			(StatType.FireRate, ModifierOperation.PercentAdd, 0.28f)),

		new("heavy_caliber", "Calibro Pesante", "+32% Danno e +15% Velocità proiettile", "KINETIC", RelicRarity.Common, ColCommon, 0f, ItemTag.Kinetic,
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.32f),
			(StatType.BulletSpeed, ModifierOperation.PercentAdd, 0.15f)),

		new("temporal_siphon", "Sifone Temporale", "+6s Vitalità per ogni nemico ucciso", "VAMPIRIC", RelicRarity.Common, ColCommon, 0f, ItemTag.Vampiric | ItemTag.Chrono,
			(StatType.VitalityGainKill, ModifierOperation.FlatAdd, 6f)),

		new("ghost_reflex", "Riflessi Fantasma", "+10s extra su Schivata Perfetta", "MOBILITY", RelicRarity.Common, ColCommon, 0f, ItemTag.Mobility,
			(StatType.VitalityGainDodge, ModifierOperation.FlatAdd, 10f)),

		new("cryo_rounds", "Proiettili Criogenici", "I colpi rallentano i nemici del 45% per 2.2s", "KINETIC", RelicRarity.Common, ColCommon, 0f, ItemTag.Kinetic,
			(StatType.CryoDuration, ModifierOperation.FlatAdd, 2.2f)),

		new("chrono_magnet", "Singolarità Magnetica", "+12% Danno e +45% probabilità Scarti bonus", "VOID", RelicRarity.Common, ColCommon, 0f, ItemTag.Void,
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.12f)),

		new("temporal_capacitor", "Condensatore Crono", "-22% Ricarica Onda Crono [F] e +10 Vitalità Max", "CHRONO", RelicRarity.Common, ColCommon, 10f, ItemTag.Chrono,
			(StatType.AbilityCooldownScale, ModifierOperation.PercentAdd, -0.22f),
			(StatType.MaxVitality, ModifierOperation.FlatAdd, 10f)),

		new("thermal_coil", "Bobina Termica", "+18% Danno e +15% Probabilità Critico", "THERMAL", RelicRarity.Common, ColCommon, 0f, ItemTag.Thermal,
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.18f),
			(StatType.CritChance, ModifierOperation.FlatAdd, 0.15f)),

		// ---- RARE ----
		new("phase_capacitor", "Condensatore di Fase", "+1 Carica Dash e -20% ricarica Dash", "MOBILITY", RelicRarity.Rare, ColRare, 0f, ItemTag.Mobility,
			(StatType.ExtraDashCharges, ModifierOperation.FlatAdd, 1f),
			(StatType.DashCooldown, ModifierOperation.PercentAdd, -0.20f)),

		new("aero_thrusters", "Propulsori Aerei", "+1 Salto extra a mezz'aria", "MOBILITY", RelicRarity.Rare, ColRare, 0f, ItemTag.Mobility,
			(StatType.ExtraJumps, ModifierOperation.FlatAdd, 1f)),

		new("ricochet_core", "Nucleo Rimbalzante", "I proiettili rimbalzano +1 volta sui muri", "KINETIC", RelicRarity.Rare, ColRare, 0f, ItemTag.Kinetic,
			(StatType.ProjectileBounce, ModifierOperation.FlatAdd, 1f),
			(StatType.BulletSpeed, ModifierOperation.PercentAdd, 0.12f)),

		new("piercing_charge", "Carica Perforante", "I colpi trapassano +2 nemici", "KINETIC", RelicRarity.Rare, ColRare, 0f, ItemTag.Kinetic,
			(StatType.ProjectilePierce, ModifierOperation.FlatAdd, 2f)),

		new("lethal_crit", "Critico Letale", "+22% Probabilità Critico e +0.45x Danno Crit", "KINETIC", RelicRarity.Rare, ColRare, 0f, ItemTag.Kinetic,
			(StatType.CritChance, ModifierOperation.FlatAdd, 0.22f),
			(StatType.CritDamage, ModifierOperation.FlatAdd, 0.45f)),

		new("kinetic_shield", "Scudo Cinetico", "Blocca 1 colpo ogni 10s salvando il No-Hit", "KINETIC", RelicRarity.Rare, ColRare, 10f, ItemTag.Kinetic),

		new("explosive_step", "Passo Esplosivo", "Il Dash genera un'onda d'urto attorno a te", "THERMAL", RelicRarity.Rare, ColRare, 0f, ItemTag.Thermal | ItemTag.Mobility),

		new("vampiric_hourglass", "Clessidra Vampirica", "Ogni 4 colpi a segno cura +1.6s Vitalità", "VAMPIRIC", RelicRarity.Rare, ColRare, 8f, ItemTag.Vampiric),

		new("aftershock_slam", "Onda Sismica", "Atterrare da una discesa rapida scatena un'onda d'urto", "KINETIC", RelicRarity.Rare, ColRare, 0f, ItemTag.Kinetic | ItemTag.Mobility),

		new("dash_reload", "Scatto Raffica", "Ogni Dash lancia dardi a ricerca verso i nemici", "MOBILITY", RelicRarity.Rare, ColRare, 0f, ItemTag.Mobility | ItemTag.Kinetic),

		new("orbital_satellites", "Satelliti Orbitali", "Sfere orbitanti intercettano i proiettili nemici", "CHRONO", RelicRarity.Rare, ColRare, 0f, ItemTag.Chrono),

		new("momentum_capacitor", "Dinamo Cinetica", "L'alta velocità aumenta i danni fino a +45%", "MOBILITY", RelicRarity.Rare, ColRare, 0f, ItemTag.Mobility | ItemTag.Kinetic),

		new("executioner_edge", "Lama del Carnefice", "+45% Danno sui nemici feriti e +1 Scarto per kill", "VAMPIRIC", RelicRarity.Rare, ColRare, 0f, ItemTag.Vampiric),

		// ---- EPIC ----
		new("prism_scatter", "Prisma Divergente", "+2 Proiettili simultanei a ventaglio", "THERMAL", RelicRarity.Epic, ColEpic, 0f, ItemTag.Thermal,
			(StatType.ProjectileCount, ModifierOperation.FlatAdd, 2f),
			(StatType.BulletDamage, ModifierOperation.PercentAdd, -0.10f)),

		new("unstable_warhead", "Testata Instabile", "I colpi esplodono ad area (raggio 68 px)", "THERMAL", RelicRarity.Epic, ColEpic, 0f, ItemTag.Thermal,
			(StatType.ExplosionRadius, ModifierOperation.FlatAdd, 68f),
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.18f)),

		new("voltaic_arc", "Arco Voltaico", "I colpi rimbalzano come fulmini su +2 nemici", "THERMAL", RelicRarity.Epic, ColEpic, 0f, ItemTag.Thermal,
			(StatType.ChainLightningCount, ModifierOperation.FlatAdd, 2f),
			(StatType.FireRate, ModifierOperation.PercentAdd, 0.15f)),

		new("temporal_parry", "Parata Temporale", "Schivata Perfetta lancia 4 dardi a ricerca e +1 Dash", "CHRONO", RelicRarity.Epic, ColEpic, 0f, ItemTag.Chrono | ItemTag.Mobility,
			(StatType.VitalityGainDodge, ModifierOperation.FlatAdd, 8f)),

		new("void_hunger", "Fame del Vuoto", "La Combo moltiplica i danni (fino a +60%)", "VOID", RelicRarity.Epic, ColEpic, 0f, ItemTag.Void,
			(StatType.CritChance, ModifierOperation.FlatAdd, 0.10f)),

		new("void_echo_charm", "Amuleto dell'Eco", "+28% probabilità di sparare un colpo Eco extra", "VOID", RelicRarity.Epic, ColEpic, 0f, ItemTag.Void,
			(StatType.EchoShotChance, ModifierOperation.FlatAdd, 0.28f)),

		new("phoenix_hourglass", "Clessidra della Fenice", "1 volta per run, evita la morte tornando al 50% Vitalità", "CHRONO", RelicRarity.Epic, ColEpic, 0f, ItemTag.Chrono | ItemTag.Vampiric),

		// ---- CORRUPTED (PATTI DEL VUOTO) ----
		new("executioner_pact", "Patto del Carnefice", "+50% Danno, ma +0.35%/s decadimento vitale", "CORROTTO", RelicRarity.Cursed, ColCursed, 0f, ItemTag.Void | ItemTag.Vampiric,
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.50f),
			(StatType.VitalityDecayRate, ModifierOperation.FlatAdd, 0.35f)),

		new("overclocked_core", "Nucleo Sovraccarico", "+40% Cadenza di fuoco, ma -20 Vitalità Massima", "CORROTTO", RelicRarity.Cursed, ColCursed, 0f, ItemTag.Thermal | ItemTag.Chrono,
			(StatType.FireRate, ModifierOperation.PercentAdd, 0.40f),
			(StatType.MaxVitality, ModifierOperation.FlatAdd, -20f)),

		new("blood_pact", "Patto di Sangue", "+75% Danno e +25% Rateo, ma +28% decadimento", "CORROTTO", RelicRarity.Cursed, ColCursed, 0f, ItemTag.Vampiric | ItemTag.Void,
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.75f),
			(StatType.FireRate, ModifierOperation.PercentAdd, 0.25f),
			(StatType.VitalityDecayRate, ModifierOperation.PercentAdd, 0.28f)),

		new("glass_cannon", "Vetro Fragile", "+90% Danno e +1 Dash, ma -25 Vitalità Max", "CORROTTO", RelicRarity.Cursed, ColCursed, 0f, ItemTag.Kinetic | ItemTag.Void,
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.90f),
			(StatType.ExtraDashCharges, ModifierOperation.FlatAdd, 1f),
			(StatType.MaxVitality, ModifierOperation.FlatAdd, -25f)),

		new("glass_hyperdrive", "Iperguida Instabile", "+42% Rateo e +20% Velocità, ma +25% Danno subito", "CORROTTO", RelicRarity.Cursed, ColCursed, 0f, ItemTag.Mobility | ItemTag.Void,
			(StatType.FireRate, ModifierOperation.PercentAdd, 0.42f),
			(StatType.MoveSpeed, ModifierOperation.PercentAdd, 0.20f),
			(StatType.DamageTakenMultiplier, ModifierOperation.FlatAdd, 0.25f))
	};

	private static readonly SynergyDef[] AllSynergies =
	{
		// ---- 6 TAG & BUILD SYNERGIES ----
		new("iper_scivolata", "Iper-Scivolata", "TAG: Mobility", "TAG: Kinetic",
			"Scivolare spara dardi perforanti in avanti (+10% Velocità)", true),

		new("paradosso_vitale", "Paradosso Vitale", "TAG: Chrono", "TAG: Vampiric",
			"Ogni uccisione rallenta il tempo globale per 0.3s (+3s per kill)", true),

		new("sovraccarico_termico", "Sovraccarico Termico", "TAG: Thermal", "TAG: Thermal",
			"I nemici uccisi esplodono incendiando i bersagli vicini (+48 px AoE)", true),

		new("vuoto_assoluto", "Vuoto Assoluto", "TAG: Void", "Oggetto Corrotto",
			"Schivata Perfetta scatena una nova del Vuoto devastante (+15% Danno)", true),

		new("doppio_impulso", "Doppio Impulso", "Protesi Braccio", "Protesi Spalla",
			"+20% Cadenza di fuoco e spari Eco alternati", true),

		new("gelo_inerzia", "Gelo d'Inerzia", "TAG: Kinetic", "TAG: Kinetic",
			"I colpi critici congelano/rallentano i bersagli (+1.2s durata cryo)", true),

		// ---- 5 DUO SYNERGIES ----
		new("tempesta_plasma", "Tempesta al Plasma", "prism_scatter", "voltaic_arc",
			"+2 Catene Fulmine extra & +15% Rateo di fuoco", false,
			(StatType.ChainLightningCount, ModifierOperation.FlatAdd, 2f),
			(StatType.FireRate, ModifierOperation.PercentAdd, 0.15f)),

		new("zero_assoluto", "Zero Assoluto", "unstable_warhead", "cryo_rounds",
			"+32 px Raggio Esplosione & +1.5s Durata Gelo", false,
			(StatType.ExplosionRadius, ModifierOperation.FlatAdd, 32f),
			(StatType.CryoDuration, ModifierOperation.FlatAdd, 1.5f)),

		new("fantasma_crono", "Fantasma Temporale", "temporal_parry", "dash_reload",
			"-25% Ricarica Dash & +15% Probabilità Critico", false,
			(StatType.DashCooldown, ModifierOperation.PercentAdd, -0.25f),
			(StatType.CritChance, ModifierOperation.FlatAdd, 0.15f)),

		new("mietitore_vuoto", "Mietitore del Vuoto", "void_hunger", "executioner_edge",
			"+25% Danno Proiettili & +10% Probabilità Critico", false,
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.25f),
			(StatType.CritChance, ModifierOperation.FlatAdd, 0.10f)),

		new("bastione_orbitale", "Bastione Orbitale", "kinetic_shield", "orbital_satellites",
			"-18% Danno subito & +20 Vitalità Massima", false,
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
		if (stats?.GetParent() is CharacterBody2d player && relic is ItemData itemData)
		{
			player.Inventory?.RegisterItem(itemData);
		}
		EvaluateSynergies(stats);
		SoundManager.Instance?.PlayRelicPickup();
	}

	public static void RollProstheticChoices(int count, List<ProstheticData> output)
	{
		output.Clear();
		var all = new List<ProstheticData>();
		ProstheticCatalog.GetAll(all);
		var pool = new List<ProstheticData>();
		for (int i = 0; i < all.Count; i++)
		{
			ProstheticData p = all[i];
			if (p.UnlockCostCores > 0 && SaveManager.Instance is not null && !SaveManager.Instance.IsProstheticUnlocked(p.ProstheticId))
			{
				continue;
			}
			pool.Add(p);
		}

		RandomNumberGenerator? rng = RunManager.Instance?.LootRng;
		for (int c = 0; c < count && pool.Count > 0; c++)
		{
			int idx = rng is not null ? rng.RandiRange(0, pool.Count - 1) : GD.RandRange(0, pool.Count - 1);
			output.Add(pool[idx]);
			pool.RemoveAt(idx);
		}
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
			if (syn.IsTagSynergy)
			{
				continue;
			}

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

	private static ItemData BuildResource(RelicDef def)
	{
		var res = new ItemData
		{
			RelicId = def.Id,
			Title = def.Title,
			Description = def.Description,
			CategoryTag = def.Tag,
			Rarity = def.Rarity,
			AccentColor = def.Color,
			InstantVitalityHeal = def.InstantHeal,
			Tags = def.Tags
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
