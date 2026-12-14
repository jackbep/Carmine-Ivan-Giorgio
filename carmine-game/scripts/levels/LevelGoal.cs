using System;
using Godot;

namespace CarmineGame.Levels;

/// <summary>Exit portal at the end of a level. Fires <see cref="Reached"/> once when a character touches it.</summary>
public partial class LevelGoal : Area2D
{
	private const float Radius = 26f;
	/// <summary>World + PlayerBody (prototype player uses layer 1, the final one layer 2).</summary>
	private const uint DetectMask = 1u | 2u;
	private const uint InteractablesLayer = 128u; // layer 8

	private float _time;
	private bool _fired;
	private Color _color = Colors.White;

	public event Action? Reached;

	public void Setup(Vector2 position, Color color)
	{
		Position = position;
		_color = color;
		CollisionLayer = InteractablesLayer;
		CollisionMask = DetectMask;
		Monitorable = false;
		AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = Radius } });
		BodyEntered += OnBodyEntered;
	}

	public override void _ExitTree()
	{
		BodyEntered -= OnBodyEntered;
		Reached = null;
	}

	public override void _Process(double delta)
	{
		_time += (float)delta;
		QueueRedraw();
	}

	private void OnBodyEntered(Node2D body)
	{
		if (_fired || body is not CharacterBody2D)
		{
			return;
		}

		_fired = true;
		Reached?.Invoke();
	}

	public override void _Draw()
	{
		float pulse = 0.5f + 0.5f * Mathf.Sin(_time * 3f);
		DrawCircle(Vector2.Zero, Radius, new Color(_color, 0.12f + 0.08f * pulse));
		DrawArc(Vector2.Zero, Radius * (0.55f + 0.1f * pulse), 0f, Mathf.Tau, 28, _color, 2f);
		DrawArc(Vector2.Zero, Radius * 0.9f, _time, _time + Mathf.Pi * 1.4f, 20, _color.Lightened(0.4f), 2f);
		DrawArc(Vector2.Zero, Radius * 0.3f, -_time * 1.5f, -_time * 1.5f + Mathf.Pi, 12, Colors.White, 2f);
	}
}
