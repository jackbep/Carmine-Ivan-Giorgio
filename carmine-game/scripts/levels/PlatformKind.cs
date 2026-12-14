namespace CarmineGame.Levels;

/// <summary>
/// Every platform behaviour the level generator can produce.
/// <see cref="Static"/> is the default; all the others are "special" and only appear on a small share of platforms.
/// </summary>
public enum PlatformKind
{
	/// <summary>Plain solid platform.</summary>
	Static,
	/// <summary>Slides left and right along a track.</summary>
	MovingHorizontal,
	/// <summary>Slides up and down along a track.</summary>
	MovingVertical,
	/// <summary>Travels around a circle (the platform itself never rotates).</summary>
	Orbit,
	/// <summary>Periodically fades out (non-solid) and comes back, with a flicker warning before vanishing.</summary>
	Blinking,
	/// <summary>Shakes shortly after the player lands on it, disappears, then respawns.</summary>
	Crumbling,
	/// <summary>Launches the player upwards like a spring.</summary>
	Bouncy,
	/// <summary>Drags whatever stands on it sideways.</summary>
	Conveyor,
	/// <summary>Thin plank that can be jumped through from below.</summary>
	OneWay,
	/// <summary>Sticky tar/sludge surface that slows down movement while walking on it.</summary>
	Slow,
	/// <summary>Turbo pad that grants a temporary movement speed boost.</summary>
	SpeedBoost,
	/// <summary>Corrosive hazard platform that drains extra time/vitality while standing on it.</summary>
	TimeDrain,
	/// <summary>Slippery ice surface with low friction and slightly higher top speed.</summary>
	Ice
}

/// <summary>Overall vertical "shape" of a level's main path.</summary>
public enum LevelStyle
{
	Flat,
	Climber,
	Descent,
	Roller
}
