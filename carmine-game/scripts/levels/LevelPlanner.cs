using System;
using System.Collections.Generic;

namespace CarmineGame.Levels;

/// <summary>Physics numbers of the player that the planner uses to keep every jump feasible.</summary>
/// <param name="MoveSpeed">Horizontal speed in px/s.</param>
/// <param name="JumpSpeed">Initial upward speed of a jump in px/s (positive number).</param>
/// <param name="Gravity">Gravity in px/s^2 (positive number).</param>
public readonly record struct PlayerMotion(float MoveSpeed, float JumpSpeed, float Gravity);

/// <summary>Axis-aligned rectangle (x, y = top-left). Touching edges do NOT count as intersecting.</summary>
public readonly struct Box
{
	public readonly float X;
	public readonly float Y;
	public readonly float W;
	public readonly float H;

	public Box(float x, float y, float w, float h)
	{
		X = x;
		Y = y;
		W = w;
		H = h;
	}

	public float Right => X + W;
	public float Bottom => Y + H;

	public bool Intersects(in Box o) => X < o.Right && Right > o.X && Y < o.Bottom && Bottom > o.Y;

	public Box Expanded(float left, float top, float right, float bottom) =>
		new(X - left, Y - top, W + left + right, H + top + bottom);
}

/// <summary>Complete, engine-independent description of one platform.</summary>
public sealed class PlatformSpec
{
	public PlatformKind Kind;

	/// <summary>Centre of the platform (for moving kinds: centre of the movement).</summary>
	public float X;
	public float Y;
	public float Width;
	public const float Height = LevelPlanner.PlatformHeight;

	/// <summary>Half travel (moving kinds) or radius (orbit).</summary>
	public float Amplitude;
	/// <summary>Seconds for a full cycle; negative reverses the orbit direction.</summary>
	public float Period;
	public float Phase;
	public float OnTime;
	public float OffTime;
	public float CrumbleDelay;
	public float RespawnTime;
	public float ConveyorSpeed;
	public float BounceSpeed;
	/// <summary>Movement speed multiplier applied to the player while on this platform (default 1).</summary>
	public float SpeedMultiplier = 1f;
	/// <summary>Extra vitality/time drained per second while standing on this platform (default 0).</summary>
	public float DrainRate;

	public bool MainPath;
	public int Index;

	/// <summary>Everything the platform can ever occupy while moving.</summary>
	public Box Swept;
	/// <summary>Swept area plus safety margins and head room. Reserved boxes of different platforms never intersect.</summary>
	public Box Reserved;

	public bool IsSpecial => Kind != PlatformKind.Static;
}

/// <summary>Result of the planner: everything needed to build a level in the engine.</summary>
public sealed class LevelPlan
{
	public ulong Seed;
	public int LevelNumber;
	public string Name = string.Empty;
	public int PaletteIndex;
	public LevelStyle Style;
	public float GravityScale = 1f;
	public float SpecialShare;
	public PlatformKind? FeaturedKind;

	public readonly List<PlatformSpec> Platforms = new();
	/// <summary>Zones kept free so optional platforms never block a jump arc or a spring launch.</summary>
	public readonly List<Box> Corridors = new();

	public float StartX;
	public float StartY;
	public float GoalX;
	public float GoalY;

	public float MinX;
	public float MaxX;
	public float MinY;
	public float MaxY;
	public float KillY;

	public int MainPathCount;

	/// <summary>Rough time (s) an attentive player needs to reach the exit. Used to size the level against the time budget.</summary>
	public float EstimatedClearSeconds;

	public int SpecialCount
	{
		get
		{
			int n = 0;
			foreach (PlatformSpec p in Platforms)
			{
				if (p.IsSpecial)
				{
					n++;
				}
			}

			return n;
		}
	}
}

/// <summary>Tiny deterministic RNG (SplitMix64) so a level depends only on its seed, on every platform.</summary>
internal sealed class PlanRng
{
	private ulong _state;

	public PlanRng(ulong seed) => _state = seed;

