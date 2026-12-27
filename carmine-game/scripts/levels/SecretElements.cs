using System;
using CarmineGame.Autoload;
using CarmineGame.Combat;
using Godot;

namespace CarmineGame.Levels;

/// <summary>
/// Destructible cracked/illusory wall hiding a secret alcove or loot cache.
/// Added to group "secret_walls" so Predictive Visor highlights it.
/// </summary>
public partial class SecretWall : StaticBody2D, IDamageableEnemy
{
	private const uint WorldLayer = 1u;
	private const uint EnemyHurtboxLayer = 16u;
	private static readonly StringName GroupSecrets = new("secret_walls");

	private float _hp = 20f;
	private float _width = 24f;
	private float _height = 76f;
	private float _flashTimer;
	private bool _broken;
	private Color _fillColor;
	private Color _borderColor;

	public Node2D EnemyNode => this;
	public bool IsAlive => !_broken;
	public float ContactDamage => 0f;
	public float HealthRatio => _hp / 20f;

	public event Action<Vector2>? Revealed;

	public void Setup(Vector2 localPos, float width, float height, Color fill, Color border)
	{
		Position = localPos;
		_width = width;
		_height = height;
		_fillColor = fill;
		_borderColor = border;

		CollisionLayer = WorldLayer;
		CollisionMask = 0;

		AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(width, height) }
		});

		var hurtbox = new Area2D
		{
			CollisionLayer = EnemyHurtboxLayer,
			CollisionMask = 0,
			Monitoring = false
		};
		hurtbox.AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(width + 8f, height + 6f) }
		});
		AddChild(hurtbox);
	}

	public override void _Ready()
	{
		AddToGroup(GroupSecrets);
	}

	public override void _ExitTree()
	{
		Revealed = null;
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
		if (_broken || amount <= 0f)
		{
			return;
		}

		_hp -= amount;
		_flashTimer = 0.08f;
		QueueRedraw();

		if (_hp <= 0f)
		{
			BreakWall();
		}
	}

	public void ApplySlow(float factor, float duration) { }

	private void BreakWall()
	{
		if (_broken)
		{
			return;
		}

		_broken = true;
		SoundManager.Instance?.PlayExplosion();
		RunManager.Instance?.RegisterSecretFound();
		EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(0f, -26f), "SEGRETO SVELATO!", new Color("#4ef29b"));

		Node? parent = GetParent();
		if (parent is not null && IsInstanceValid(parent))
		{
			var burst = new CpuParticles2D
			{
				Position = Position,
				Emitting = true,
				OneShot = true,
				Explosiveness = 1f,
				Amount = 22,
				Lifetime = 0.45f,
				Spread = 180f,
				InitialVelocityMin = 60f,
				InitialVelocityMax = 180f,
				Gravity = new Vector2(0f, 260f),
				ScaleAmountMin = 2.5f,
				ScaleAmountMax = 5f,
				Color = _borderColor,
				ZIndex = 7
			};
			parent.AddChild(burst);
			burst.Finished += burst.QueueFree;
		}

		Revealed?.Invoke(GlobalPosition);
		QueueFree();
	}

	public override void _Draw()
	{
		float hw = _width * 0.5f;
		float hh = _height * 0.5f;
		Color fill = _flashTimer > 0f ? Colors.White : _fillColor;
		Color crack = _flashTimer > 0f ? Colors.White : new Color("#4ef29b", 0.55f);

		DrawRect(new Rect2(-hw, -hh, _width, _height), fill);
		DrawRect(new Rect2(-hw, -hh, _width, _height), _borderColor, false, 1.5f);

		// Subtle micro-cracks hinting at breakability
		DrawLine(new Vector2(-hw + 3f, -hh + 12f), new Vector2(2f, -4f), crack, 1.4f);
		DrawLine(new Vector2(2f, -4f), new Vector2(-3f, 12f), crack, 1.4f);
		DrawLine(new Vector2(-3f, 12f), new Vector2(hw - 4f, hh - 10f), crack, 1.2f);
	}
}

/// <summary>
/// Collectible Chrono Core (Nucleo) hidden in secret alcoves or awarded by switches.
/// Persists to SaveManager immediately upon pickup.
/// </summary>
public partial class ChronoCorePickup : Area2D
{
	private const uint InteractablesLayer = 128u;
	private const uint DetectMask = 1u | 2u;
	private static readonly Color CoreColor = new("#b88cff");

	private Vector2 _basePos;
	private float _time;
	private int _amount = 3;
	private bool _collected;

