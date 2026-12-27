using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using Godot;

namespace CarmineGame.Resources;

public enum ProstheticSlot
{
	Arm,
	Shoulder,
	Back,
	Head
}

public enum ProstheticAttackStyle
{
	PulseBolt,
	ScatterShot,
	MeleeSlash,
	LaserBeam,
	BouncingMortar,
	AutoTurret,
	ClusterMissile,
	KineticThruster,
	PhaseWings,
	PredictiveVisor,
	RailPiercer,
	NeedleBurst,
	PlasmaBomb,
	VoltaicArcBlade,
	TwinDrone,
	DorsalDischarge
}

/// <summary>
/// Data-driven prosthetic graft resource attached to one of the 4 anatomical sockets
/// on <c>PlayerVisualRig</c>, changing both visual silhouette and combat/movement mechanics.
/// </summary>
[GlobalClass]
public partial class ProstheticData : Resource
{
	[Export] public string ProstheticId { get; set; } = string.Empty;
	[Export] public string Title { get; set; } = string.Empty;
	[Export] public string Description { get; set; } = string.Empty;
	[Export] public ProstheticSlot Slot { get; set; } = ProstheticSlot.Arm;
	[Export] public ProstheticAttackStyle Style { get; set; } = ProstheticAttackStyle.PulseBolt;
	[Export] public Color AccentColor { get; set; } = new("#38f2ff");
	[Export] public bool IsRare { get; set; }
	[Export] public int UnlockCostCores { get; set; }
	[Export] public Godot.Collections.Array<StatModifier> Modifiers { get; set; } = new();
}

/// <summary>
/// Catalog of all 10 anatomical prosthetics distributed across Arm, Shoulder, Back, and Head.
/// </summary>
public static class ProstheticCatalog
{
	private sealed record ProstheticDef(
		string Id,
		string Title,
		string Description,
		ProstheticSlot Slot,
		ProstheticAttackStyle Style,
		Color Color,
		bool IsRare,
		int UnlockCostCores,
		params (StatType Stat, ModifierOperation Op, float Value)[] Mods);

