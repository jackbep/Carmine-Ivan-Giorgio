using System;
using CarmineGame.Autoload;
using CarmineGame.Combat;
using CarmineGame.Components;
using Godot;

namespace CarmineGame.Enemies;

/// <summary>
/// Multi-phase Boss encounter ("ARCONTE DEL VUOTO") appearing every 4 levels.
/// Features radial bullet rings, aimed snipes, arena dashes, and phase-2 enrage.
/// </summary>
public partial class VoidBoss : CharacterBody2D, IDamageableEnemy
{
	private const uint WorldLayer = 1u;
	private const uint EnemyBodyLayer = 4u;
	private const uint EnemyHurtboxLayer = 16u;
	private const uint PlayerDetectMask = 1u | 2u;

	private static readonly Color BossColor = new("#ff3b5c");
	private static readonly Color Phase2Color = new("#ffbe3b");
	private static readonly Color BossFill = new("#150b18");
	private static readonly StringName GroupEnemies = new("enemies");
	private static readonly StringName GroupPlayer = new("player");
	private static readonly NodePath VitalityPath = new("VitalityComponent");

	private enum BossPattern
	{
		HoverAimedBurst,
		RadialRing,
		DashCharge
	}

	private float _maxHp = 520f;
	private float _hp = 520f;
	private float _arenaMinX;
	private float _arenaMaxX;
	private float _arenaFloorY;
	private int _levelScaling = 1;
	private float _time;
	private float _flashTimer;
	private float _slowTimer;
	private float _slowFactor = 1.0f;
	private float _patternTimer = 1.4f;
	private float _subBurstTimer;
	private int _burstsRemaining;
	private BossPattern _pattern = BossPattern.HoverAimedBurst;
	private float _dashTargetX;
	private bool _isDashing;
	private bool _isPhase2;
	private bool _dead;

	private CharacterBody2D? _target;
	private Node2D? _projectileContainer;
	private Area2D? _hurtbox;
	private Area2D? _contactArea;
	private bool _playerInContact;

	public Node2D EnemyNode => this;
	public bool IsAlive => !_dead;
	public float ContactDamage => 12f;
	public float HealthRatio => HpRatio;
	public float HpRatio => _maxHp > 0f ? Mathf.Clamp(_hp / _maxHp, 0f, 1f) : 0f;
	public bool IsPhase2 => _isPhase2;

	public event Action<Vector2>? BossDefeated;
	public event Action<float, float>? HealthChanged;
	public Action<Vector2, int>? OnDroppedShards { get; set; }

	public void Configure(
		int levelNumber,
		float arenaMinX,
		float arenaMaxX,
		float arenaFloorY,
		CharacterBody2D? target,
		Node2D? projectileContainer)
	{
		_levelScaling = Math.Max(1, levelNumber);
		_arenaMinX = arenaMinX;
		_arenaMaxX = arenaMaxX;
		_arenaFloorY = arenaFloorY;
		_target = target;
		_projectileContainer = projectileContainer;

		_maxHp = 460f + (_levelScaling / 4) * 240f;
		_hp = _maxHp;
		HealthChanged?.Invoke(_hp, _maxHp);
	}