	private ulong NextU64()
	{
		unchecked
		{
			_state += 0x9E3779B97F4A7C15UL;
			ulong z = _state;
			z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
			z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
			return z ^ (z >> 31);
		}
	}

	public float Float() => (NextU64() >> 40) / 16777216f;
	public float Range(float a, float b) => a + (b - a) * Float();
	public int Int(int minInclusive, int maxExclusive) => minInclusive + (int)(Float() * (maxExclusive - minInclusive));
	public bool Chance(float p) => Float() < p;

	public float Gauss()
	{
		float u1 = MathF.Max(Float(), 1e-6f);
		float u2 = Float();
		return MathF.Sqrt(-2f * MathF.Log(u1)) * MathF.Cos(MathF.Tau * u2);
	}
}

/// <summary>
/// Pure C# (no Godot types) procedural planner for side-scroller levels.
/// Guarantees: platforms never overlap (swept areas AND head room are disjoint), the main path is always
/// jumpable with a safety margin, and only a small share of platforms has a special behaviour.
/// </summary>
public static class LevelPlanner
{
	public const float PlatformHeight = 16f;
	/// <summary>Free space kept above every platform (player is ~58 px tall).</summary>
	public const float Headroom = 100f;
	public const float SideMargin = 20f;
	public const float BottomMargin = 12f;
	/// <summary>Minimum horizontal distance between the swept areas of two consecutive main-path platforms.</summary>
	public const float MinEdgeGap = 44f;
	public const float BandHalfHeight = 260f;
	public const float MaxDropPerStep = 110f;
	/// <summary>Hard cap on the share of special platforms in a level.</summary>
	public const float MaxSpecialShare = 0.36f;

	public const int PaletteCount = 6;

	/// <summary>Fraction of the top speed a player realistically keeps while hopping from platform to platform.</summary>
	public const float TravelEfficiency = 0.75f;
	/// <summary>Average estimated seconds per main-path hop (measured over thousands of generated levels).</summary>
	public const float AverageHopSeconds = 0.90f;
	public const int MinMainPath = 8;
	public const int MaxMainPath = 40;

	// Gender-invariant adjectives, in the same order as the palettes defined by the generator.
	public static readonly string[] Adjectives = { "Cremisi", "Verde", "Viola", "Glaciale", "Rovente", "Lunare" };
	public static readonly string[] Nouns =
	{
		"Valle", "Abisso", "Torre", "Rovine", "Giardino", "Cascata", "Miniera", "Cratere", "Foresta", "Santuario"
	};

	private static readonly PlatformKind[] SpecialKinds =
	{
		PlatformKind.MovingHorizontal, PlatformKind.MovingVertical, PlatformKind.Orbit, PlatformKind.Blinking,
		PlatformKind.Crumbling, PlatformKind.Bouncy, PlatformKind.Conveyor, PlatformKind.OneWay,
		PlatformKind.Slow, PlatformKind.SpeedBoost, PlatformKind.TimeDrain, PlatformKind.Ice
	};

	private static readonly float[] SpecialWeights = { 2.5f, 1.8f, 1f, 2f, 1.8f, 2f, 1.8f, 1.8f, 2.5f, 2.2f, 2.0f, 2.0f };

	/// <summary>Horizontal distance coverable while jumping to a target <paramref name="heightDelta"/> px higher (negative = lower).</summary>
	public static float JumpReach(float jumpSpeed, float gravity, float moveSpeed, float heightDelta)
	{
		float disc = jumpSpeed * jumpSpeed - 2f * gravity * heightDelta;
		if (disc <= 0f)
		{
			return 0f;
		}

		float airTime = (jumpSpeed + MathF.Sqrt(disc)) / gravity;
		return moveSpeed * airTime;
	}

