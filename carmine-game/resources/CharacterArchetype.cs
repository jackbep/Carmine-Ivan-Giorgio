using System;
using CarmineGame.Resources;
using Godot;

namespace CarmineGame.Resources;

public enum CharacterId
{
	Vector,
	Spectre,
	Colossus,
	Chronicler,
	Kronos
}

/// <summary>
/// Data-driven playable character archetype defining base stats, passive perks,
/// visual silhouette accents, and starting prosthetics.
/// </summary>
[GlobalClass]
public partial class CharacterArchetype : Resource
{
	[Export] public CharacterId Id { get; set; } = CharacterId.Vector;
	[Export] public string DisplayName { get; set; } = "VETTORE";
	[Export] public string RoleTag { get; set; } = "BILANCIATO";
	[Export] public string Description { get; set; } = string.Empty;
	[Export] public string PassiveDescription { get; set; } = string.Empty;
	[Export] public Color AccentColor { get; set; } = new("#38f2ff");
	[Export] public Color SecondaryColor { get; set; } = new("#eef2ff");
	[Export] public int UnlockCostCores { get; set; }

	[ExportGroup("Base Parameters")]
	[Export] public float MaxVitality { get; set; } = 100.0f;
	[Export] public float VitalityDecayRate { get; set; } = 1.0f;
	[Export] public float VitalityGainKill { get; set; } = 12.0f;
	[Export] public float VitalityGainDodge { get; set; } = 18.0f;
	[Export] public float MoveSpeedScale { get; set; } = 1.0f;
	[Export] public int BaseDashCharges { get; set; } = 3;
	[Export] public float DashCooldownScale { get; set; } = 1.0f;
	[Export] public float DamageTakenMultiplier { get; set; } = 1.0f;
	[Export] public float DamageScale { get; set; } = 1.0f;
	[Export] public float FireRateScale { get; set; } = 1.0f;

	[ExportGroup("Archetype Perks")]
	[Export] public float SlideBonusMultiplier { get; set; } = 1.0f;
	[Export] public float ExtraDodgeGraceSeconds { get; set; }
	[Export] public float SeismicLandingDamage { get; set; }
	[Export] public float SeismicLandingRadius { get; set; }
	[Export] public float StyleScalingPerRank { get; set; }
	[Export] public float CurrencyMultiplier { get; set; } = 1.0f;
	[Export] public bool HasTimeDilationAbility { get; set; }

	[Export] public Godot.Collections.Array<string> StartingProsthetics { get; set; } = new();

	private static readonly CharacterArchetype[] Catalog = CreateCatalog();

	public static CharacterArchetype[] GetAll() => Catalog;

	public static CharacterArchetype Get(CharacterId id)
	{
		for (int i = 0; i < Catalog.Length; i++)
		{
			if (Catalog[i].Id == id)
			{
				return Catalog[i];
			}
		}

		return Catalog[0];
	}

