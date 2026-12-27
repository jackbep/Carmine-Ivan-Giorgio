using System;
using CarmineGame.Autoload;
using CarmineGame.Combat;
using CarmineGame.Components;
using Godot;

namespace CarmineGame.Enemies;

/// <summary>
/// Sector 2 Boss: TESLA-9.
/// Agile pylon-bouncing electric boss that electrifies floor segments (forcing use of
/// one-way platforms/springs) and launches horizontal electric rings to jump or crouch/dash through.
/// </summary>
public partial class TeslaBoss : CharacterBody2D, IDamageableEnemy
{
	private const uint WorldLayer = 1u;
	private const uint EnemyBodyLayer = 4u;
	private const uint EnemyHurtboxLayer = 16u;
	private const uint PlayerDetectMask = 1u | 2u;

	private static readonly Color TeslaCyan = new("#38f2ff");
	private static readonly Color TeslaAmber = new("#ffbe3b");
	private static readonly Color TeslaOverload = new("#b88cff");
	private static readonly Color FillDark = new("#101524");
	private static readonly StringName GroupEnemies = new("enemies");
	private static readonly StringName GroupPlayer = new("player");
	private static readonly NodePath VitalityPath = new("VitalityComponent");

	private float _maxHp = 640f;
	private float _hp = 640f;
	private float _arenaMinX;
	private float _arenaMaxX;
	private float _arenaFloorY;
	private int _levelScaling = 4;
	private float _time;
	private float _flashTimer;
	private float _slowTimer;
	private float _slowFactor = 1.0f;
	private int _phase = 1;
	private bool _dead;
	private float _introTimer = 0.85f;

	private Vector2 _bounceVel = new(400f, 245f);
	private float _floorShockTimer = 2.4f;
	private int _shockSide; // 0=none, 1=warnLeft, 2=activeLeft, 3=warnRight, 4=activeRight, 5=warnCenter, 6=activeCenter
	private float _shockPhaseTimer;
	private float _ringAttackTimer = 1.6f;
	private float _shockHitCooldown;
	private float _dashCooldown = 3.5f;
	private int _dashState; // 0=bounce, 1=telegraph, 2=dashing
	private float _dashStateTimer;
	private Vector2 _dashDir = Vector2.Right;
	private float _dashTrailTimer;

	private CharacterBody2D? _target;
	private Node2D? _projectileContainer;
	private Area2D? _hurtbox;
	private Area2D? _contactArea;
	private bool _playerInContact;

	public Node2D EnemyNode => this;
	public bool IsAlive => !_dead;
	public float ContactDamage => 13f;
	public float HealthRatio => _maxHp > 0f ? Mathf.Clamp(_hp / _maxHp, 0f, 1f) : 0f;

	public event Action<Vector2>? BossDefeated;
	public event Action<float, float>? HealthChanged;
	public Action<Vector2, int>? OnDroppedShards { get; set; }

	public void Configure(int levelNumber, float arenaMinX, float arenaMaxX, float arenaFloorY, CharacterBody2D? target, Node2D? projectileContainer)
	{
		_levelScaling = Math.Max(1, levelNumber);
		_arenaMinX = arenaMinX;
		_arenaMaxX = arenaMaxX;
		_arenaFloorY = arenaFloorY;
		_target = target;
		_projectileContainer = projectileContainer;

		DifficultyProfile diff = SaveManager.GetDifficultyProfile(RunManager.Instance?.ActiveDifficulty ?? DifficultyTier.Standard);
		_maxHp = (600f + _levelScaling * 65f) * diff.EnemyHpScale;
		_hp = _maxHp;
		HealthChanged?.Invoke(_hp, _maxHp);
	}