	/// <param name="targetClearSeconds">Desired time to cross the level; drives its length (the player's life IS time).</param>
	public static LevelPlan Generate(ulong seed, int levelNumber, PlayerMotion motion, float targetClearSeconds = 12f)
	{
		var rng = new PlanRng(seed);
		float d = Math.Clamp((levelNumber - 1) / 10f, 0f, 1f);

		var plan = new LevelPlan { Seed = seed, LevelNumber = levelNumber };
		plan.PaletteIndex = rng.Int(0, PaletteCount);
		plan.Name = Nouns[rng.Int(0, Nouns.Length)] + " " + Adjectives[plan.PaletteIndex];
		plan.Style = (LevelStyle)rng.Int(0, 4);
		plan.GravityScale = rng.Chance(0.12f) ? rng.Range(0.55f, 0.8f) : 1f;
		plan.SpecialShare = Math.Clamp(rng.Range(0.14f, 0.24f) + 0.10f * d, 0f, 0.34f);
		if (rng.Chance(0.35f))
		{
			plan.FeaturedKind = SpecialKinds[rng.Int(0, SpecialKinds.Length)];
		}

		int count = Math.Clamp(
			(int)MathF.Round(targetClearSeconds / AverageHopSeconds * rng.Range(0.88f, 1.12f)), MinMainPath, MaxMainPath);
		float gapFactor = Math.Min(Lerp(0.38f, 0.56f, d) * Lerp(0.85f, 1.1f, rng.Float()), 0.6f);
		float rollerPhase = rng.Range(0f, MathF.Tau);

		// Indices that must be special so that every level shows at least one mechanic.
		int forcedA = count >= 8 ? rng.Int(3, count - 3) : -1;
		int forcedB = -1;
		if (count >= 20)
		{
			int candidate = rng.Int(3, count - 3);
			if (Math.Abs(candidate - forcedA) >= 4)
			{
				forcedB = candidate;
			}
		}

		// ---- Main path -------------------------------------------------------------------------------------
		PlatformSpec start = MakeSpec(PlatformKind.Static, rng, motion, d, false);
		start.Width = 180f;
		start.X = 0f;
		start.Y = 0f;
		start.MainPath = true;
		start.Index = 0;
		ComputeBoxes(start);
		plan.Platforms.Add(start);

		PlatformSpec prev = start;
		int specialRun = 0;

		for (int i = 1; i < count; i++)
		{
			bool last = i == count - 1;
			bool prevDangerous = prev.Kind is PlatformKind.Blinking or PlatformKind.Crumbling or PlatformKind.TimeDrain;
			bool forced = i == forcedA || i == forcedB;

			PlatformKind wanted = PlatformKind.Static;
			if (!last && i >= 2 && specialRun < 2)
			{
				float chance = plan.SpecialShare * (prev.IsSpecial ? 0.3f : 1f);
				if (forced || rng.Chance(chance))
				{
					wanted = PickSpecialKind(rng, plan, allowOrbit: true, allowDanger: !prevDangerous);
				}
			}

			PlatformSpec? placed = null;
			for (int attempt = 0; attempt < 16 && placed is null; attempt++)
			{
				PlatformKind kind = attempt < 8 ? wanted : PlatformKind.Static;
				PlatformSpec cand = MakeSpec(kind, rng, motion, d, last);
				PositionAfter(cand, prev, rng, plan, motion, gapFactor, i, rollerPhase, attempt);
				if (Fits(plan, cand, motion.Gravity))
				{
					placed = cand;
				}
			}

			if (placed is null)
			{
				// Safety net: a plain platform in a straight line always fits.
				placed = MakeSpec(PlatformKind.Static, rng, motion, d, last);
				placed.Y = prev.Y;
				placed.X = prev.Swept.Right + 60f + placed.Width * 0.5f;
				ComputeBoxes(placed);
			}

			placed.MainPath = true;
			placed.Index = i;
			plan.Platforms.Add(placed);
			AddJumpCorridor(plan, prev, placed, motion);
			if (placed.Kind == PlatformKind.Bouncy)
			{
				AddBounceColumn(plan, placed, motion.Gravity);
			}

			specialRun = placed.IsSpecial ? specialRun + 1 : 0;
			prev = placed;
		}

		plan.MainPathCount = plan.Platforms.Count;
		float travel = 0f;
		for (int i = 1; i < plan.MainPathCount; i++)
		{
			travel += Math.Abs(plan.Platforms[i].X - plan.Platforms[i - 1].X);
		}

		plan.EstimatedClearSeconds = travel / (motion.MoveSpeed * TravelEfficiency);
		PlatformSpec lastPlatform = plan.Platforms[^1];
		plan.StartX = start.X;
		plan.StartY = start.Y - PlatformHeight * 0.5f;
		plan.GoalX = lastPlatform.X;
		plan.GoalY = lastPlatform.Y - PlatformHeight * 0.5f;

		// ---- Optional side platforms (shortcuts, safety nets, loot spots) ----------------------------------
		float minY = float.MaxValue;
		float maxY = float.MinValue;
		foreach (PlatformSpec p in plan.Platforms)
		{
			minY = MathF.Min(minY, p.Swept.Y);
			maxY = MathF.Max(maxY, p.Swept.Bottom);
		}

		int sideTarget = (int)(count * rng.Range(0.5f, 1.1f));
		int tries = sideTarget * 14;
		int sideIndex = plan.Platforms.Count;
		for (int t = 0; t < tries && sideIndex < plan.MainPathCount + sideTarget; t++)
		{
			float share = (float)plan.SpecialCount / plan.Platforms.Count;
			PlatformKind kind = PlatformKind.Static;
			if (share < MaxSpecialShare && rng.Chance(plan.SpecialShare))
			{
				kind = PickSpecialKind(rng, plan, allowOrbit: false, allowDanger: true);
			}

			PlatformSpec side = MakeSpec(kind, rng, motion, d, false);
			side.Width = kind == PlatformKind.Static ? rng.Range(48f, 110f) : side.Width;
			side.X = rng.Range(start.X - 40f, lastPlatform.Swept.Right);
			side.Y = rng.Range(minY - 65f, maxY + 100f);
			ComputeBoxes(side);
			if (!Fits(plan, side, motion.Gravity))
			{
				continue;
			}

			side.MainPath = false;
			side.Index = sideIndex++;
			plan.Platforms.Add(side);
			if (side.Kind == PlatformKind.Bouncy)
			{
				AddBounceColumn(plan, side, motion.Gravity);
			}
		}

		// ---- Bounds ----------------------------------------------------------------------------------------
		plan.MinX = start.Swept.X - 220f;
		plan.MaxX = lastPlatform.Swept.Right + 260f;
		float top = float.MaxValue;
		float bottom = float.MinValue;
		foreach (PlatformSpec p in plan.Platforms)
		{
			top = MathF.Min(top, p.Swept.Y);
			bottom = MathF.Max(bottom, p.Swept.Bottom);
		}

		plan.MinY = top - 160f;
		plan.MaxY = bottom + 140f;
		plan.KillY = bottom + 320f;
		return plan;
	}