	private static CharacterArchetype[] CreateCatalog()
	{
		return new[]
		{
			new CharacterArchetype
			{
				Id = CharacterId.Vector,
				DisplayName = "VETTORE",
				RoleTag = "BILANCIATO • SBLOCCATO",
				Description = "Unità d'assalto standard calibrata per fluidità tra combattimento e parkour.",
				PassiveDescription = "Scivolata potenziata (+18% slancio, +1s extra sotto i gate). Protesi iniziale: Braccio Impulsi.",
				AccentColor = new Color("#38f2ff"),
				SecondaryColor = new Color("#e2f6ff"),
				UnlockCostCores = 0,
				MaxVitality = 100.0f,
				VitalityDecayRate = 1.0f,
				VitalityGainKill = 4.0f,
				VitalityGainDodge = 14.0f,
				MoveSpeedScale = 1.0f,
				BaseDashCharges = 3,
				DashCooldownScale = 1.0f,
				DamageTakenMultiplier = 1.0f,
				DamageScale = 1.0f,
				FireRateScale = 1.0f,
				SlideBonusMultiplier = 1.18f,
				CurrencyMultiplier = 1.0f,
				StartingProsthetics = new Godot.Collections.Array<string> { "pulse_arm" }
			},
			new CharacterArchetype
			{
				Id = CharacterId.Spectre,
				DisplayName = "SPETTRO",
				RoleTag = "AGILITÀ / ALTO RISCHIO • SBLOCCATO",
				Description = "Telaio ultraleggero ad alta reattività: meno tempo vitale massimo ma letale negli schivati.",
				PassiveDescription = "+18% Velocità, +1 Carica Dash (-25% CD), 80% Vitalità Max, +50% cura su Schivata Perfetta. Protesi: Lama Fendente.",
				AccentColor = new Color("#4ef29b"),
				SecondaryColor = new Color("#d8fff0"),
				UnlockCostCores = 0,
				MaxVitality = 80.0f,
				VitalityDecayRate = 1.0f,
				VitalityGainKill = 4.0f,
				VitalityGainDodge = 22.0f,
				MoveSpeedScale = 1.18f,
				BaseDashCharges = 4,
				DashCooldownScale = 0.75f,
				DamageTakenMultiplier = 1.05f,
				DamageScale = 1.08f,
				FireRateScale = 1.10f,
				ExtraDodgeGraceSeconds = 0.08f,
				CurrencyMultiplier = 1.0f,
				StartingProsthetics = new Godot.Collections.Array<string> { "slash_blade" }
			},
			new CharacterArchetype
			{
				Id = CharacterId.Colossus,
				DisplayName = "COLOSSO",
				RoleTag = "FUOCO PESANTE • SBLOCCATO",
				Description = "Corazza pesante ad alta riserva temporale e impatto sismico in atterraggio.",
				PassiveDescription = "130% Vitalità Max, -22% Danni subiti, -12% Velocità. Atterrare da un salto alto scatena un'onda d'urto. Protesi: Cannone a Scaglie.",
				AccentColor = new Color("#ff8c38"),
				SecondaryColor = new Color("#ffe4cc"),
				UnlockCostCores = 0,
				MaxVitality = 130.0f,
				VitalityDecayRate = 1.0f,
				VitalityGainKill = 7.0f,
				VitalityGainDodge = 13.0f,
				MoveSpeedScale = 0.88f,
				BaseDashCharges = 3,
				DashCooldownScale = 1.10f,
				DamageTakenMultiplier = 0.78f,
				DamageScale = 1.15f,
				FireRateScale = 0.94f,
				SeismicLandingDamage = 28.0f,
				SeismicLandingRadius = 150.0f,
				CurrencyMultiplier = 1.0f,
				StartingProsthetics = new Godot.Collections.Array<string> { "scatter_cannon" }
			},
			new CharacterArchetype
			{
				Id = CharacterId.Chronicler,
				DisplayName = "CRONISTA",
				RoleTag = "TECNICO • SBLOCCABILE (NUCLEI)",
				Description = "Operatore sincronizzato con il flusso temporale: scala con lo Style Rank e raccoglie più valuta.",
				PassiveDescription = "+8% Danno & Rateo per ogni Style Rank oltre D, +30% Scarti & Nuclei, +0.15/s drain. Protesi: Lanciaraggi Laser + Micro-Torretta.",
				AccentColor = new Color("#b88cff"),
				SecondaryColor = new Color("#f0e6ff"),
				UnlockCostCores = 25,
				MaxVitality = 95.0f,
				VitalityDecayRate = 1.15f,
				VitalityGainKill = 4.0f,
				VitalityGainDodge = 16.0f,
				MoveSpeedScale = 1.04f,
				BaseDashCharges = 3,
				DashCooldownScale = 0.95f,
				DamageTakenMultiplier = 1.0f,
				DamageScale = 0.95f,
				FireRateScale = 1.0f,
				StyleScalingPerRank = 0.08f,
				CurrencyMultiplier = 1.30f,
				StartingProsthetics = new Godot.Collections.Array<string> { "prism_laser", "auto_turret" }
			},
			new CharacterArchetype
			{
				Id = CharacterId.Kronos,
				DisplayName = "KRONOS",
				RoleTag = "CONTROLLO TEMPORALE • SBLOCCATO",
				Description = "Manipolatore della stasi: rallenta nemici, proiettili e trappole mantenendo piena agilità.",
				PassiveDescription = "Abilità [CLICK DX / C]: Dilatazione Temporale (3.0s, 0.32x mondo, -4% Vit, +25% Crit in stasi). Protesi: Perforatore Rail.",
				AccentColor = new Color("#7cf7ff"),
				SecondaryColor = new Color("#e6fcff"),
				UnlockCostCores = 0,
				MaxVitality = 95.0f,
				VitalityDecayRate = 1.0f,
				VitalityGainKill = 4.0f,
				VitalityGainDodge = 16.0f,
				MoveSpeedScale = 1.05f,
				BaseDashCharges = 3,
				DashCooldownScale = 0.92f,
				DamageTakenMultiplier = 1.0f,
				DamageScale = 1.02f,
				FireRateScale = 1.05f,
				HasTimeDilationAbility = true,
				CurrencyMultiplier = 1.0f,
				StartingProsthetics = new Godot.Collections.Array<string> { "rail_piercer" }
			}
		};
	}
}
