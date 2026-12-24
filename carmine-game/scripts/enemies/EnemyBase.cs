using System;
using CarmineGame.Autoload;
using CarmineGame.Combat;
using CarmineGame.Components;
using Godot;

namespace CarmineGame.Enemies;

public enum EnemyArchetype
{
	PatrolShooter,
	HoverFlier,
	Rusher,
	EliteWarden,
	SniperTurret,
	VoidBomber,
	Summoner
}

/// <summary>
/// Procedural roguelike enemy supporting 4 distinct archetypes, Hurtbox (Layer 5),
/// telegraphed attacks, knockback, hit flash, Chrono Shard drops, and EventBus kill integration.
/// </summary>
public partial class EnemyBase : CharacterBody2D, IDamageableEnemy
{
	private const uint WorldLayer = 1u;
	private const uint EnemyBodyLayer = 4u;
	private const uint EnemyHurtboxLayer = 16u;
	private const uint PlayerDetectMask = 1u | 2u;

	private static readonly Color BodyFill = new("#1b1526");
	private static readonly Color ShooterAccent = new("#ff4d6d");
	private static readonly Color FlierAccent = new("#b88cff");
	private static readonly Color RusherAccent = new("#ff8c38");
	private static readonly Color EliteAccent = new("#ffbe3b");
	private static readonly Color SniperAccent = new("#ff2e93");
	private static readonly Color BomberAccent = new("#ff5e1a");
	private static readonly Color SummonerAccent = new("#64dfdf");
	private static readonly Color SlowTint = new("#7ce8ff");
	private static readonly StringName GroupEnemies = new("enemies");
	private static readonly StringName GroupPlayer = new("player");
	private static readonly NodePath VitalityPath = new("VitalityComponent");

	private EnemyArchetype _archetype = EnemyArchetype.PatrolShooter;
	private float _lastDrawnMoveDir;
	private bool _needsRedraw = true;
	private float _maxHp = 32f;
	private float _hp = 32f;
	private float _patrolMinX;
	private float _patrolMaxX;
	private bool _hasPatrolBounds;
	private float _moveDir = 1f;
	private float _moveSpeed = 85f;
	private float _attackCooldown = 1.6f;
	private float _attackTimer = 1.2f;
	private float _telegraphTimer;
	private float _rushTimer;
	private float _flashTimer;
	private float _slowTimer;
	private float _slowFactor = 1.0f;
	private float _time;
	private float _baseHoverY;
	private bool _dead;
	private int _levelScaling = 1;
	private Vector2 _lockedAimDir = Vector2.Right;

	private CharacterBody2D? _target;
	private Node2D? _projectileContainer;
	private Area2D? _hurtbox;
	private Area2D? _contactArea;
	private bool _playerInContact;

	public Node2D EnemyNode => this;
	public bool IsAlive => !_dead;
	public float ContactDamage { get; private set; } = 6f;
	public float HealthRatio => _maxHp > 0f ? Mathf.Clamp(_hp / _maxHp, 0f, 1f) : 0f;
	public Action<Vector2, int>? OnDroppedShards { get; set; }

	public void Configure(
		EnemyArchetype archetype,
		int levelNumber,
		CharacterBody2D? targetPlayer,
		Node2D? projectileContainer)
	{
		_archetype = archetype;
		_levelScaling = Math.Max(1, levelNumber);
		_target = targetPlayer;
		_projectileContainer = projectileContainer;

		float hpMult = 1f + (_levelScaling - 1) * 0.14f;
		switch (_archetype)
		{
			case EnemyArchetype.PatrolShooter:
				_maxHp = 34f * hpMult;
				_moveSpeed = 85f;
				_attackCooldown = 2.0f;
				ContactDamage = 6f;
				break;
			case EnemyArchetype.HoverFlier:
				_maxHp = 28f * hpMult;
				_moveSpeed = 105f;
				_attackCooldown = 2.2f;
				ContactDamage = 6f;
				break;
			case EnemyArchetype.Rusher:
				_maxHp = 40f * hpMult;
				_moveSpeed = 115f;
				_attackCooldown = 1.9f;
				ContactDamage = 8f;
				break;
			case EnemyArchetype.EliteWarden:
				_maxHp = 86f * hpMult;
				_moveSpeed = 72f;
				_attackCooldown = 1.75f;
				ContactDamage = 10f;
				break;
			case EnemyArchetype.SniperTurret:
				_maxHp = 30f * hpMult;
				_moveSpeed = 0f;
				_attackCooldown = 2.6f;
				ContactDamage = 5f;
				break;
			case EnemyArchetype.VoidBomber:
				_maxHp = 26f * hpMult;
				_moveSpeed = 128f;
				_attackCooldown = 2.4f;
				ContactDamage = 10f;
				break;
			case EnemyArchetype.Summoner:
				_maxHp = 48f * hpMult;
				_moveSpeed = 62f;
				_attackCooldown = 2.7f;
				ContactDamage = 6f;
				break;
		}

		_hp = _maxHp;
		_attackTimer = 0.7f + GD.Randf() * 0.9f;
	}