	// ---- Helpers --------------------------------------------------------------------------------------------

	private static float Lerp(float a, float b, float t) => a + (b - a) * t;

	private static PlatformKind PickSpecialKind(PlanRng rng, LevelPlan plan, bool allowOrbit, bool allowDanger)
	{
		float total = 0f;
		Span<float> w = stackalloc float[SpecialKinds.Length];
		for (int i = 0; i < SpecialKinds.Length; i++)
		{
			PlatformKind k = SpecialKinds[i];
			float weight = SpecialWeights[i];
			if ((k == PlatformKind.Orbit && !allowOrbit) ||
				(!allowDanger && k is PlatformKind.Blinking or PlatformKind.Crumbling or PlatformKind.TimeDrain))
			{
				weight = 0f;
			}
			else if (plan.FeaturedKind == k)
			{
				weight *= 4f;
			}

			w[i] = weight;
			total += weight;
		}

		float roll = rng.Float() * total;
		for (int i = 0; i < w.Length; i++)
		{
			roll -= w[i];
			if (roll <= 0f && w[i] > 0f)
			{
				return SpecialKinds[i];
			}
		}

		return PlatformKind.MovingHorizontal;
	}

	private static PlatformSpec MakeSpec(PlatformKind kind, PlanRng rng, PlayerMotion m, float d, bool last)
	{
		var s = new PlatformSpec { Kind = kind };
		switch (kind)
		{
			case PlatformKind.Static:
				s.Width = last ? 170f : rng.Range(Lerp(100f, 64f, d), Lerp(200f, 130f, d));
				break;
			case PlatformKind.MovingHorizontal:
				s.Width = rng.Range(96f, 140f);
				s.Amplitude = rng.Range(40f, 90f);
				s.Period = rng.Range(3.2f, 5.5f);
				s.Phase = rng.Range(0f, MathF.Tau);
				break;
			case PlatformKind.MovingVertical:
				s.Width = rng.Range(88f, 130f);
				s.Amplitude = rng.Range(24f, 44f);
				s.Period = rng.Range(2.8f, 4.5f);
				s.Phase = rng.Range(0f, MathF.Tau);
				break;
			case PlatformKind.Orbit:
				s.Width = rng.Range(96f, 130f);
				s.Amplitude = rng.Range(36f, 54f);
				s.Period = rng.Range(4.5f, 6.5f) * (rng.Chance(0.5f) ? 1f : -1f);
				s.Phase = rng.Range(0f, MathF.Tau);
				break;
			case PlatformKind.Blinking:
				s.Width = rng.Range(88f, 130f);
				s.OnTime = rng.Range(2.2f, 3.2f);
				s.OffTime = rng.Range(1.0f, 1.5f);
				s.Phase = rng.Range(0f, s.OnTime + s.OffTime);
				break;
			case PlatformKind.Crumbling:
				s.Width = rng.Range(80f, 120f);
				s.CrumbleDelay = 0.5f;
				s.RespawnTime = 2.2f;
				break;
			case PlatformKind.Bouncy:
				s.Width = rng.Range(56f, 80f);
				s.BounceSpeed = m.JumpSpeed * rng.Range(1.45f, 1.75f);
				break;
			case PlatformKind.Conveyor:
				s.Width = rng.Range(130f, 220f);
				s.ConveyorSpeed = rng.Range(60f, 110f) * (rng.Chance(0.5f) ? 1f : -1f);
				break;
			case PlatformKind.OneWay:
				s.Width = rng.Range(90f, 150f);
				break;
			case PlatformKind.Slow:
				s.Width = rng.Range(110f, 180f);
				s.SpeedMultiplier = 0.48f;
				break;
			case PlatformKind.SpeedBoost:
				s.Width = rng.Range(90f, 140f);
				s.SpeedMultiplier = 1.55f;
				break;
			case PlatformKind.TimeDrain:
				s.Width = rng.Range(90f, 140f);
				s.DrainRate = Lerp(4.5f, 7.5f, d);
				break;
			case PlatformKind.Ice:
				s.Width = rng.Range(110f, 180f);
				s.SpeedMultiplier = 1.2f;
				break;
		}

		return s;
	}

