using System;
using Godot;

namespace CarmineGame.Levels;

/// <summary>
/// Collectible Chrono Orb spawned on optional or risky platforms.
/// Touching it grants bonus time (vitality) and fires <see cref="Collected"/>.
/// </summary>
public partial class TimePickup : Area2D
{
	private const float Radius = 11f;
	private const uint DetectMask = 1u | 2u;
	private const uint InteractablesLayer = 128u; // layer 8

	private static readonly Color OrbColor = new(1.0f, 0.88f, 0.25f);
	private static readonly Color CoreColor = new(1.0f, 0.98f, 0.78f);

	private Vector2 _basePosition;
	private float _time;
	private float _bonusAmount;
	private bool _collected;

	public event Action<float>? Collected;

	public void Setup(Vector2 position, float bonusAmount = 6f)
	{
		_basePosition = position;
		_bonusAmount = bonusAmount;
		Position = position;
		CollisionLayer = InteractablesLayer;
		CollisionMask = DetectMask;
		Monitorable = false;
		AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = Radius } });
		BodyEntered += OnBodyEntered;
	}

	public override void _ExitTree()
	{
		BodyEntered -= OnBodyEntered;
		Collected = null;
	}

	public override void _Process(double delta)
	{
		_time += (float)delta;
		Position = _basePosition + new Vector2(0f, Mathf.Sin(_time * 3.5f) * 4f);
		QueueRedraw();
	}

	private void OnBodyEntered(Node2D body)
	{
		if (_collected || body is not CharacterBody2D)
		{
			return;
		}

		_collected = true;
		Collected?.Invoke(_bonusAmount);
		QueueFree();
	}

	public override void _Draw()
	{
		float pulse = 0.5f + 0.5f * Mathf.Sin(_time * 5f);
		DrawCircle(Vector2.Zero, Radius + 3f * pulse, new Color(OrbColor, 0.2f));
		DrawCircle(Vector2.Zero, Radius * 0.65f, OrbColor);
		DrawArc(Vector2.Zero, Radius * 0.85f, 0f, Mathf.Tau, 18, CoreColor, 1.5f);
		DrawCircle(new Vector2(-2f, -2f), 2.5f, Colors.White);
	}
}
