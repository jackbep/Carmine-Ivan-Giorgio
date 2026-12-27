using System;
using CarmineGame.Autoload;
using CarmineGame.Levels;

namespace CarmineGame.Enemies;

public enum EncounterTheme
{
	Balanced,
	SniperNest,
	SwarmRush,
	HeavyArtillery,
	DroneCloud
}

public readonly record struct EnemySpawnEntry(
	EnemyArchetype Archetype,
	float Weight,
	int MinLevel,
	bool IsAerial);

/// <summary>
/// Weighted enemy pool scaled by Sector, Biome/Mode, Encounter Theme, Level Progression, and Difficulty.
/// </summary>
public static class EnemyPool
{
	private static readonly EnemySpawnEntry[] Entries =
	{
		new(EnemyArchetype.PatrolShooter, 2.2f, 1, false),
		new(EnemyArchetype.HoverFlier, 2.0f, 1, true),
		new(EnemyArchetype.Rusher, 1.8f, 1, false),
		new(EnemyArchetype.JumperHunter, 1.6f, 1, false),
		new(EnemyArchetype.CeilingTurret, 1.4f, 1, false),
		new(EnemyArchetype.FanTurret, 1.5f, 1, false),
		new(EnemyArchetype.SniperTurret, 1.5f, 2, false),
		new(EnemyArchetype.MineDrone, 1.4f, 2, true),
		new(EnemyArchetype.MortarUnit, 1.3f, 2, false),
		new(EnemyArchetype.ShieldBearer, 1.4f, 2, false),
		new(EnemyArchetype.VoidBomber, 1.3f, 2, true),
		new(EnemyArchetype.Splitter, 1.3f, 3, false),
		new(EnemyArchetype.Summoner, 1.1f, 3, true),
		new(EnemyArchetype.EliteWarden, 0.8f, 3, false)
	};

	public static EncounterTheme PickThemeForLevel(ulong seed, int levelNumber)
	{
		uint h = (uint)((seed ^ ((ulong)levelNumber * 2654435761UL)) & 0xFFFFFFFFu);
		return (EncounterTheme)(h % 5u);
	}

	public static string GetThemeLabel(EncounterTheme theme) => theme switch
	{
		EncounterTheme.SniperNest => "NIDO DI CECCHINI",
		EncounterTheme.SwarmRush => "SCIAME RAPIDO",
		EncounterTheme.HeavyArtillery => "ARTIGLIERIA PESANTE",
		EncounterTheme.DroneCloud => "NUBE DI DRONI",
		_ => "MISTO TATTICO"
	};

	public static EnemyArchetype PickWeighted(
		int levelNumber,
		LevelGenerator.StageMode mode,
		EncounterTheme theme,
		bool allowGroundRusher,
		bool preferAerial,
		Func<float> nextFloat01)
	{
		float total = 0f;
		Span<float> weights = stackalloc float[Entries.Length];

		for (int i = 0; i < Entries.Length; i++)
		{
			EnemySpawnEntry e = Entries[i];
			if (levelNumber < e.MinLevel)
			{
				weights[i] = 0f;
				continue;
			}

			if (!allowGroundRusher && e.Archetype is EnemyArchetype.Rusher or EnemyArchetype.ShieldBearer or EnemyArchetype.JumperHunter)
			{
				weights[i] = 0f;
				continue;
			}

			float w = e.Weight * (1f + MathF.Min(0.6f, (levelNumber - e.MinLevel) * 0.08f));
			if (preferAerial && e.IsAerial) w *= 2.0f;

			// Mode specialization
			if (mode == LevelGenerator.StageMode.VerticalTower && e.IsAerial) w *= 1.8f;
			if (mode == LevelGenerator.StageMode.DeathRun && e.Archetype is EnemyArchetype.SniperTurret or EnemyArchetype.JumperHunter or EnemyArchetype.FanTurret) w *= 1.9f;
			if (mode == LevelGenerator.StageMode.ReverseRun && e.Archetype is EnemyArchetype.ShieldBearer or EnemyArchetype.MortarUnit) w *= 1.6f;

			// Encounter Theme specialization
			switch (theme)
			{
				case EncounterTheme.SniperNest:
					if (e.Archetype is EnemyArchetype.SniperTurret or EnemyArchetype.FanTurret or EnemyArchetype.CeilingTurret) w *= 2.6f;
					break;
				case EncounterTheme.SwarmRush:
					if (e.Archetype is EnemyArchetype.Rusher or EnemyArchetype.JumperHunter or EnemyArchetype.Splitter or EnemyArchetype.VoidBomber) w *= 2.5f;
					break;
				case EncounterTheme.HeavyArtillery:
					if (e.Archetype is EnemyArchetype.ShieldBearer or EnemyArchetype.MortarUnit or EnemyArchetype.EliteWarden) w *= 2.5f;
					break;
				case EncounterTheme.DroneCloud:
					if (e.IsAerial) w *= 2.6f;
					break;
			}

			weights[i] = w;
			total += w;
		}

		float roll = nextFloat01() * MathF.Max(0.001f, total);
		float acc = 0f;
		for (int i = 0; i < Entries.Length; i++)
		{
			acc += weights[i];
			if (roll <= acc && weights[i] > 0f)
			{
				return Entries[i].Archetype;
			}
		}

		return EnemyArchetype.PatrolShooter;
	}

	public static EliteModifier RollEliteModifier(int levelNumber, DifficultyTier difficulty, Func<float> nextFloat01)
	{
		float baseChance = 0.08f + MathF.Min(0.26f, levelNumber * 0.03f);
		float diffBonus = difficulty switch
		{
			DifficultyTier.Veteran => 0.08f,
			DifficultyTier.CriticalProtocol => 0.16f,
			DifficultyTier.SingularityNightmare => 0.25f,
			_ => 0f
		};

		if (nextFloat01() >= baseChance + diffBonus)
		{
			return EliteModifier.None;
		}

		int idx = (int)(nextFloat01() * 4f);
		return idx switch
		{
			0 => EliteModifier.Overcharged,
			1 => EliteModifier.Cryo,
			2 => EliteModifier.Regenerating,
			_ => EliteModifier.Teleporting
		};
	}
}
