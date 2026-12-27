using System;
using Godot;

namespace CarmineGame.Resources;

[Flags]
public enum ItemTag
{
	None = 0,
	Kinetic = 1 << 0,
	Thermal = 1 << 1,
	Chrono = 1 << 2,
	Void = 1 << 3,
	Vampiric = 1 << 4,
	Mobility = 1 << 5
}

/// <summary>
/// Passive roguelike item extending <see cref="RelicResource"/> with explicit gameplay tags
/// (Kinetic, Thermal, Chrono, Void, Vampiric, Mobility) and corrupted trade-offs.
/// </summary>
[GlobalClass]
public partial class ItemData : RelicResource
{
	[Export] public ItemTag Tags { get; set; } = ItemTag.None;
	[Export] public bool RequiresUnlock { get; set; }
	[Export] public string UnlockPoolKey { get; set; } = string.Empty;

	public bool HasTag(ItemTag tag) => (Tags & tag) == tag;
}