	/// <summary>Computes the swept and reserved boxes from the current position and parameters.</summary>
	private static void ComputeBoxes(PlatformSpec s)
	{
		float hw = s.Width * 0.5f;
		float hh = PlatformHeight * 0.5f;
		switch (s.Kind)
		{
			case PlatformKind.MovingHorizontal:
				s.Swept = new Box(s.X - hw - s.Amplitude, s.Y - hh, s.Width + 2f * s.Amplitude, PlatformHeight);
				break;
			case PlatformKind.MovingVertical:
				s.Swept = new Box(s.X - hw, s.Y - hh - s.Amplitude, s.Width, PlatformHeight + 2f * s.Amplitude);
				break;
			case PlatformKind.Orbit:
				s.Swept = new Box(
					s.X - hw - s.Amplitude, s.Y - hh - s.Amplitude,
					s.Width + 2f * s.Amplitude, PlatformHeight + 2f * s.Amplitude);
				break;
			default:
				s.Swept = new Box(s.X - hw, s.Y - hh, s.Width, PlatformHeight);
				break;
		}

		s.Reserved = s.Swept.Expanded(SideMargin, Headroom, SideMargin, BottomMargin);
	}

	private static void PositionAfter(
		PlatformSpec cand, PlatformSpec prev, PlanRng rng, LevelPlan plan, PlayerMotion m,
		float gapFactor, int index, float rollerPhase, int attempt)
	{
		bool prevBouncy = prev.Kind == PlatformKind.Bouncy;
		float jumpV = prevBouncy ? prev.BounceSpeed : m.JumpSpeed;
		float jumpH = jumpV * jumpV / (2f * m.Gravity);
		float maxUp = (prevBouncy ? 0.55f : 0.6f) * jumpH;

		float mean;
		float sd;
		switch (plan.Style)
		{
			case LevelStyle.Climber:
				mean = -22f;
				sd = 28f;
				break;
			case LevelStyle.Descent:
				mean = 30f;
				sd = 35f;
				break;
			case LevelStyle.Roller:
				mean = 45f * MathF.Sin(index * 0.7f + rollerPhase);
				sd = 18f;
				break;
			default:
				mean = 0f;
				sd = 30f;
				break;
		}

		mean -= prev.Y * 0.12f; // gentle pull towards the middle of the vertical band
		if (attempt >= 8)
		{
			mean = 0f;
			sd = 8f;
		}

		float dy = Math.Clamp(mean + rng.Gauss() * sd, -maxUp, MaxDropPerStep);
		float y = Math.Clamp(prev.Y + dy, -BandHalfHeight, BandHalfHeight);
		dy = y - prev.Y; // clamping can only shrink |dy|, so the jump stays feasible

		float moveSpeed = prev.Kind == PlatformKind.Slow ? m.MoveSpeed * prev.SpeedMultiplier : m.MoveSpeed;
		float reach = JumpReach(jumpV, m.Gravity, moveSpeed, -dy);
		float maxGap = MathF.Max(reach * gapFactor, MinEdgeGap + 12f);
		float gap = MinEdgeGap + (maxGap - MinEdgeGap) * MathF.Pow(rng.Float(), 0.85f);

		float leftExtent = cand.Width * 0.5f +
			(cand.Kind is PlatformKind.MovingHorizontal or PlatformKind.Orbit ? cand.Amplitude : 0f);
		cand.X = prev.Swept.Right + gap + leftExtent;
		cand.Y = y;
		ComputeBoxes(cand);
	}

