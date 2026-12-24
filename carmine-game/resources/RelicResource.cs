using Godot;

namespace CarmineGame.Resources;

public enum RelicRarity
{
	Common,
	Rare,
	Epic,
	Cursed
}

/// <summary>
/// Data-driven Roguelike Relic resource holding metadata, visual styling, and stat modifiers.
/// </summary>
[GlobalClass]
public partial class RelicResource : Resource
{
	[Export] public string RelicId { get; set; } = string.Empty;
	[Export] public string Title { get; set; } = string.Empty;
	[Export] public string Description { get; set; } = string.Empty;
	[Export] public string CategoryTag { get; set; } = "RELIQUIA";
	[Export] public RelicRarity Rarity { get; set; } = RelicRarity.Common;
	[Export] public Color AccentColor { get; set; } = new("#38f2ff");
	[Export] public float InstantVitalityHeal { get; set; }
	[Export] public Godot.Collections.Array<StatModifier> Modifiers { get; set; } = new();
}