	public void Setup(Vector2 localPos, int amount = 3)
	{
		Position = localPos;
		_basePos = localPos;
		_amount = Math.Max(1, amount);
		CollisionLayer = InteractablesLayer;
		CollisionMask = DetectMask;
		Monitorable = false;
		AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 14f } });
		BodyEntered += OnBodyEntered;
	}

	public override void _ExitTree()
	{
		BodyEntered -= OnBodyEntered;
	}

	public override void _Process(double delta)
	{
		_time += (float)delta;
		Position = _basePos + new Vector2(0f, MathF.Sin(_time * 3.2f) * 4f);
		QueueRedraw();
	}

	private void OnBodyEntered(Node2D body)
	{
		if (_collected || body is not CharacterBody2D)
		{
			return;
		}

		_collected = true;
		SaveManager.Instance?.AddCores(_amount);
		RunManager.Instance?.RegisterSecretFound();
		SoundManager.Instance?.PlayRelicPickup();
		EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(0f, -24f), $"+{_amount} NUCLEI CHRONO!", CoreColor);
		QueueFree();
	}

	public override void _Draw()
	{
		float pulse = 0.5f + 0.5f * MathF.Sin(_time * 5f);
		DrawCircle(Vector2.Zero, 13f + pulse * 3f, new Color(CoreColor, 0.22f));
		DrawArc(Vector2.Zero, 10f, _time * 2f, _time * 2f + Mathf.Pi * 1.4f, 16, CoreColor, 2.2f);
		DrawCircle(Vector2.Zero, 5.5f, CoreColor);
		DrawCircle(Vector2.Zero, 2.5f, Colors.White);
	}
}

/// <summary>
/// Hidden temporal switch that can be shot or pressed with E to unlock a secret vault in the level.
/// </summary>
public partial class ChronoSwitch : Area2D, IDamageableEnemy
{
	private const uint InteractablesLayer = 128u;
	private const uint EnemyHurtboxLayer = 16u;
	private const uint DetectMask = 1u | 2u;
	private static readonly StringName ActionInteract = new("interact");
	private static readonly StringName GroupSecrets = new("secret_walls");

	private bool _activated;
	private bool _playerInside;
	private float _time;

	public Node2D EnemyNode => this;
	public bool IsAlive => !_activated;
	public float ContactDamage => 0f;
	public float HealthRatio => _activated ? 0f : 1f;

	public event Action? SwitchActivated;

	public void Setup(Vector2 localPos)
	{
		Position = localPos;
		CollisionLayer = InteractablesLayer | EnemyHurtboxLayer;
		CollisionMask = DetectMask;
		Monitorable = false;
		AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 16f } });
		BodyEntered += OnBodyEntered;
		BodyExited += OnBodyExited;
	}

	public override void _Ready()
	{
		AddToGroup(GroupSecrets);
	}

	public override void _ExitTree()
	{
		BodyEntered -= OnBodyEntered;
		BodyExited -= OnBodyExited;
		SwitchActivated = null;
	}

	public override void _Process(double delta)
	{
		_time += (float)delta;
		if (!_activated && _playerInside && (InputMap.HasAction(ActionInteract) ? Input.IsActionJustPressed(ActionInteract) : Input.IsKeyPressed(Key.E)))
		{
			TriggerSwitch();
		}
		QueueRedraw();
	}

	public void TakeDamage(float amount, bool isCrit, Vector2 knockback)
	{
		if (!_activated && amount > 0f)
		{
			TriggerSwitch();
		}
	}

	public void ApplySlow(float factor, float duration) { }

	private void TriggerSwitch()
	{
		if (_activated)
		{
			return;
		}

		_activated = true;
		SoundManager.Instance?.PlayCheckpoint();
		RunManager.Instance?.RegisterSecretFound();
		EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(0f, -26f), "CAVEAU SBLOCCATO!", new Color("#4ef29b"));
		SwitchActivated?.Invoke();
	}

	private void OnBodyEntered(Node2D body) { if (body is CharacterBody2D) _playerInside = true; }
	private void OnBodyExited(Node2D body) { if (body is CharacterBody2D) _playerInside = false; }

	public override void _Draw()
	{
		Color col = _activated ? new Color("#4ef29b") : new Color("#ffbe3b");
		DrawRect(new Rect2(-10f, -10f, 20f, 20f), new Color("#121622"));
		DrawRect(new Rect2(-10f, -10f, 20f, 20f), col, false, 2f);
		DrawCircle(Vector2.Zero, _activated ? 5f : 3.5f + MathF.Sin(_time * 6f) * 1f, col);
	}
}
