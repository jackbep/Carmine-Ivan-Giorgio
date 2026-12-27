using System;
using Godot;

namespace CarmineGame.Levels;

/// <summary>
/// Collectible Chrono Orb spawned on optional or risky platforms.
/// Touching it grants bonus time (vitality) and fires <see cref="Collected"/>.
/// </summary>
public partial class TimePickup : Area2D
{
	private const float Radius = 12f;
	private const uint DetectMask = 1u | 2u;
	private const uint InteractablesLayer = 128u; // layer 8

	private static readonly Color OrbColor = new(1.0f, 0.85f, 0.20f);
	private static readonly Color RimCyan = new(0.22f, 0.95f, 1.0f);
	private static readonly Color CoreColor = new(1.0f, 0.98f, 0.82f);
	private static readonly StringName GroupPlayer = new("player");

	[Export] public float BonusAmount = 4.0f;
	[Export] public float MagnetRadius = 86f;
	[Export] public float MagnetSpeed = 360f;

	private Vector2 _basePosition;
	private float _time;
	private float _bonusAmount;
	private bool _collected;
	private CharacterBody2D? _player;

	public event Action<float>? Collected;

	public void Setup(Vector2 position, float bonusAmount = 4f)
	{
		_basePosition = position;
		BonusAmount = bonusAmount;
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
		float dt = (float)delta;
		_time += dt;

		if (_player is null || !IsInstanceValid(_player))
		{
			_player = GetTree()?.GetFirstNodeInGroup(GroupPlayer) as CharacterBody2D;
		}

		if (_player is not null && IsInstanceValid(_player))
		{
			Vector2 toPlayer = _player.GlobalPosition + new Vector2(0f, -14f) - GlobalPosition;
			float distSq = toPlayer.LengthSquared();
			if (distSq <= MagnetRadius * MagnetRadius && distSq > 4f)
			{
				_basePosition += toPlayer.Normalized() * MagnetSpeed * dt;
			}
		}

		Position = _basePosition + new Vector2(0f, Mathf.Sin(_time * 3.8f) * 4.5f);
		QueueRedraw();
	}

	private void OnBodyEntered(Node2D body)
	{
		if (_collected || body is not CharacterBody2D)
		{
			return;
		}

		_collected = true;
		Node? parent = GetParent();
		if (parent is not null && IsInstanceValid(parent))
		{
			var burst = new CpuParticles2D
			{
				Position = Position,
				Emitting = true,
				OneShot = true,
				Explosiveness = 1f,
				Amount = 14,
				Lifetime = 0.35f,
				Spread = 180f,
				InitialVelocityMin = 45f,
				InitialVelocityMax = 125f,
				ScaleAmountMin = 2.2f,
				ScaleAmountMax = 4.2f,
				Color = OrbColor,
				ZIndex = 6
			};
			parent.AddChild(burst);
			burst.Finished += burst.QueueFree;
		}

		Collected?.Invoke(_bonusAmount);
		QueueFree();
	}

	public override void _Draw()
	{
		float pulse = 0.5f + 0.5f * Mathf.Sin(_time * 5.2f);
		DrawCircle(Vector2.Zero, Radius + 4.5f * pulse, new Color(OrbColor, 0.24f));
		DrawArc(Vector2.Zero, Radius + 2f * pulse, 0f, Mathf.Tau, 20, new Color(RimCyan, 0.55f), 1.4f);
		DrawCircle(Vector2.Zero, Radius * 0.68f, OrbColor);
		DrawArc(Vector2.Zero, Radius * 0.88f, 0f, Mathf.Tau, 18, CoreColor, 1.6f);
		DrawCircle(new Vector2(-2.2f, -2.2f), 2.8f, Colors.White);
	}
}