	public void SetupPatrolBounds(float minX, float maxX)
	{
		_patrolMinX = MathF.Min(minX, maxX);
		_patrolMaxX = MathF.Max(minX, maxX);
		_hasPatrolBounds = (_patrolMaxX - _patrolMinX) > 20f;
	}

	public override void _Ready()
	{
		AddToGroup(GroupEnemies);
		CollisionLayer = EnemyBodyLayer;
		CollisionMask = WorldLayer;
		_baseHoverY = Position.Y;

		float halfW = _archetype == EnemyArchetype.EliteWarden ? 16f : 12f;
		float halfH = _archetype == EnemyArchetype.EliteWarden ? 18f : 13f;

		AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(halfW * 2f, halfH * 2f) }
		});

		_hurtbox = new Area2D
		{
			Name = "EnemyHurtbox",
			CollisionLayer = EnemyHurtboxLayer,
			CollisionMask = 0,
			Monitoring = false
		};
		_hurtbox.AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(halfW * 2.2f, halfH * 2.2f) }
		});
		AddChild(_hurtbox);

		_contactArea = new Area2D
		{
			CollisionLayer = 0,
			CollisionMask = PlayerDetectMask,
			Monitorable = false
		};
		_contactArea.AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(halfW * 1.9f, halfH * 1.9f) }
		});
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
			_needsRedraw = true;
		}

		if (_slowTimer > 0f)
		{
			_slowTimer = MathF.Max(0f, _slowTimer - dt);
			if (_slowTimer <= 0f)
			{
				_slowFactor = 1.0f;
				_needsRedraw = true;
			}
		}

		if (_target is null || !IsInstanceValid(_target))
		{
			_target = GetTree()?.GetFirstNodeInGroup(GroupPlayer) as CharacterBody2D;
		}

		float aiDt = dt * _slowFactor;
		if (_archetype is EnemyArchetype.HoverFlier or EnemyArchetype.VoidBomber or EnemyArchetype.Summoner)
		{
			ProcessHoverFlier(aiDt);
		}
		else
		{
			ProcessGroundEnemy(aiDt);
		}

		if (_playerInContact && _target is CharacterBody2d player)
		{
			if (player.IsInvulnerable)
			{
				player.NotifyPerfectDodge(GlobalPosition, GetInstanceId());
			}
			else
			{
				VitalityComponent? vit = player.GetNodeOrNull<VitalityComponent>(VitalityPath);
				if (vit is not null && !vit.IsInvulnerable)
				{
					if (player.TryConsumeKineticShield())
					{
						Velocity = new Vector2(-_moveDir * 160f, -120f);
					}
					else
					{
						vit.TakeDamage(ContactDamage, this);
						SoundManager.Instance?.PlayDamage();
						EventBus.Instance?.EmitWorldPopup(player.GlobalPosition + new Vector2(0f, -24f), $"-{ContactDamage:0}s", ShooterAccent);
					}
				}
			}
		}

		if (_needsRedraw || _telegraphTimer > 0f || _archetype == EnemyArchetype.EliteWarden || !Mathf.IsEqualApprox(_lastDrawnMoveDir, _moveDir))
		{
			_needsRedraw = false;
			_lastDrawnMoveDir = _moveDir;
			QueueRedraw();
		}
	}

	private void ProcessHoverFlier(float dt)
	{
		Vector2 vel = Velocity;
		float desiredX = _moveDir * _moveSpeed;
		if (_archetype == EnemyArchetype.VoidBomber && _target is not null && IsInstanceValid(_target))
		{
			Vector2 toTarget = _target.GlobalPosition + new Vector2(0f, -14f) - GlobalPosition;
			float distSq = toTarget.LengthSquared();
			if (distSq < 420f * 420f && distSq > 9f)
			{
				Vector2 dir = toTarget.Normalized();
				vel = vel.Lerp(dir * _moveSpeed, Mathf.Clamp(dt * 3.5f, 0f, 1f));
				_moveDir = dir.X >= 0f ? 1f : -1f;
				Velocity = vel;
				MoveAndSlide();
				if (distSq < 54f * 54f)
				{
					FireRadialBurst(6, 240f);
					Die(0f);
				}
				return;
			}
		}

		if (_hasPatrolBounds)
		{
			if (GlobalPosition.X <= _patrolMinX) _moveDir = 1f;
			else if (GlobalPosition.X >= _patrolMaxX) _moveDir = -1f;
			desiredX = _moveDir * _moveSpeed;
		}

		vel.X = Mathf.MoveToward(vel.X, desiredX, 320f * dt);
		float targetY = _baseHoverY + Mathf.Sin(_time * 2.8f) * 14f;
		vel.Y = (targetY - Position.Y) * 6f;
		Velocity = vel;
		MoveAndSlide();

		UpdateRangedAttack(dt, burstCount: _archetype == EnemyArchetype.Summoner ? 1 : 2);
	}

	private void ProcessGroundEnemy(float dt)
	{
		Vector2 vel = Velocity;
		if (!IsOnFloor())
		{
			vel += GetGravity() * dt;
		}

		if (_rushTimer > 0f)
		{
			_rushTimer -= dt;
			vel.X = _moveDir * (_moveSpeed * 3.1f);
			if (_hasPatrolBounds && (GlobalPosition.X <= _patrolMinX || GlobalPosition.X >= _patrolMaxX))
			{
				_rushTimer = 0f;
			}
		}
		else if (_telegraphTimer > 0f)
		{
			_telegraphTimer -= dt;
			vel.X = Mathf.MoveToward(vel.X, 0f, 900f * dt);
			if (_telegraphTimer <= 0f)
			{
				if (_archetype == EnemyArchetype.Rusher)
				{
					_rushTimer = 0.42f;
				}
				else if (_archetype == EnemyArchetype.EliteWarden)
				{
					FireFanShots(3, 0.24f);
				}
				else if (_archetype == EnemyArchetype.SniperTurret)
				{
					FireFanShots(1, 0f, speedOverride: 620f, dmgOverride: 10f);
				}
				else
				{
					FireFanShots(1, 0f);
				}
			}
		}
		else
		{
			if (_hasPatrolBounds)
			{
				if (GlobalPosition.X <= _patrolMinX + 4f) _moveDir = 1f;
				else if (GlobalPosition.X >= _patrolMaxX - 4f) _moveDir = -1f;
			}
			else if (IsOnWall())
			{
				_moveDir = -_moveDir;
			}

			vel.X = Mathf.MoveToward(vel.X, _moveDir * _moveSpeed, 460f * dt);

			if (_target is not null && IsInstanceValid(_target))
			{
				float distSq = _target.GlobalPosition.DistanceSquaredTo(GlobalPosition);
				float maxRange = _archetype == EnemyArchetype.Rusher ? 340f : (_archetype == EnemyArchetype.SniperTurret ? 640f : 480f);
				if (distSq <= maxRange * maxRange)
				{
					_attackTimer -= dt;
					if (_attackTimer <= 0f)
					{
						_attackTimer = _attackCooldown;
						_telegraphTimer = _archetype == EnemyArchetype.Rusher ? 0.38f : (_archetype == EnemyArchetype.SniperTurret ? 0.68f : 0.42f);
						Vector2 aimOrigin = GlobalPosition;
						Vector2 targetCenter = _target.GlobalPosition + new Vector2(0f, -12f);
						_lockedAimDir = (targetCenter - aimOrigin).Normalized();
						if (_lockedAimDir.LengthSquared() < 0.01f)
						{
							_lockedAimDir = new Vector2(_moveDir, 0f);
						}

						_moveDir = _lockedAimDir.X >= 0f ? 1f : -1f;
					}
				}
			}
		}

		Velocity = vel;
		MoveAndSlide();
	}

	private void UpdateRangedAttack(float dt, int burstCount)
	{
		if (_target is null || !IsInstanceValid(_target))
		{
			return;
		}

		if (_telegraphTimer > 0f)
		{
			_telegraphTimer -= dt;
			if (_telegraphTimer <= 0f)
			{
				if (_archetype == EnemyArchetype.Summoner)
				{
					FireHomingOrb();
				}
				else
				{
					FireFanShots(burstCount, 0.18f);
				}
			}

			return;
		}

		if (_target.GlobalPosition.DistanceSquaredTo(GlobalPosition) <= 520f * 520f)
		{
			_attackTimer -= dt;
			if (_attackTimer <= 0f)
			{
				_attackTimer = _attackCooldown;
				_telegraphTimer = 0.42f;
				_lockedAimDir = (_target.GlobalPosition - GlobalPosition).Normalized();
			}
		}
	}

	private void FireFanShots(int count, float spreadAngle, float speedOverride = -1f, float dmgOverride = -1f)
	{
		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;

		float baseAngle = _lockedAimDir.Angle();
		float start = -spreadAngle * (count - 1) * 0.5f;
		float speed = speedOverride > 0f ? speedOverride : (_archetype == EnemyArchetype.EliteWarden ? 350f : 300f);
		float dmg = dmgOverride > 0f ? dmgOverride : (_archetype == EnemyArchetype.EliteWarden ? 9f : 6f);
		Color col = GetAccentColor();

		for (int i = 0; i < count; i++)
		{
			Vector2 dir = Vector2.FromAngle(baseAngle + start + i * spreadAngle);
			var proj = new Projectile();
			proj.Setup(
				GlobalPosition + dir * 16f,
				dir * speed,
				dmg,
				isPlayerProjectile: false,
				color: col,
				radius: _archetype == EnemyArchetype.SniperTurret ? 4.5f : 5f,
				lifetime: 3.0f);
			parent.AddChild(proj);
		}
	}

	private void FireHomingOrb()
	{
		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;

		Vector2 dir = _lockedAimDir.LengthSquared() > 0.01f ? _lockedAimDir : Vector2.Left;
		var proj = new Projectile();
		proj.Setup(
			GlobalPosition + dir * 16f,
			dir * 220f,
			7f,
			isPlayerProjectile: false,
			color: SummonerAccent,
			radius: 6f,
			lifetime: 3.2f,
			homingStrength: 2.2f,
			homingTarget: _target);
		parent.AddChild(proj);
	}

	private void FireRadialBurst(int count, float speed)
	{
		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;

		for (int i = 0; i < count; i++)
		{
			Vector2 dir = Vector2.FromAngle(i * (Mathf.Tau / count));
			var proj = new Projectile();
			proj.Setup(GlobalPosition + dir * 14f, dir * speed, 7f, false, BomberAccent, 5.5f, 2.2f);
			parent.AddChild(proj);
		}
	}

	public void ApplySlow(float factor, float duration)
	{
		if (_dead)
		{
			return;
		}

		_slowFactor = Mathf.Min(_slowFactor, Mathf.Clamp(factor, 0.25f, 1.0f));
		_slowTimer = Mathf.Max(_slowTimer, duration);
		_needsRedraw = true;
	}

	public void TakeDamage(float amount, bool isCrit, Vector2 knockback)
	{
		if (_dead || amount <= 0f)
		{
			return;
		}

		_hp -= amount;
		_flashTimer = 0.10f;
		_needsRedraw = true;
		Velocity += knockback * (_archetype == EnemyArchetype.EliteWarden ? 0.35f : 0.75f);
		EventBus.Instance?.EmitDamageDealt(GlobalPosition + new Vector2(0f, -20f), amount, isCrit);

		if (_hp <= 0f)
		{
			Die(MathF.Max(0f, -_hp));
		}
	}

	private void Die(float overkillDamage)
	{
		if (_dead)
		{
			return;
		}

		_dead = true;
		SoundManager.Instance?.PlayEnemyKill();
		EventBus.Instance?.EmitEnemyKilled(this, GlobalPosition, overkillDamage);

		int shardDrop = _archetype == EnemyArchetype.EliteWarden ? 5 : (_archetype is EnemyArchetype.Rusher or EnemyArchetype.Summoner ? 2 : 1);
		if (RunManager.Instance is not null && RunManager.Instance.HasRelic("executioner_edge"))
		{
			shardDrop += 1;
		}
		if (RunManager.Instance is not null && RunManager.Instance.HasRelic("chrono_magnet") && GD.Randf() < 0.45f)
		{
			shardDrop += 1;
		}
		OnDroppedShards?.Invoke(GlobalPosition, shardDrop);

		if (_archetype == EnemyArchetype.VoidBomber)
		{
			FireRadialBurst(6, 220f);
		}

		Node? parent = GetParent();
		if (parent is not null && IsInstanceValid(parent))
		{
			var burst = new CpuParticles2D
			{
				Position = Position,
				Emitting = true,
				OneShot = true,
				Explosiveness = 1f,
				Amount = _archetype == EnemyArchetype.EliteWarden ? 24 : 14,
				Lifetime = 0.4f,
				Spread = 180f,
				InitialVelocityMin = 60f,
				InitialVelocityMax = 180f,
				Gravity = new Vector2(0f, 220f),
				ScaleAmountMin = 2.5f,
				ScaleAmountMax = 5f,
				Color = GetAccentColor(),
				ZIndex = 6
			};
			parent.AddChild(burst);
			burst.Finished += burst.QueueFree;
		}

		QueueFree();
	}

	private void OnContactEntered(Node2D body)
	{
		if (body is CharacterBody2d)
		{
			_playerInContact = true;
		}
	}

	private void OnContactExited(Node2D body)
	{
		if (body is CharacterBody2d)
		{
			_playerInContact = false;
		}
	}

	private Color GetAccentColor() => _archetype switch
	{
		EnemyArchetype.HoverFlier => FlierAccent,
		EnemyArchetype.Rusher => RusherAccent,
		EnemyArchetype.EliteWarden => EliteAccent,
		EnemyArchetype.SniperTurret => SniperAccent,
		EnemyArchetype.VoidBomber => BomberAccent,
		EnemyArchetype.Summoner => SummonerAccent,
		_ => ShooterAccent
	};

	public override void _Draw()
	{
		Color baseAccent = _slowTimer > 0f ? SlowTint : GetAccentColor();
		Color accent = _flashTimer > 0f ? Colors.White : baseAccent;
		Color fill = _flashTimer > 0f ? Colors.White : BodyFill;

		if (_archetype is EnemyArchetype.HoverFlier or EnemyArchetype.VoidBomber or EnemyArchetype.Summoner)
		{
			float r = _archetype == EnemyArchetype.Summoner ? 14f : 12f;
			DrawCircle(Vector2.Zero, r, fill);
			DrawArc(Vector2.Zero, r, 0f, Mathf.Tau, 18, accent, 2f);
			if (_archetype == EnemyArchetype.VoidBomber)
			{
				DrawArc(Vector2.Zero, r + 4f + Mathf.Sin(_time * 10f) * 2f, 0f, Mathf.Tau, 12, new Color(accent, 0.55f), 1.5f);
			}
			else if (_archetype == EnemyArchetype.Summoner)
			{
				DrawArc(Vector2.Zero, r + 6f, _time * 2f, _time * 2f + Mathf.Pi * 1.1f, 14, accent, 1.8f);
			}
			DrawCircle(new Vector2(_moveDir * 4f, 0f), 3.5f, accent);
		}
		else if (_archetype == EnemyArchetype.SniperTurret)
		{
			DrawRect(new Rect2(-12f, -12f, 24f, 24f), fill);
			DrawRect(new Rect2(-12f, -12f, 24f, 24f), accent, false, 2f);
			DrawLine(Vector2.Zero, _lockedAimDir * 16f, accent, 3f);
			DrawCircle(Vector2.Zero, 4f, accent);
		}
		else if (_archetype == EnemyArchetype.EliteWarden)
		{
			DrawRect(new Rect2(-15f, -17f, 30f, 34f), fill);
			DrawRect(new Rect2(-15f, -17f, 30f, 34f), accent, false, 2.2f);
			DrawArc(Vector2.Zero, 22f, _time * 2.5f, _time * 2.5f + Mathf.Pi * 1.2f, 16, new Color(accent, 0.7f), 2f);
			DrawCircle(new Vector2(_moveDir * 5f, -3f), 4f, accent);
		}
		else
		{
			DrawRect(new Rect2(-11f, -12f, 22f, 24f), fill);
			DrawRect(new Rect2(-11f, -12f, 22f, 24f), accent, false, 2f);
			DrawCircle(new Vector2(_moveDir * 4f, -3f), 3.2f, accent);
		}

		// Telegraph indicator
		if (_telegraphTimer > 0f)
		{
			if (_archetype == EnemyArchetype.Rusher)
			{
				DrawLine(Vector2.Zero, new Vector2(_moveDir * 95f, 0f), new Color(accent, 0.65f), 2f);
			}
			else if (_archetype == EnemyArchetype.SniperTurret)
			{
				DrawLine(Vector2.Zero, _lockedAimDir * 420f, new Color(accent, 0.75f), 1.8f);
			}
			else
			{
				DrawLine(Vector2.Zero, _lockedAimDir * 85f, new Color(accent, 0.5f), 1.5f);
			}
		}

		// Health bar above enemy when damaged
		if (_hp < _maxHp)
		{
			float ratio = Mathf.Clamp(_hp / _maxHp, 0f, 1f);
			DrawRect(new Rect2(-14f, -22f, 28f, 3.5f), new Color(0.05f, 0.05f, 0.08f, 0.85f));
			DrawRect(new Rect2(-14f, -22f, 28f * ratio, 3.5f), accent);
		}
	}
}