	public override void _Ready()
	{
		AddToGroup(GroupEnemies);
		CollisionLayer = EnemyBodyLayer;
		CollisionMask = WorldLayer;

		AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 28f } });

		_hurtbox = new Area2D
		{
			Name = "BossHurtbox",
			CollisionLayer = EnemyHurtboxLayer,
			CollisionMask = 0,
			Monitoring = false
		};
		_hurtbox.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 34f } });
		AddChild(_hurtbox);

		_contactArea = new Area2D
		{
			CollisionLayer = 0,
			CollisionMask = PlayerDetectMask,
			Monitorable = false
		};
		_contactArea.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 30f } });
		_contactArea.BodyEntered += OnContactEntered;
		_contactArea.BodyExited += OnContactExited;
		AddChild(_contactArea);
	}

	public override void _ExitTree()
	{
		if (_contactArea is not null && IsInstanceValid(_contactArea))
		{
			_contactArea.BodyEntered -= OnContactEntered;
			_contactArea.BodyExited -= OnContactExited;
		}

		BossDefeated = null;
		HealthChanged = null;
		OnDroppedShards = null;
		_target = null;
		_projectileContainer = null;
	}

	public override void _PhysicsProcess(double delta)
	{
		if (_dead)
		{
			return;
		}

		float dt = (float)delta;
		_time += dt;
		if (_flashTimer > 0f)
		{
			_flashTimer = MathF.Max(0f, _flashTimer - dt);
		}

		if (_slowTimer > 0f)
		{
			_slowTimer = MathF.Max(0f, _slowTimer - dt);
			if (_slowTimer <= 0f)
			{
				_slowFactor = 1.0f;
			}
		}

		if (!_isPhase2 && _hp <= _maxHp * 0.5f)
		{
			_isPhase2 = true;
			SoundManager.Instance?.PlayBossWarning();
			EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(0f, -44f), "FASE 2: FURIA!", Phase2Color);
			FireRadialRing(_isPhase2 ? 14 : 10, 290f);
		}

		if (_target is null || !IsInstanceValid(_target))
		{
			_target = GetTree()?.GetFirstNodeInGroup(GroupPlayer) as CharacterBody2D;
		}

		ProcessBossAi(dt * _slowFactor);
		CheckContactDamage();
		QueueRedraw();
	}

	public void ApplySlow(float factor, float duration)
	{
		if (_dead)
		{
			return;
		}

		_slowFactor = Mathf.Min(_slowFactor, Mathf.Clamp(factor, 0.55f, 1.0f));
		_slowTimer = Mathf.Max(_slowTimer, duration * 0.6f);
	}

	private void ProcessBossAi(float dt)
	{
		float speedScale = _isPhase2 ? 1.32f : 1.0f;
		float midX = (_arenaMinX + _arenaMaxX) * 0.5f;
		float halfSpan = MathF.Max(80f, (_arenaMaxX - _arenaMinX) * 0.36f);

		if (_isDashing)
		{
			float dir = Mathf.Sign(_dashTargetX - Position.X);
			Velocity = new Vector2(dir * 520f * speedScale, 0f);
			MoveAndSlide();
			if (MathF.Abs(Position.X - _dashTargetX) < 28f || IsOnWall())
			{
				_isDashing = false;
				FireRadialRing(_isPhase2 ? 10 : 6, 260f);
				_patternTimer = _isPhase2 ? 1.05f : 1.4f;
			}

			return;
		}

		float targetX = midX + Mathf.Sin(_time * 1.15f * speedScale) * halfSpan;
		float targetY = _arenaFloorY - 120f + Mathf.Cos(_time * 2.1f) * 32f;
		Velocity = new Vector2((targetX - Position.X) * 3.2f, (targetY - Position.Y) * 3.5f);
		MoveAndSlide();

		if (_burstsRemaining > 0)
		{
			_subBurstTimer -= dt;
			if (_subBurstTimer <= 0f)
			{
				_burstsRemaining--;
				_subBurstTimer = _isPhase2 ? 0.22f : 0.30f;
				FireAimedSpread(_isPhase2 ? 3 : 2, 0.22f);
			}

			return;
		}

		_patternTimer -= dt;
		if (_patternTimer <= 0f)
		{
			_pattern = (BossPattern)(((int)_pattern + 1) % 3);
			switch (_pattern)
			{
				case BossPattern.HoverAimedBurst:
					_burstsRemaining = _isPhase2 ? 4 : 3;
					_subBurstTimer = 0.05f;
					_patternTimer = _isPhase2 ? 1.5f : 2.1f;
					break;
				case BossPattern.RadialRing:
					FireRadialRing(_isPhase2 ? 14 : 10, _isPhase2 ? 310f : 260f);
					_patternTimer = _isPhase2 ? 1.35f : 1.85f;
					break;
				case BossPattern.DashCharge:
					_isDashing = true;
					_dashTargetX = Position.X < midX ? midX + halfSpan : midX - halfSpan;
					SoundManager.Instance?.PlayDash(true);
					break;
			}
		}
	}

	private void FireAimedSpread(int count, float spread)
	{
		if (_target is null || !IsInstanceValid(_target))
		{
			return;
		}

		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;

		Vector2 dir = (_target.GlobalPosition - GlobalPosition).Normalized();
		float baseAngle = dir.Angle();
		float start = -spread * (count - 1) * 0.5f;
		Color col = _isPhase2 ? Phase2Color : BossColor;

		for (int i = 0; i < count; i++)
		{
			Vector2 shotDir = Vector2.FromAngle(baseAngle + start + i * spread);
			var proj = new Projectile();
			proj.Setup(GlobalPosition + shotDir * 28f, shotDir * 340f, 9f, false, col, 6.5f, 3.2f);
			parent.AddChild(proj);
		}
	}

	private void FireRadialRing(int count, float speed)
	{
		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;

		Color col = _isPhase2 ? Phase2Color : BossColor;
		float offset = _time * 0.7f;
		for (int i = 0; i < count; i++)
		{
			float a = offset + (Mathf.Tau / count) * i;
			Vector2 dir = Vector2.FromAngle(a);
			var proj = new Projectile();
			proj.Setup(GlobalPosition + dir * 24f, dir * speed, 8f, false, col, 6f, 3.4f);
			parent.AddChild(proj);
		}
	}

	private void CheckContactDamage()
	{
		if (!_playerInContact || _target is not CharacterBody2d player)
		{
			return;
		}

		if (player.IsInvulnerable)
		{
			player.NotifyPerfectDodge(GlobalPosition, GetInstanceId());
			return;
		}

		VitalityComponent? vit = player.GetNodeOrNull<VitalityComponent>(VitalityPath);
		if (vit is not null && !vit.IsInvulnerable)
		{
			if (!player.TryConsumeKineticShield())
			{
				vit.TakeDamage(ContactDamage, this);
				SoundManager.Instance?.PlayDamage();
				EventBus.Instance?.EmitWorldPopup(player.GlobalPosition + new Vector2(0f, -26f), $"-{ContactDamage:0}s", BossColor);
			}
		}
	}

	public void TakeDamage(float amount, bool isCrit, Vector2 knockback)
	{
		if (_dead || amount <= 0f)
		{
			return;
		}

		_hp = MathF.Max(0f, _hp - amount);
		_flashTimer = 0.08f;
		HealthChanged?.Invoke(_hp, _maxHp);
		EventBus.Instance?.EmitDamageDealt(GlobalPosition + new Vector2((float)GD.RandRange(-14, 14), -36f), amount, isCrit);

		if (_hp <= 0f)
		{
			Die();
		}
	}

	private void Die()
	{
		if (_dead)
		{
			return;
		}

		_dead = true;
		SoundManager.Instance?.PlayExplosion();
		RunManager.Instance?.RegisterBossDefeated();
		EventBus.Instance?.EmitEnemyKilled(this, GlobalPosition, 0f);
		OnDroppedShards?.Invoke(GlobalPosition, 16);

		Node? parent = GetParent();
		if (parent is not null && IsInstanceValid(parent))
		{
			var burst = new CpuParticles2D
			{
				Position = Position,
				Emitting = true,
				OneShot = true,
				Explosiveness = 1f,
				Amount = 44,
				Lifetime = 0.65f,
				Spread = 180f,
				InitialVelocityMin = 90f,
				InitialVelocityMax = 280f,
				ScaleAmountMin = 3.5f,
				ScaleAmountMax = 7f,
				Color = Phase2Color,
				ZIndex = 9
			};
			parent.AddChild(burst);
			burst.Finished += burst.QueueFree;
		}

		BossDefeated?.Invoke(GlobalPosition);
		QueueFree();
	}

	private void OnContactEntered(Node2D body)
	{
		if (body is CharacterBody2d) _playerInContact = true;
	}

	private void OnContactExited(Node2D body)
	{
		if (body is CharacterBody2d) _playerInContact = false;
	}

	public override void _Draw()
	{
		Color accent = _flashTimer > 0f ? Colors.White : (_isPhase2 ? Phase2Color : BossColor);
		Color fill = _flashTimer > 0f ? Colors.White : BossFill;

		DrawCircle(Vector2.Zero, 34f, new Color(accent, 0.16f));
		DrawCircle(Vector2.Zero, 26f, fill);
		DrawArc(Vector2.Zero, 26f, 0f, Mathf.Tau, 28, accent, 3f);

		for (int i = 0; i < 4; i++)
		{
			float a = _time * (_isPhase2 ? 2.8f : 1.6f) + i * (Mathf.Pi * 0.5f);
			Vector2 p = Vector2.FromAngle(a) * 34f;
			DrawCircle(p, 5f, accent);
		}

		DrawCircle(Vector2.Zero, 9f, accent);
		DrawCircle(Vector2.Zero, 4f, Colors.White);
	}
}