	private static readonly ProstheticDef[] AllDefs =
	{
		// ---- ARM (Primary Weapon Grafts) ----
		new("pulse_arm", "Braccio Impulsi", "Emettitore rapido bilanciato ad alta precisione.",
			ProstheticSlot.Arm, ProstheticAttackStyle.PulseBolt, new Color("#38f2ff"), false, 0),

		new("scatter_cannon", "Cannone a Scaglie", "Ventaglio da 5 dardi cinetici con forte rinculo e spinta.",
			ProstheticSlot.Arm, ProstheticAttackStyle.ScatterShot, new Color("#ffbe3b"), false, 0),

		new("slash_blade", "Lama Fendente", "Arco energetico ravvicinato che devia i proiettili nemici.",
			ProstheticSlot.Arm, ProstheticAttackStyle.MeleeSlash, new Color("#4ef29b"), false, 0,
			(StatType.MoveSpeed, ModifierOperation.PercentAdd, 0.06f)),

		new("prism_laser", "Lanciaraggi Laser", "Fascio laser perforante ad altissima velocità e critico.",
			ProstheticSlot.Arm, ProstheticAttackStyle.LaserBeam, new Color("#b88cff"), true, 0,
			(StatType.CritChance, ModifierOperation.FlatAdd, 0.14f)),

		new("ricochet_mortar", "Mortaio Rimbalzante", "Lancia cariche al plasma che rimbalzano sulle piattaforme ed esplodono.",
			ProstheticSlot.Arm, ProstheticAttackStyle.BouncingMortar, new Color("#ff8c38"), true, 16,
			(StatType.ExplosionRadius, ModifierOperation.FlatAdd, 46f)),

		// ---- SHOULDER (Autonomous Support) ----
		new("auto_turret", "Micro-Torretta Auto", "Drone da spalla che mira e spara al nemico più vicino.",
			ProstheticSlot.Shoulder, ProstheticAttackStyle.AutoTurret, new Color("#38f2ff"), false, 0),

		new("cluster_launcher", "Lanciamissili a Grappolo", "Lancia periodicamente 3 micro-razzi a ricerca durante il fuoco.",
			ProstheticSlot.Shoulder, ProstheticAttackStyle.ClusterMissile, new Color("#ff5e7e"), true, 18,
			(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.08f)),

		// ---- BACK (Mobility / Dash) ----
		new("kinetic_thruster", "Propulsore Cinetico", "Il Dash rilascia una scia esplosiva dietro di te (+10% velocità).",
			ProstheticSlot.Back, ProstheticAttackStyle.KineticThruster, new Color("#ff8c38"), false, 0,
			(StatType.MoveSpeed, ModifierOperation.PercentAdd, 0.10f),
			(StatType.DashCooldown, ModifierOperation.PercentAdd, -0.10f)),

		new("phase_wings", "Ali di Fase", "+1 Salto extra e planata controllata tenendo premuto Salto in caduta.",
			ProstheticSlot.Back, ProstheticAttackStyle.PhaseWings, new Color("#64dfdf"), true, 15,
			(StatType.ExtraJumps, ModifierOperation.FlatAdd, 1f)),

		// ---- HEAD (Tactical / Perception) ----
		new("predictive_visor", "Visore Predittivo", "Aggancio critico (+18% Crit) e rivela muri crepati e stanze segrete.",
			ProstheticSlot.Head, ProstheticAttackStyle.PredictiveVisor, new Color("#ffe066"), true, 14,
			(StatType.CritChance, ModifierOperation.FlatAdd, 0.18f),
			(StatType.CritDamage, ModifierOperation.FlatAdd, 0.35f)),

		// ---- NEW GRAFTS (6) ----
		new("rail_piercer", "Perforatore Rail", "Colpo ipersonico che attraversa fino a 5 nemici in linea.",
			ProstheticSlot.Arm, ProstheticAttackStyle.RailPiercer, new Color("#7cf7ff"), true, 0,
			(StatType.ProjectilePierce, ModifierOperation.FlatAdd, 5f),
			(StatType.BulletSpeed, ModifierOperation.PercentAdd, 0.45f)),

		new("needle_burst", "Lancia-Aghi a Raffica", "Raffica stretta da 3 aghi rapidi con rinculo minimo.",
			ProstheticSlot.Arm, ProstheticAttackStyle.NeedleBurst, new Color("#a8f9ff"), false, 0,
			(StatType.FireRate, ModifierOperation.PercentAdd, 0.22f)),

		new("plasma_bomber", "Bomba al Plasma", "Lancia cariche al plasma ad arco che rimbalzano ed esplodono ad area.",
			ProstheticSlot.Arm, ProstheticAttackStyle.PlasmaBomb, new Color("#ff5cf4"), true, 0,
			(StatType.ExplosionRadius, ModifierOperation.FlatAdd, 72f)),

		new("voltaic_arc_blade", "Arco Voltaico Doppia Lama", "Fendente ampio che devia i proiettili e scatena fulmini a catena.",
			ProstheticSlot.Arm, ProstheticAttackStyle.VoltaicArcBlade, new Color("#4ef29b"), true, 0,
			(StatType.ChainLightningCount, ModifierOperation.FlatAdd, 2f)),

		new("twin_micro_drone", "Micro-Drone Doppio", "Coppia di droni da spalla che sparano raffiche alternate al nemico vicino.",
			ProstheticSlot.Shoulder, ProstheticAttackStyle.TwinDrone, new Color("#64dfdf"), true, 0),

		new("dorsal_discharge", "Scarica Dorsale", "Rilascia 5 schegge cinetiche radiali durante Dash o Scivolata.",
			ProstheticSlot.Back, ProstheticAttackStyle.DorsalDischarge, new Color("#ffbe3b"), false, 0,
			(StatType.MoveSpeed, ModifierOperation.PercentAdd, 0.06f))
	};

	public static int TotalCount => AllDefs.Length;

	public static ProstheticData? GetById(string id)
	{
		for (int i = 0; i < AllDefs.Length; i++)
		{
			if (AllDefs[i].Id == id)
			{
				return Build(AllDefs[i]);
			}
		}

		return null;
	}

	public static void GetAll(List<ProstheticData> output)
	{
		output.Clear();
		for (int i = 0; i < AllDefs.Length; i++)
		{
			output.Add(Build(AllDefs[i]));
		}
	}

	public static bool IsOffensive(ProstheticData data) =>
		data.Slot is ProstheticSlot.Arm or ProstheticSlot.Shoulder;

	public static string GetSlotLabel(ProstheticSlot slot) => slot switch
	{
		ProstheticSlot.Arm => "BRACCIO",
		ProstheticSlot.Shoulder => "SPALLA",
		ProstheticSlot.Back => "SCHIENA",
		ProstheticSlot.Head => "TESTA",
		_ => "PROTESI"
	};

	private static ProstheticData Build(ProstheticDef def)
	{
		var res = new ProstheticData
		{
			ProstheticId = def.Id,
			Title = def.Title,
			Description = def.Description,
			Slot = def.Slot,
			Style = def.Style,
			AccentColor = def.Color,
			IsRare = def.IsRare,
			UnlockCostCores = def.UnlockCostCores
		};

		var src = new StringName($"prosthetic_{def.Id}");
		for (int i = 0; i < def.Mods.Length; i++)
		{
			(StatType s, ModifierOperation op, float v) = def.Mods[i];
			res.Modifiers.Add(new StatModifier(s, op, v, src));
		}

		return res;
	}
}