	private static bool Fits(LevelPlan plan, PlatformSpec cand, float gravity)
	{
		foreach (PlatformSpec p in plan.Platforms)
		{
			if (cand.Reserved.Intersects(p.Reserved))
			{
				return false;
			}
		}

		foreach (Box c in plan.Corridors)
		{
			if (cand.Reserved.Intersects(c))
			{
				return false;
			}
		}

		if (cand.Kind == PlatformKind.Bouncy)
		{
			Box column = BounceColumn(cand, gravity);
			foreach (PlatformSpec p in plan.Platforms)
			{
				if (column.Intersects(p.Reserved))
				{
					return false;
				}
			}
		}

		return true;
	}

	private static Box BounceColumn(PlatformSpec s, float gravity)
	{
		float v = s.BounceSpeed;
		float h = v * v / (2f * gravity) + 24f;
		return new Box(s.Swept.X, s.Swept.Y - h, s.Swept.W, h);
	}

	private static void AddBounceColumn(LevelPlan plan, PlatformSpec s, float gravity) => plan.Corridors.Add(BounceColumn(s, gravity));

	private static void AddJumpCorridor(LevelPlan plan, PlatformSpec a, PlatformSpec b, PlayerMotion m)
	{
		float v = a.Kind == PlatformKind.Bouncy ? a.BounceSpeed : m.JumpSpeed;
		float arc = v * v / (2f * m.Gravity) + 24f;
		float left = a.Swept.Right;
		float right = b.Swept.X;
		if (right <= left)
		{
			return;
		}

		float top = MathF.Min(a.Swept.Y, b.Swept.Y) - arc;
		float bottom = MathF.Max(a.Swept.Y, b.Swept.Y) + 8f;
		plan.Corridors.Add(new Box(left, top, right - left, bottom - top));
	}
}
