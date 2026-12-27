using System;
using CarmineGame.Autoload;
using CarmineGame.Components;
using Godot;

namespace CarmineGame.Roguelike;

/// <summary>
/// Collectible Chrono Shard currency dropped by enemies or hidden on risky platforms.
/// Magnetically pulls toward the player when within range.
/// </summary>
public partial class ChronoShard : Area2D
{
	private const uint InteractablesLayer = 128u;
	private const uint DetectMask = 1u | 2u;
	private static readonly Color ShardColor = new("#38f2ff");
	private static readonly StringName GroupPlayer = new("player");
	private static readonly NodePath VitalityPath = new("VitalityComponent");

	private readonly Vector2[] _diamondBuffer = new Vector2[4];
	private int _value = 1;
	private float _time;
	private Vector2 _velocity;
	private bool _collected;
	private CharacterBody2D? _targetPlayer;

	public void Setup(Vector2 position, int value = 1, Vector2 initialPopVelocity = default)
	{
		Position = position;
		_value = Math.Max(1, value);
		_velocity = initialPopVelocity;
		CollisionLayer = InteractablesLayer;
		CollisionMask = DetectMask;
		Monitorable = false;
		AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 10f } });
		BodyEntered += OnBodyEntered;
	}

	public override void _ExitTree()
	{
		BodyEntered -= OnBodyEntered;
		_targetPlayer = null;
	}

	public override void _PhysicsProcess(double delta)
	{
		if (_collected)
		{
			return;
		}

		float dt = (float)delta;
		_time += dt;

		if (_targetPlayer is null || !IsInstanceValid(_targetPlayer))
		{
			_targetPlayer = GetTree()?.GetFirstNodeInGroup(GroupPlayer) as CharacterBody2D;
		}

		float magnetRadius = 140f + (MetaProgression.Instance?.GetMagnetBonusRadius() ?? 0f);
		if (_targetPlayer is not null && IsInstanceValid(_targetPlayer))
		{
			Vector2 toPlayer = _targetPlayer.GlobalPosition + new Vector2(0f, -12f) - GlobalPosition;
			float distSq = toPlayer.LengthSquared();
			if (distSq <= magnetRadius * magnetRadius && distSq > 1f)
			{
				Vector2 dir = toPlayer / Mathf.Sqrt(distSq);
				_velocity = _velocity.Lerp(dir * 520f, Mathf.Clamp(dt * 9f, 0f, 1f));
			}
			else
			{
				_velocity = _velocity.Lerp(new Vector2(0f, Mathf.Sin(_time * 4f) * 14f), Mathf.Clamp(dt * 5f, 0f, 1f));
			}
		}

		GlobalPosition += _velocity * dt;
		float pulse = 1.0f + Mathf.Sin(_time * 6f) * 0.12f;
		Scale = new Vector2(pulse, pulse);
	}

	private void OnBodyEntered(Node2D body)
	{
		if (_collected || body is not CharacterBody2D)
		{
			return;
		}

		_collected = true;
		RunManager.Instance?.AddShards(_value);
		SoundManager.Instance?.PlayShardPickup();

		VitalityComponent? vit = body.GetNodeOrNull<VitalityComponent>(VitalityPath);
		vit?.ModifyVitality(0.25f * _value);

		EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(0f, -14f), $"+{_value} FRAM.", ShardColor);
		QueueFree();
	}

	public override void _Draw()
	{
		const float s = 6.5f;
		_diamondBuffer[0] = new Vector2(0f, -s);
		_diamondBuffer[1] = new Vector2(s * 0.65f, 0f);
		_diamondBuffer[2] = new Vector2(0f, s);
		_diamondBuffer[3] = new Vector2(-s * 0.65f, 0f);
		DrawColoredPolygon(_diamondBuffer, ShardColor);
		DrawCircle(Vector2.Zero, 2.2f, Colors.White);
	}
}
