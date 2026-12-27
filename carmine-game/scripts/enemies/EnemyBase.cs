using System;
using CarmineGame.Autoload;
using CarmineGame.Combat;
using CarmineGame.Components;
using Godot;

namespace CarmineGame.Enemies;

public enum EnemyArchetype
{
	PatrolShooter,   // 1. Sentinella
	HoverFlier,      // 2. Drone Orbitale
	Rusher,          // 3. Assaltatore Lama
	EliteWarden,     // 4. Guardiano Pesante
	SniperTurret,    // 5. Cecchino (telemetria 0.8s)
	VoidBomber,      // 6. Muta-Spettro / Kamikaze Chrono
	Summoner,        // 7. Evocatore
	CeilingTurret,   // 8. Torretta rotante 3-ventaglio
	MortarUnit,      // 9. Mortaiere parabolico
	ShieldBearer,    // 10. Scudiero Direzionale
	JumperHunter,    // 11. Cacciatore Saltatore
	FanTurret,       // 12. Torretta a Ventaglio
	MineDrone,       // 13. Drone Bombardiere
	Splitter         // 14. Divisore Chrono
}

public enum EliteModifier
{
	None,
	Overcharged,     // ⚡ Spara più veloce
	Cryo,            // ❄ Proiettili radiali alla morte
	Regenerating,    // ✚ Rigenera HP se non colpito
	Teleporting      // ◈ Si teletrasporta periodicamente
}