	public override void _Ready()
	{
		AddToGroup(GroupEnemies);
		CollisionLayer = EnemyBodyLayer;
		CollisionMask = WorldLayer;

		AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 28f } });

		_hurtbox = new Area2D { Name = "TeslaHurtbox", CollisionLayer = EnemyHurtboxLayer, CollisionMask = 0, Monitoring = false };
		_hurtbox.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 34f } });
		AddChild(_hurtbox);

		_contactArea = new Area2D { CollisionLayer = 0, CollisionMask = PlayerDetectMask, Monitorable = false };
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
		if (_dead) return;

		float dt = (float)delta * (RunManager.Instance?.WorldTimeScale ?? 1.0f);
		_time += dt;
		if (_flashTimer > 0f) _flashTimer = MathF.Max(0f, _flashTimer - dt);
		if (_shockHitCooldown > 0f) _shockHitCooldown = MathF.Max(0f, _shockHitCooldown - dt);
		if (_slowTimer > 0f)
		{
			_slowTimer = MathF.Max(0f, _slowTimer - dt);
			if (_slowTimer <= 0f) _slowFactor = 1.0f;
		}

		if (_introTimer > 0f)
		{
			_introTimer = MathF.Max(0f, _introTimer - dt);
			QueueRedraw();
			return;
		}

		float ratio = HealthRatio;
		if (_phase == 1 && ratio <= 0.65f)
		{
			_phase = 2;
			SoundManager.Instance?.PlayBossWarning();
			EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(0f, -48f), "TESLA-9 FASE 2: ARCO VOLTAICO!", TeslaAmber);
			FireSparkBurst(10);
		}
		else if (_phase == 2 && ratio <= 0.35f)
		{
			_phase = 3;
			SoundManager.Instance?.PlayBossWarning();
			EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(0f, -48f), "TESLA-9 FASE 3: SOVRACCARICO!", TeslaOverload);
			FireSparkBurst(16);
		}

		if (_target is null || !IsInstanceValid(_target))
		{
			_target = GetTree()?.GetFirstNodeInGroup(GroupPlayer) as CharacterBody2D;
		}

		ProcessAi(dt * _slowFactor);
		CheckContactDamage();
		QueueRedraw();
	}

	private void ProcessAi(float dt)
	{
		float mult = _phase == 3 ? 1.48f : (_phase == 2 ? 1.24f : 1.0f);
		float topY = _arenaFloorY - 330f;
		float botY = _arenaFloorY - 78f;

		if (_dashState == 0)
		{
			Position += _bounceVel * mult * dt;
			if (GlobalPosition.X <= _arenaMinX + 50f && _bounceVel.X < 0f)
			{
				_bounceVel.X = MathF.Abs(_bounceVel.X);
				FireSparkBurst(_phase >= 2 ? 8 : 5);
			}
			else if (GlobalPosition.X >= _arenaMaxX - 50f && _bounceVel.X > 0f)
			{
				_bounceVel.X = -MathF.Abs(_bounceVel.X);
				FireSparkBurst(_phase >= 2 ? 8 : 5);
			}

			if (GlobalPosition.Y <= topY && _bounceVel.Y < 0f) _bounceVel.Y = MathF.Abs(_bounceVel.Y);
			else if (GlobalPosition.Y >= botY && _bounceVel.Y > 0f) _bounceVel.Y = -MathF.Abs(_bounceVel.Y);

			if (_phase >= 2)
			{
				_dashCooldown -= dt;
				if (_dashCooldown <= 0f)
				{
					_dashState = 1;
					_dashStateTimer = 0.55f;
					_dashCooldown = _phase == 3 ? 2.9f : 3.9f;
					Vector2 aimTarget = _target is not null && IsInstanceValid(_target)
						? _target.GlobalPosition + new Vector2(0f, -40f)
						: new Vector2((_arenaMinX + _arenaMaxX) * 0.5f, _arenaFloorY - 140f);
					_dashDir = (aimTarget - GlobalPosition).Normalized();
					if (_dashDir.LengthSquared() < 0.01f) _dashDir = Vector2.Right;
				}
			}
		}
		else if (_dashState == 1)
		{
			_dashStateTimer -= dt;
			if (_dashStateTimer <= 0f)
			{
				_dashState = 2;
				_dashStateTimer = 0.48f;
				_dashTrailTimer = 0.08f;
				SoundManager.Instance?.PlayChronoBurst();
			}
		}
		else
		{
			_dashStateTimer -= dt;
			Position += _dashDir * 840f * dt;
			Position = new Vector2(
				Mathf.Clamp(Position.X, _arenaMinX + 50f, _arenaMaxX - 50f),
				Mathf.Clamp(Position.Y, topY, botY));

			_dashTrailTimer -= dt;
			if (_dashTrailTimer <= 0f)
			{
				_dashTrailTimer = 0.14f;
				FireSparkBurst(4);
			}

			if (_dashStateTimer <= 0f)
			{
				_dashState = 0;
			}
		}

		// Floor electrification cycle (Left, Right, or Center in Phase 2/3)
		if (_shockSide == 0)
		{
			_floorShockTimer -= dt;
			if (_floorShockTimer <= 0f)
			{
				int pick = _phase >= 2 ? (int)(GD.Randi() % 3) : (int)(GD.Randi() % 2);
				_shockSide = pick switch { 0 => 1, 1 => 3, _ => 5 };
				_shockPhaseTimer = 0.95f;
			}
		}
		else
		{
			_shockPhaseTimer -= dt;
			if (_shockPhaseTimer <= 0f)
			{
				if (_shockSide == 1) { _shockSide = 2; _shockPhaseTimer = _phase >= 2 ? 2.0f : 1.7f; SoundManager.Instance?.PlayExplosion(); }
				else if (_shockSide == 3) { _shockSide = 4; _shockPhaseTimer = _phase >= 2 ? 2.0f : 1.7f; SoundManager.Instance?.PlayExplosion(); }
				else if (_shockSide == 5) { _shockSide = 6; _shockPhaseTimer = 2.0f; SoundManager.Instance?.PlayExplosion(); }
				else { _shockSide = 0; _floorShockTimer = _phase == 3 ? 1.5f : (_phase == 2 ? 2.0f : 2.5f); }
			}

			if (_shockSide is 2 or 4 or 6 && _target is CharacterBody2d player && _shockHitCooldown <= 0f)
			{
				float span = _arenaMaxX - _arenaMinX;
				float z0 = _shockSide == 2 ? _arenaMinX : (_shockSide == 6 ? _arenaMinX + span * 0.25f : _arenaMinX + span * 0.5f);
				float z1 = _shockSide == 2 ? _arenaMinX + span * 0.5f : (_shockSide == 6 ? _arenaMinX + span * 0.75f : _arenaMaxX);
				Vector2 pCenter = player.GlobalPosition + player.CollisionCenterOffset;
				bool inZone = pCenter.X >= z0 && pCenter.X <= z1;
				if (inZone && MathF.Abs(pCenter.Y - (_arenaFloorY - 24f)) < 38f)
				{
					if (player.IsInvulnerable)
					{
						player.NotifyPerfectDodge(pCenter, GetInstanceId() + 77UL);
					}
					else
					{
						VitalityComponent? vit = player.GetNodeOrNull<VitalityComponent>(VitalityPath);
						if (vit is not null && !vit.IsInvulnerable && !player.TryConsumeKineticShield())
						{
							_shockHitCooldown = 0.65f;
							vit.TakeDamage(11f, this);
							SoundManager.Instance?.PlayDamage();
							EventBus.Instance?.EmitWorldPopup(pCenter + new Vector2(0f, -24f), "-11s SCARICA!", TeslaAmber);
						}
					}
				}
			}
		}

		// Electric horizontal ring waves (crouch or jump over!)
		_ringAttackTimer -= dt;
		if (_ringAttackTimer <= 0f)
		{
			_ringAttackTimer = _phase == 3 ? 1.25f : (_phase == 2 ? 1.55f : 1.85f);
			FireElectricRings();
		}
	}

	private void FireElectricRings()
	{
		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;

		Color col = _phase == 3 ? TeslaOverload : (_phase == 2 ? TeslaAmber : TeslaCyan);
		float speed = _phase >= 2 ? 460f : 390f;
		for (int dir = -1; dir <= 1; dir += 2)
		{
			// Low ring (jump over) and high ring (crouch under)
			float yPos = _arenaFloorY - (GD.Randf() < 0.5f ? 26f : 56f);
			var proj = new Projectile();
			proj.Setup(new Vector2(GlobalPosition.X + dir * 24f, yPos), new Vector2(dir * speed, 0f), 9f, false, col, 8.5f, 4.2f);
			parent.AddChild(proj);
		}
	}

	private void FireSparkBurst(int count)
	{
		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;

		Color col = _phase == 3 ? TeslaOverload : TeslaCyan;
		for (int i = 0; i < count; i++)
		{
			Vector2 d = Vector2.FromAngle(i * (Mathf.Tau / count) + _time);
			var proj = new Projectile();
			proj.Setup(GlobalPosition + d * 24f, d * 280f, 8f, false, col, 5.5f, 2.8f);
			parent.AddChild(proj);
		}
	}

	private void CheckContactDamage()
	{
		if (!_playerInContact || _target is not CharacterBody2d player) return;
		if (player.IsInvulnerable) { player.NotifyPerfectDodge(GlobalPosition, GetInstanceId()); return; }
		VitalityComponent? vit = player.GetNodeOrNull<VitalityComponent>(VitalityPath);
		if (vit is not null && !vit.IsInvulnerable && !player.TryConsumeKineticShield())
		{
			vit.TakeDamage(ContactDamage, this);
			SoundManager.Instance?.PlayDamage();
			EventBus.Instance?.EmitWorldPopup(player.GlobalPosition + new Vector2(0f, -26f), $"-{ContactDamage:0}s", TeslaCyan);
		}
	}

	public void TakeDamage(float amount, bool isCrit, Vector2 knockback)
	{
		if (_dead || _introTimer > 0f || amount <= 0f) return;
		_hp = MathF.Max(0f, _hp - amount);
		_flashTimer = 0.08f;
		HealthChanged?.Invoke(_hp, _maxHp);
		EventBus.Instance?.EmitDamageDealt(GlobalPosition + new Vector2((float)GD.RandRange(-14, 14), -40f), amount, isCrit);
		if (_hp <= 0f) Die();
	}

	public void ApplySlow(float factor, float duration)
	{
		if (_dead) return;
		_slowFactor = Mathf.Min(_slowFactor, Mathf.Clamp(factor, 0.55f, 1.0f));
		_slowTimer = Mathf.Max(_slowTimer, duration * 0.6f);
	}

	private void Die()
	{
		if (_dead) return;
		_dead = true;
		SoundManager.Instance?.PlayExplosion();
		RunManager.Instance?.RegisterBossDefeated();
		EventBus.Instance?.EmitEnemyKilled(this, GlobalPosition, 0f);
		OnDroppedShards?.Invoke(GlobalPosition, 22);

		Node? parent = GetParent();
		if (parent is not null && IsInstanceValid(parent))
		{
			var burst = new CpuParticles2D
			{
				Position = Position,
				Emitting = true,
				OneShot = true,
				Explosiveness = 1f,
				Amount = 48,
				Lifetime = 0.7f,
				Spread = 180f,
				InitialVelocityMin = 90f,
				InitialVelocityMax = 290f,
				ScaleAmountMin = 3.5f,
				ScaleAmountMax = 7f,
				Color = _phase == 3 ? TeslaOverload : TeslaCyan,
				ZIndex = 9
			};
			parent.AddChild(burst);
			burst.Finished += burst.QueueFree;
		}

		BossDefeated?.Invoke(GlobalPosition);
		QueueFree();
	}

	private void OnContactEntered(Node2D body) { if (body is CharacterBody2D) _playerInContact = true; }
	private void OnContactExited(Node2D body) { if (body is CharacterBody2D) _playerInContact = false; }

	public override void _Draw()
	{
		Color accent = _flashTimer > 0f ? Colors.White : (_phase == 3 ? TeslaOverload : (_phase == 2 ? TeslaAmber : TeslaCyan));
		Color fill = _flashTimer > 0f ? Colors.White : FillDark;

		// Dash telegraph line
		if (_dashState == 1)
		{
			DrawLine(Vector2.Zero, _dashDir * 420f, new Color(TeslaAmber, 0.55f + 0.35f * MathF.Sin(_time * 28f)), 3f);
		}

		// Floor electrification telegraph / active hazard drawn in local coords relative to boss
		if (_shockSide != 0)
		{
			float span = _arenaMaxX - _arenaMinX;
			float z0 = _shockSide is 1 or 2 ? _arenaMinX : (_shockSide is 5 or 6 ? _arenaMinX + span * 0.25f : _arenaMinX + span * 0.5f);
			float z1 = _shockSide is 1 or 2 ? _arenaMinX + span * 0.5f : (_shockSide is 5 or 6 ? _arenaMinX + span * 0.75f : _arenaMaxX);
			float x0 = z0 - GlobalPosition.X;
			float x1 = z1 - GlobalPosition.X;
			float fy = _arenaFloorY - GlobalPosition.Y - 12f;
			bool active = _shockSide is 2 or 4 or 6;
			Color zoneCol = active ? TeslaCyan : TeslaAmber;
			float alpha = active ? 0.45f + 0.25f * MathF.Sin(_time * 32f) : 0.25f + 0.2f * MathF.Sin(_time * 16f);
			DrawRect(new Rect2(x0, fy - 24f, x1 - x0, 26f), new Color(zoneCol, alpha * 0.5f));
			DrawLine(new Vector2(x0, fy), new Vector2(x1, fy), new Color(zoneCol, alpha), active ? 5f : 2.5f);
		}

		// Pylon diamond chassis
		DrawCircle(Vector2.Zero, 26f, fill);
		DrawArc(Vector2.Zero, 26f, 0f, Mathf.Tau, 16, accent, 2.8f);
		DrawArc(Vector2.Zero, 35f, _time * 4f, _time * 4f + Mathf.Pi, 14, accent, 2f);
		DrawArc(Vector2.Zero, 35f, _time * 4f + Mathf.Pi, _time * 4f + Mathf.Tau, 14, TeslaAmber, 2f);
		DrawCircle(Vector2.Zero, 10f, accent);
		DrawCircle(Vector2.Zero, 4f, Colors.White);
	}
}
