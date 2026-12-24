using System;
using CarmineGame.Autoload;
using CarmineGame.Combat;
using Godot;

namespace CarmineGame.Roguelike;

/// <summary>
/// Destructible crystal cluster placed on platforms that shatters into Chrono Shards
/// and bonus time when shot by the player.
/// </summary>
public partial class VoidCrystal : StaticBody2D, IDamageableEnemy
{
	private const uint EnemyHurtboxLayer = 16u;
	private static readonly Color CrystalColor = new("#38f2ff");
	private static readonly Color CoreColor = new("#a8f9ff");

	private float _hp = 24f;
	private float _flashTimer;
	private bool _shattered;
	private readonly Vector2[] _polyBuffer = new Vector2[4];

	public Node2D EnemyNode => this;
	public bool IsAlive => !_shattered;
	public float ContactDamage => 0f;
	public float HealthRatio => 1f;

	public Action<Vector2, int>? OnShattered { get; set; }

	public void Setup(Vector2 localPos)
	{
		Position = localPos;
		CollisionLayer = 0;
		CollisionMask = 0;

		var hurtbox = new Area2D
		{
			CollisionLayer = EnemyHurtboxLayer,
			CollisionMask = 0,
			Monitoring = false
		};
		hurtbox.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new Vector2(24f, 28f) } });
		AddChild(hurtbox);
	}

	public override void _ExitTree()
	{
		OnShattered = null;
	}

	public override void _Process(double delta)
	{
		if (_flashTimer > 0f)
		{
			_flashTimer = MathF.Max(0f, _flashTimer - (float)delta);
			QueueRedraw();
		}
	}

	public void TakeDamage(float amount, bool isCrit, Vector2 knockback)
	{
		if (_shattered || amount <= 0f)
		{
			return;
		}

		_hp -= amount;
		_flashTimer = 0.08f;
		QueueRedraw();

		if (_hp <= 0f)
		{
			_shattered = true;
			SoundManager.Instance?.PlayShardPickup();
			OnShattered?.Invoke(GlobalPosition, 3);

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
					Lifetime = 0.36f,
					Spread = 180f,
					InitialVelocityMin = 60f,
					InitialVelocityMax = 160f,
					Gravity = new Vector2(0f, 220f),
					ScaleAmountMin = 2.5f,
					ScaleAmountMax = 4.5f,
					Color = CrystalColor,
					ZIndex = 6
				};
				parent.AddChild(burst);
				burst.Finished += burst.QueueFree;
			}

			QueueFree();
		}
	}

	public void ApplySlow(float factor, float duration) { }

	public override void _Draw()
	{
		Color col = _flashTimer > 0f ? Colors.White : CrystalColor;
		_polyBuffer[0] = new Vector2(0f, -20f);
		_polyBuffer[1] = new Vector2(10f, -4f);
		_polyBuffer[2] = new Vector2(6f, 6f);
		_polyBuffer[3] = new Vector2(-9f, 6f);
		DrawColoredPolygon(_polyBuffer, new Color(col, 0.72f));
		DrawPolyline(_polyBuffer, CoreColor, 1.5f);
		DrawLine(new Vector2(-4f, -12f), new Vector2(-12f, 4f), col, 2.5f);
		DrawLine(new Vector2(4f, -10f), new Vector2(11f, 4f), col, 2.0f);
	}
}
