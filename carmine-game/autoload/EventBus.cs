using System;
using Godot;

namespace CarmineGame.Autoload;

/// <summary>
/// Autoload event bus providing zero-allocation C# events for high-frequency gameplay systems
/// alongside Godot signals for editor-connected lifecycle events.
/// </summary>
public partial class EventBus : Node
{
	private static readonly StringName PerspectiveSideScroller = new("side_scroller");
	private static readonly StringName PerspectiveTopDown = new("top_down");

	/// <summary>Singleton instance registered by the Godot Autoload system.</summary>
	public static EventBus Instance { get; private set; } = null!;

	// High-frequency C# events (zero Variant boxing / zero heap allocations on invoke)
	public event Action<float, float>? OnVitalityChanged;
	public event Action? OnVitalityDepleted;
	public event Action<Node2D, Vector2, float>? OnEnemyKilled;
	public event Action<Vector2>? OnPerfectDodgePerformed;
	public event Action<float, Node2D?>? OnPlayerDamaged;
	public event Action<Node2D>? OnProjectileFired;

	// Run & room lifecycle C# events
	public event Action? OnRoomCleared;
	public event Action<PerspectiveMode>? OnPerspectiveChanged;
	public event Action<Resource>? OnItemAcquired;

	// Roguelike combat & economy C# events
	public event Action<int>? OnShardsChanged;
	public event Action<int, float>? OnComboChanged;
	public event Action<Vector2, float, bool>? OnDamageDealt;
	public event Action<Vector2, string, Color>? OnWorldPopupRequested;

	// Godot Inspector signals for editor-driven UI / scene hookups
	[Signal]
	public delegate void VitalityDepletedEventHandler();

	[Signal]
	public delegate void RoomClearedEventHandler();

	[Signal]
	public delegate void PerspectiveChangedEventHandler(StringName newMode);

	[Signal]
	public delegate void ItemAcquiredEventHandler(Resource itemResource);

	public override void _EnterTree()
	{
		if (Instance is not null && Instance != this)
		{
			GD.PushWarning("EventBus: duplicate instance detected, freeing extra node.");
			QueueFree();
			return;
		}

		Instance = this;
	}

	public override void _ExitTree()
	{
		if (Instance == this)
		{
			OnVitalityChanged = null;
			OnVitalityDepleted = null;
			OnEnemyKilled = null;
			OnPerfectDodgePerformed = null;
			OnPlayerDamaged = null;
			OnProjectileFired = null;
			OnRoomCleared = null;
			OnPerspectiveChanged = null;
			OnItemAcquired = null;
			OnShardsChanged = null;
			OnComboChanged = null;
			OnDamageDealt = null;
			OnWorldPopupRequested = null;
			Instance = null!;
		}
	}

	public void EmitVitalityChanged(float current, float maximum)
	{
		OnVitalityChanged?.Invoke(current, maximum);
	}

	public void EmitVitalityDepleted()
	{
		OnVitalityDepleted?.Invoke();
		EmitSignal(SignalName.VitalityDepleted);
	}

	public void EmitEnemyKilled(Node2D enemyNode, Vector2 globalPos, float overkillDamage)
	{
		OnEnemyKilled?.Invoke(enemyNode, globalPos, overkillDamage);
	}

	public void EmitPerfectDodgePerformed(Vector2 globalPos)
	{
		OnPerfectDodgePerformed?.Invoke(globalPos);
	}

	public void EmitPlayerDamaged(float amount, Node2D? source = null)
	{
		OnPlayerDamaged?.Invoke(amount, source);
	}

	public void EmitProjectileFired(Node2D projectile)
	{
		OnProjectileFired?.Invoke(projectile);
	}

	public void EmitRoomCleared()
	{
		OnRoomCleared?.Invoke();
		EmitSignal(SignalName.RoomCleared);
	}

	public void EmitPerspectiveChanged(PerspectiveMode newMode)
	{
		OnPerspectiveChanged?.Invoke(newMode);
		StringName modeName = newMode == PerspectiveMode.SideScroller
			? PerspectiveSideScroller
			: PerspectiveTopDown;
		EmitSignal(SignalName.PerspectiveChanged, modeName);
	}

	public void EmitItemAcquired(Resource itemResource)
	{
		OnItemAcquired?.Invoke(itemResource);
		EmitSignal(SignalName.ItemAcquired, itemResource);
	}

	public void EmitShardsChanged(int totalShards)
	{
		OnShardsChanged?.Invoke(totalShards);
	}

	public void EmitComboChanged(int comboCount, float normalizedRemaining)
	{
		OnComboChanged?.Invoke(comboCount, normalizedRemaining);
	}

	public void EmitDamageDealt(Vector2 worldPos, float amount, bool isCrit)
	{
		OnDamageDealt?.Invoke(worldPos, amount, isCrit);
	}

	public void EmitWorldPopup(Vector2 worldPos, string text, Color color)
	{
		OnWorldPopupRequested?.Invoke(worldPos, text, color);
	}
}