/// <summary>
/// Procedural roguelike enemy supporting 10 distinct bestiary archetypes, 4 Elite modifiers,
/// Hurtbox (Layer 5), telegraphed attacks, directional shields, knockback, hit flash,
/// Chrono Shard drops, and EventBus kill integration.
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
	private static readonly Color TurretAccent = new("#38f2ff");
	private static readonly Color MortarAccent = new("#ffb703");
	private static readonly Color ShieldAccent = new("#4ef29b");
	private static readonly Color JumperAccent = new("#ff5cf4");
	private static readonly Color FanAccent = new("#00f5d4");
	private static readonly Color MineDroneAccent = new("#ff9f1c");
	private static readonly Color SplitterAccent = new("#c77dff");
	private static readonly Color SlowTint = new("#7ce8ff");
	private static readonly StringName GroupEnemies = new("enemies");
	private static readonly StringName GroupPlayer = new("player");
	private static readonly NodePath VitalityPath = new("VitalityComponent");

	private EnemyArchetype _archetype = EnemyArchetype.PatrolShooter;
	private EliteModifier _eliteMod = EliteModifier.None;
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
	private float _sinceDamagedTimer;
	private float _teleportTimer = 3.2f;
	private float _kamikazeFuse = -1f;
	private bool _kamikazeDetonated;
	private float _turretAngle;
	private Vector2 _mortarTargetWorld;
	private bool _hasMortarTelegraph;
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
	public EliteModifier EliteType => _eliteMod;
	public Action<Vector2, int>? OnDroppedShards { get; set; }

	public void Configure(
		EnemyArchetype archetype,
		int levelNumber,
		CharacterBody2D? targetPlayer,
		Node2D? projectileContainer,
		EliteModifier eliteMod = EliteModifier.None)
	{
		_archetype = archetype;
		_eliteMod = eliteMod;
		_levelScaling = Math.Max(1, levelNumber);
		_target = targetPlayer;
		_projectileContainer = projectileContainer;

		DifficultyTier diff = RunManager.Instance?.ActiveDifficulty ?? DifficultyTier.Standard;
		DifficultyProfile profile = SaveManager.GetDifficultyProfile(diff);

		float hpMult = (1f + (_levelScaling - 1) * 0.14f) * profile.EnemyHpScale * (eliteMod != EliteModifier.None ? 1.75f : 0.62f);
		float spdScale = profile.EnemySpeedScale;

		switch (_archetype)
		{
			case EnemyArchetype.PatrolShooter:
				_maxHp = 34f * hpMult;
				_moveSpeed = 85f * spdScale;
				_attackCooldown = 2.0f;
				ContactDamage = 6f;
				break;
			case EnemyArchetype.HoverFlier:
				_maxHp = 28f * hpMult;
				_moveSpeed = 108f * spdScale;
				_attackCooldown = 2.1f;
				ContactDamage = 6f;
				break;
			case EnemyArchetype.Rusher:
				_maxHp = 40f * hpMult;
				_moveSpeed = 120f * spdScale;
				_attackCooldown = 1.85f;
				ContactDamage = 8f;
				break;
			case EnemyArchetype.EliteWarden:
				_maxHp = 86f * hpMult;
				_moveSpeed = 72f * spdScale;
				_attackCooldown = 1.7f;
				ContactDamage = 10f;
				break;
			case EnemyArchetype.SniperTurret:
				_maxHp = 30f * hpMult;
				_moveSpeed = 0f;
				_attackCooldown = 2.7f;
				ContactDamage = 5f;
				break;
			case EnemyArchetype.VoidBomber:
				_maxHp = 28f * hpMult;
				_moveSpeed = 132f * spdScale;
				_attackCooldown = 2.4f;
				ContactDamage = 10f;
				break;
			case EnemyArchetype.Summoner:
				_maxHp = 48f * hpMult;
				_moveSpeed = 62f * spdScale;
				_attackCooldown = 2.6f;
				ContactDamage = 6f;
				break;
			case EnemyArchetype.CeilingTurret:
				_maxHp = 36f * hpMult;
				_moveSpeed = 0f;
				_attackCooldown = 1.9f;
				ContactDamage = 5f;
				break;
			case EnemyArchetype.MortarUnit:
				_maxHp = 44f * hpMult;
				_moveSpeed = 48f * spdScale;
				_attackCooldown = 2.5f;
				ContactDamage = 6f;
				break;
			case EnemyArchetype.ShieldBearer:
				_maxHp = 52f * hpMult;
				_moveSpeed = 78f * spdScale;
				_attackCooldown = 2.2f;
				ContactDamage = 8f;
				break;
			case EnemyArchetype.JumperHunter:
				_maxHp = 36f * hpMult;
				_moveSpeed = 125f * spdScale;
				_attackCooldown = 1.8f;
				ContactDamage = 8f;
				break;
			case EnemyArchetype.FanTurret:
				_maxHp = 38f * hpMult;
				_moveSpeed = 0f;
				_attackCooldown = 2.1f;
				ContactDamage = 5f;
				break;
			case EnemyArchetype.MineDrone:
				_maxHp = 34f * hpMult;
				_moveSpeed = 95f * spdScale;
				_attackCooldown = 2.2f;
				ContactDamage = 6f;
				break;
			case EnemyArchetype.Splitter:
				_maxHp = 44f * hpMult;
				_moveSpeed = 92f * spdScale;
				_attackCooldown = 2.3f;
				ContactDamage = 7f;
				break;
		}

		if (_eliteMod == EliteModifier.Overcharged)
		{
			_attackCooldown *= 0.68f;
			_moveSpeed *= 1.15f;
		}

		// One-shot normal enemies, 2-hit Elites
		_maxHp = eliteMod != EliteModifier.None ? 2.0f : 1.0f;
		_hp = _maxHp;
		_attackTimer = 0.7f + GD.Randf() * 0.9f;
	}

	public float VisualHalfWidth => (_archetype is EnemyArchetype.EliteWarden or EnemyArchetype.ShieldBearer ? 15f : 12f) * (_eliteMod != EliteModifier.None ? 1.55f : 1.42f);
	public float VisualHalfHeight => (_archetype is EnemyArchetype.EliteWarden or EnemyArchetype.ShieldBearer ? 17f : 13f) * (_eliteMod != EliteModifier.None ? 1.55f : 1.42f);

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

		float scaleFactor = _eliteMod != EliteModifier.None ? 1.55f : 1.42f;
		Scale = new Vector2(scaleFactor, scaleFactor);

		float halfW = _archetype is EnemyArchetype.EliteWarden or EnemyArchetype.ShieldBearer ? 15f : 12f;
		float halfH = _archetype is EnemyArchetype.EliteWarden or EnemyArchetype.ShieldBearer ? 17f : 13f;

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

		float worldScale = RunManager.Instance?.WorldTimeScale ?? 1.0f;
		float dt = (float)delta * worldScale;
		_time += dt;
		_sinceDamagedTimer += dt;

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

		if (_eliteMod == EliteModifier.Regenerating && _sinceDamagedTimer > 2.5f && _hp < _maxHp)
		{
			_hp = MathF.Min(_maxHp, _hp + 4.5f * dt);
			_needsRedraw = true;
		}

		if (_eliteMod == EliteModifier.Teleporting)
		{
			_teleportTimer -= dt * _slowFactor;
			if (_teleportTimer <= 0f)
			{
				_teleportTimer = 3.5f;
				TryEliteTeleport();
			}
		}

		if (_target is null || !IsInstanceValid(_target))
		{
			_target = GetTree()?.GetFirstNodeInGroup(GroupPlayer) as CharacterBody2D;
		}

		float aiDt = dt * _slowFactor;
		if (_archetype is EnemyArchetype.HoverFlier or EnemyArchetype.VoidBomber or EnemyArchetype.Summoner or EnemyArchetype.MineDrone)
		{
			ProcessHoverFlier(aiDt);
		}
		else if (_archetype is EnemyArchetype.CeilingTurret or EnemyArchetype.FanTurret)
		{
			ProcessCeilingTurret(aiDt);
		}
		else
		{
			ProcessGroundEnemy(aiDt);
		}

		CheckContactDamage();

		if (_needsRedraw || _telegraphTimer > 0f || _kamikazeFuse >= 0f || _hasMortarTelegraph
			|| _archetype is EnemyArchetype.EliteWarden or EnemyArchetype.CeilingTurret or EnemyArchetype.ShieldBearer
			|| _eliteMod != EliteModifier.None || !Mathf.IsEqualApprox(_lastDrawnMoveDir, _moveDir))
		{
			_needsRedraw = false;
			_lastDrawnMoveDir = _moveDir;
			QueueRedraw();
		}
	}

	private void TryEliteTeleport()
	{
		if (!_hasPatrolBounds)
		{
			return;
		}

		float targetX = Mathf.Lerp(_patrolMinX + 18f, _patrolMaxX - 18f, GD.Randf());
		GlobalPosition = new Vector2(targetX, GlobalPosition.Y);
		EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(0f, -24f), "◈ BLINK", new Color("#b88cff"));
		_needsRedraw = true;
	}

	private void ProcessCeilingTurret(float dt)
	{
		_turretAngle += dt * 1.4f;
		if (_target is not null && IsInstanceValid(_target))
		{
			_lockedAimDir = (_target.GlobalPosition + new Vector2(0f, -12f) - GlobalPosition).Normalized();
			if (_target.GlobalPosition.DistanceSquaredTo(GlobalPosition) <= 560f * 560f)
			{
				if (_telegraphTimer > 0f)
				{
					_telegraphTimer -= dt;
					if (_telegraphTimer <= 0f)
					{
						int shots = _eliteMod == EliteModifier.Overcharged ? 5 : 3;
						FireFanShots(shots, 0.25f, speedOverride: 290f);
					}
				}
				else
				{
					_attackTimer -= dt;
					if (_attackTimer <= 0f)
					{
						_attackTimer = _attackCooldown;
						_telegraphTimer = 0.42f;
					}
				}
			}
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

			if (_kamikazeFuse >= 0f)
			{
				_kamikazeFuse -= dt;
				vel = vel.Lerp(toTarget.Normalized() * (_moveSpeed * 1.4f), Mathf.Clamp(dt * 4f, 0f, 1f));
				Velocity = vel;
				MoveAndSlide();
				if (_kamikazeFuse <= 0f || distSq < 42f * 42f)
				{
					_kamikazeDetonated = true;
					FireRadialBurst(_eliteMod == EliteModifier.Overcharged ? 10 : 6, 250f);
					Die(0f);
				}
				return;
			}

			if (distSq < 380f * 380f && distSq > 9f)
			{
				Vector2 dir = toTarget.Normalized();
				vel = vel.Lerp(dir * _moveSpeed, Mathf.Clamp(dt * 3.5f, 0f, 1f));
				_moveDir = dir.X >= 0f ? 1f : -1f;
				Velocity = vel;
				MoveAndSlide();
				if (distSq < 140f * 140f)
				{
					_kamikazeFuse = 1.15f;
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

		int burst = _archetype == EnemyArchetype.Summoner ? 1 : (_eliteMod == EliteModifier.Overcharged ? 3 : 2);
		if (_archetype == EnemyArchetype.MineDrone)
		{
			if (_telegraphTimer > 0f)
			{
				_telegraphTimer -= dt;
				if (_telegraphTimer <= 0f)
				{
					DropTimedMine();
				}
			}
			else if (_target is not null && IsInstanceValid(_target) && _target.GlobalPosition.DistanceSquaredTo(GlobalPosition) <= 440f * 440f)
			{
				_attackTimer -= dt;
				if (_attackTimer <= 0f)
				{
					_attackTimer = _attackCooldown;
					_telegraphTimer = 0.35f;
				}
			}
			return;
		}

		UpdateRangedAttack(dt, burstCount: burst);
	}

	private void DropTimedMine()
	{
		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;
		var proj = new Projectile();
		proj.Setup(GlobalPosition + new Vector2(0f, 12f), new Vector2(0f, 65f), 9f, false, MineDroneAccent, 7.5f, 2.2f, explosionRadius: 60f, gravityScale: 0.25f);
		parent.AddChild(proj);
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
				_hasMortarTelegraph = false;
				if (_archetype == EnemyArchetype.Rusher)
				{
					_rushTimer = 0.44f;
				}
				else if (_archetype == EnemyArchetype.JumperHunter)
				{
					float jumpDir = _target is not null && IsInstanceValid(_target) ? MathF.Sign(_target.GlobalPosition.X - GlobalPosition.X) : _moveDir;
					if (MathF.Abs(jumpDir) < 0.1f) jumpDir = _moveDir;
					_moveDir = jumpDir;
					vel = new Vector2(jumpDir * 240f, -430f);
					FireFanShots(2, 0.16f, speedOverride: 290f);
				}
				else if (_archetype == EnemyArchetype.EliteWarden)
				{
					FireFanShots(_eliteMod == EliteModifier.Overcharged ? 5 : 3, 0.24f);
				}
				else if (_archetype == EnemyArchetype.SniperTurret)
				{
					FireFanShots(1, 0f, speedOverride: 680f, dmgOverride: 10f);
				}
				else if (_archetype == EnemyArchetype.MortarUnit)
				{
					FireMortarShell();
				}
				else if (_archetype == EnemyArchetype.ShieldBearer)
				{
					FireFanShots(2, 0.14f, speedOverride: 280f, dmgOverride: 7f);
				}
				else
				{
					FireFanShots(_eliteMod == EliteModifier.Overcharged ? 2 : 1, 0.12f);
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
				float maxRange = _archetype == EnemyArchetype.Rusher ? 340f
					: (_archetype == EnemyArchetype.SniperTurret ? 660f
					: (_archetype == EnemyArchetype.MortarUnit ? 560f : 480f));

				if (distSq <= maxRange * maxRange)
				{
					_attackTimer -= dt;
					if (_attackTimer <= 0f)
					{
						_attackTimer = _attackCooldown;
						_telegraphTimer = _archetype == EnemyArchetype.Rusher ? 0.38f
							: (_archetype == EnemyArchetype.SniperTurret ? 0.80f
							: (_archetype == EnemyArchetype.MortarUnit ? 0.58f : 0.44f));

						Vector2 aimOrigin = GlobalPosition;
						Vector2 targetCenter = _target.GlobalPosition + new Vector2(0f, -12f);
						_lockedAimDir = (targetCenter - aimOrigin).Normalized();
						if (_lockedAimDir.LengthSquared() < 0.01f)
						{
							_lockedAimDir = new Vector2(_moveDir, 0f);
						}

						if (_archetype == EnemyArchetype.MortarUnit)
						{
							_mortarTargetWorld = targetCenter;
							_hasMortarTelegraph = true;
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

	private void FireMortarShell()
	{
		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;

		Vector2 delta = _mortarTargetWorld - GlobalPosition;
		float flightTime = Mathf.Clamp(MathF.Abs(delta.X) / 260f, 0.55f, 1.35f);
		float vx = delta.X / flightTime;
		float g = 980f * 0.72f;
		float vy = (delta.Y - 0.5f * g * flightTime * flightTime) / flightTime;

		var proj = new Projectile();
		proj.Setup(
			GlobalPosition + new Vector2(0f, -14f),
			new Vector2(vx, vy),
			9f,
			isPlayerProjectile: false,
			color: MortarAccent,
			radius: 7.0f,
			lifetime: 2.6f,
			explosionRadius: 56f,
			gravityScale: 0.72f);
		parent.AddChild(proj);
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

	private void FireRadialBurst(int count, float speed, Color? overrideCol = null)
	{
		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;

		Color c = overrideCol ?? BomberAccent;
		for (int i = 0; i < count; i++)
		{
			Vector2 dir = Vector2.FromAngle(i * (Mathf.Tau / count));
			var proj = new Projectile();
			proj.Setup(GlobalPosition + dir * 14f, dir * speed, 7f, false, c, 5.5f, 2.2f);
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

	public void ApplySlow(float factor, float duration)
	{
		if (_dead)
		{
			return;
		}

		_slowFactor = Mathf.Min(_slowFactor, Mathf.Clamp(factor, 0.20f, 1.0f));
		_slowTimer = Mathf.Max(_slowTimer, duration);
		_needsRedraw = true;
	}

	public void TakeDamage(float amount, bool isCrit, Vector2 knockback)
	{
		if (_dead || amount <= 0f)
		{
			return;
		}

		// ShieldBearer blocks frontal horizontal attacks unless critical or flanking from behind/above
		if (_archetype == EnemyArchetype.ShieldBearer && !isCrit && MathF.Abs(knockback.X) > 20f)
		{
			bool hittingFront = knockback.X * _moveDir < 0f;
			if (hittingFront)
			{
				SoundManager.Instance?.PlayHit(false);
				EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(_moveDir * 12f, -16f), "SCUDO!", ShieldAccent);
				Velocity += new Vector2(knockback.X * 0.2f, 0f);
				return;
			}
		}

		_sinceDamagedTimer = 0f;
		_hp -= 1.0f;
		_flashTimer = 0.10f;
		_needsRedraw = true;
		Velocity += knockback * (_archetype is EnemyArchetype.EliteWarden or EnemyArchetype.ShieldBearer ? 0.35f : 0.75f);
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

		// Bonus Vitality if VoidBomber/Kamikaze was defeated before detonating!
		if (_archetype == EnemyArchetype.VoidBomber && !_kamikazeDetonated && _target is CharacterBody2d player)
		{
			VitalityComponent? vit = player.GetNodeOrNull<VitalityComponent>(VitalityPath);
			vit?.ModifyVitality(5f);
			EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(0f, -26f), "+5s DISINNESCATO!", new Color("#4ef29b"));
		}

		// Splitter divides into 2 fast mini-rusher units on death
		if (_archetype == EnemyArchetype.Splitter && GetParent() is Node splitParent && IsInstanceValid(splitParent))
		{
			for (int s = -1; s <= 1; s += 2)
			{
				var mini = new EnemyBase
				{
					Position = Position + new Vector2(s * 16f, -6f),
					Scale = new Vector2(0.75f, 0.75f)
				};
				mini.Configure(EnemyArchetype.Rusher, Math.Max(1, _levelScaling - 1), _target, _projectileContainer);
				mini._maxHp = 14f;
				mini._hp = 14f;
				if (_hasPatrolBounds) mini.SetupPatrolBounds(_patrolMinX, _patrolMaxX);
				mini.OnDroppedShards = OnDroppedShards;
				splitParent.CallDeferred(Node.MethodName.AddChild, mini);
			}
		}

		int shardDrop = _archetype == EnemyArchetype.EliteWarden ? 3 : (_archetype is EnemyArchetype.Rusher or EnemyArchetype.Summoner or EnemyArchetype.ShieldBearer or EnemyArchetype.Splitter ? 1 : (GD.Randf() < 0.5f ? 1 : 0));
		if (_eliteMod != EliteModifier.None)
		{
			shardDrop += 3;
		}

		if (RunManager.Instance is not null && RunManager.Instance.HasRelic("executioner_edge"))
		{
			shardDrop += 1;
		}
		if (RunManager.Instance is not null && RunManager.Instance.HasRelic("chrono_magnet") && GD.Randf() < 0.45f)
		{
			shardDrop += 1;
		}
		OnDroppedShards?.Invoke(GlobalPosition, shardDrop);

		if (_archetype == EnemyArchetype.VoidBomber && _kamikazeDetonated)
		{
			FireRadialBurst(6, 220f);
		}
		else if (_eliteMod == EliteModifier.Cryo)
		{
			FireRadialBurst(8, 240f, new Color("#7ce8ff"));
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
				Amount = _archetype == EnemyArchetype.EliteWarden || _eliteMod != EliteModifier.None ? 24 : 14,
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

			// Persistent minimal geometric debris shards fading over 2.5s
			for (int d = 0; d < 3; d++)
			{
				var deb = new Node2D { Position = Position + new Vector2((d - 1) * 8f, 4f), ZIndex = 4 };
				Color dCol = GetAccentColor();
				float rot = (float)GD.RandRange(-0.8, 0.8);
				deb.Draw += () =>
				{
					deb.DrawSetTransform(Vector2.Zero, rot, Vector2.One);
					deb.DrawRect(new Rect2(-4f, -2f, 8f, 4f), new Color(dCol, 0.75f));
				};
				parent.AddChild(deb);
				Tween tw = deb.CreateTween();
				tw.TweenProperty(deb, "modulate:a", 0f, 2.5f);
				tw.TweenCallback(Callable.From(deb.QueueFree));
			}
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
		EnemyArchetype.CeilingTurret => TurretAccent,
		EnemyArchetype.MortarUnit => MortarAccent,
		EnemyArchetype.ShieldBearer => ShieldAccent,
		EnemyArchetype.JumperHunter => JumperAccent,
		EnemyArchetype.FanTurret => FanAccent,
		EnemyArchetype.MineDrone => MineDroneAccent,
		EnemyArchetype.Splitter => SplitterAccent,
		_ => ShooterAccent
	};

	private Color GetEliteColor() => _eliteMod switch
	{
		EliteModifier.Overcharged => new Color("#ffbe3b"),
		EliteModifier.Cryo => new Color("#7ce8ff"),
		EliteModifier.Regenerating => new Color("#4ef29b"),
		EliteModifier.Teleporting => new Color("#b88cff"),
		_ => Colors.White
	};

	public override void _Draw()
	{
		Color baseAccent = _slowTimer > 0f ? SlowTint : GetAccentColor();
		Color accent = _flashTimer > 0f ? Colors.White : baseAccent;
		Color fill = _flashTimer > 0f ? Colors.White : BodyFill;

		// Elite aura ring
		if (_eliteMod != EliteModifier.None)
		{
			Color elCol = GetEliteColor();
			DrawArc(Vector2.Zero, 22f + MathF.Sin(_time * 6f) * 2f, 0f, Mathf.Tau, 20, new Color(elCol, 0.55f), 2.0f);
		}

		if (_archetype is EnemyArchetype.HoverFlier or EnemyArchetype.VoidBomber or EnemyArchetype.Summoner)
		{
			float r = _archetype == EnemyArchetype.Summoner ? 14f : 12f;
			DrawCircle(Vector2.Zero, r, fill);
			DrawArc(Vector2.Zero, r, 0f, Mathf.Tau, 18, accent, 2f);
			if (_archetype == EnemyArchetype.VoidBomber)
			{
				float fuseSpeed = _kamikazeFuse >= 0f ? 26f : 10f;
				DrawArc(Vector2.Zero, r + 4f + Mathf.Sin(_time * fuseSpeed) * 2.5f, 0f, Mathf.Tau, 12, new Color(accent, _kamikazeFuse >= 0f ? 0.9f : 0.55f), 1.8f);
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
			DrawLine(Vector2.Zero, _lockedAimDir * 18f, accent, 3f);
			DrawCircle(Vector2.Zero, 4f, accent);
		}
		else if (_archetype == EnemyArchetype.CeilingTurret)
		{
			DrawCircle(Vector2.Zero, 13f, fill);
			DrawArc(Vector2.Zero, 13f, 0f, Mathf.Tau, 12, accent, 2f);
			Vector2 d = Vector2.FromAngle(_turretAngle);
			DrawLine(Vector2.Zero, d * 15f, accent, 2.5f);
			DrawLine(Vector2.Zero, _lockedAimDir * 14f, Colors.White, 1.5f);
		}
		else if (_archetype == EnemyArchetype.MortarUnit)
		{
			DrawRect(new Rect2(-13f, -11f, 26f, 22f), fill);
			DrawRect(new Rect2(-13f, -11f, 26f, 22f), accent, false, 2f);
			DrawLine(new Vector2(0f, -6f), new Vector2(_moveDir * 10f, -18f), accent, 4.5f);
			if (_hasMortarTelegraph)
			{
				Vector2 localDrop = ToLocal(_mortarTargetWorld);
				DrawArc(localDrop, 26f, 0f, Mathf.Tau, 20, new Color(accent, 0.7f), 2f);
				DrawCircle(localDrop, 6f, new Color(accent, 0.35f));
			}
		}
		else if (_archetype == EnemyArchetype.ShieldBearer)
		{
			DrawRect(new Rect2(-12f, -14f, 24f, 28f), fill);
			DrawRect(new Rect2(-12f, -14f, 24f, 28f), accent, false, 2f);
			// Directional frontal energy shield
			float sx = _moveDir * 15f;
			DrawLine(new Vector2(sx, -16f), new Vector2(sx, 16f), new Color("#4ef29b", 0.9f), 4.2f);
			DrawLine(new Vector2(sx, -14f), new Vector2(sx, 14f), Colors.White, 1.5f);
			DrawCircle(new Vector2(_moveDir * 4f, -4f), 3.2f, accent);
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
			float breathe = MathF.Sin(_time * 4.5f) * 1.1f;
			DrawRect(new Rect2(-11f, -12f + breathe, 22f, 24f - breathe), fill);
			DrawRect(new Rect2(-11f, -12f + breathe, 22f, 24f - breathe), accent, false, 2f);
			DrawCircle(new Vector2(_moveDir * 4f, -3f + breathe * 0.5f), 3.2f, accent);
		}

		// Telegraph indicator
		if (_telegraphTimer > 0f)
		{
			if (_archetype == EnemyArchetype.Rusher)
			{
				DrawLine(Vector2.Zero, new Vector2(_moveDir * 110f, 0f), new Color(accent, 0.75f), 2.5f);
			}
			else if (_archetype == EnemyArchetype.SniperTurret)
			{
				float pulse = 0.55f + 0.45f * MathF.Sin(_time * 28f);
				DrawLine(Vector2.Zero, _lockedAimDir * 520f, new Color("#ff2e93", pulse), 2.2f);
			}
			else
			{
				DrawLine(Vector2.Zero, _lockedAimDir * 95f, new Color(accent, 0.55f), 1.6f);
			}
		}

		// Health bar above enemy when damaged or Elite
		if (_hp < _maxHp || _eliteMod != EliteModifier.None)
		{
			float ratio = Mathf.Clamp(_hp / _maxHp, 0f, 1f);
			DrawRect(new Rect2(-14f, -22f, 28f, 3.5f), new Color(0.05f, 0.05f, 0.08f, 0.85f));
			DrawRect(new Rect2(-14f, -22f, 28f * ratio, 3.5f), _eliteMod != EliteModifier.None ? GetEliteColor() : accent);
		}
	}
}
