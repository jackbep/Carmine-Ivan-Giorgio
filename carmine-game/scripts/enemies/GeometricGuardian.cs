using System;
using CarmineGame.Autoload;
using CarmineGame.Combat;
using CarmineGame.Components;
using Godot;

namespace CarmineGame.Enemies;

/// <summary>
/// Sector 1 Boss: IL GUARDIANO GEOMETRICO.
/// Modular geometric core featuring rotating laser sweeps, cross-pattern bullet waves,
/// and a frantic Phase 3 that triggers crumbling arena platforms.
/// </summary>
public partial class GeometricGuardian : CharacterBody2D, IDamageableEnemy
{
	private const uint WorldLayer = 1u;
	private const uint EnemyBodyLayer = 4u;
	private const uint EnemyHurtboxLayer = 16u;
	private const uint PlayerDetectMask = 1u | 2u;

	private static readonly Color CoreCyan = new("#38f2ff");
	private static readonly Color Phase2Amber = new("#ffbe3b");
	private static readonly Color Phase3Crimson = new("#ff3b5c");
	private static readonly Color FillDark = new("#0f1420");
	private static readonly StringName GroupEnemies = new("enemies");
	private static readonly StringName GroupPlayer = new("player");
	private static readonly NodePath VitalityPath = new("VitalityComponent");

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
	private int _phase = 1;
	private bool _dead;
	private float _introTimer = 0.85f;

	private float _laserAngle;
	private float _laserCycleTimer = 1.8f;
	private int _laserState; // 0=idle, 1=warn, 2=active
	private float _waveTimer = 1.4f;
	private float _spiralAngle;
	private int _crossIndex;
	private float _laserHitCooldown;
	private float _slamTimer = 3.6f;
	private int _slamState; // 0=idle, 1=telegraph, 2=slamming
	private float _slamStateTimer;

	private CharacterBody2D? _target;
	private Node2D? _projectileContainer;
	private Area2D? _hurtbox;
	private Area2D? _contactArea;
	private bool _playerInContact;

	public Node2D EnemyNode => this;
	public bool IsAlive => !_dead;
	public float ContactDamage => 12f;
	public float HealthRatio => _maxHp > 0f ? Mathf.Clamp(_hp / _maxHp, 0f, 1f) : 0f;

	public event Action<Vector2>? BossDefeated;
	public event Action<float, float>? HealthChanged;
	public event Action? OnPhase3PlatformCollapse;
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
		_maxHp = (480f + _levelScaling * 55f) * diff.EnemyHpScale;
		_hp = _maxHp;
		HealthChanged?.Invoke(_hp, _maxHp);
	}

	public override void _Ready()
	{
		AddToGroup(GroupEnemies);
		CollisionLayer = EnemyBodyLayer;
		CollisionMask = WorldLayer;

		AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 30f } });

		_hurtbox = new Area2D { Name = "GuardianHurtbox", CollisionLayer = EnemyHurtboxLayer, CollisionMask = 0, Monitoring = false };
		_hurtbox.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 36f } });
		AddChild(_hurtbox);

		_contactArea = new Area2D { CollisionLayer = 0, CollisionMask = PlayerDetectMask, Monitorable = false };
		_contactArea.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 32f } });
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
		OnPhase3PlatformCollapse = null;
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
		if (_laserHitCooldown > 0f) _laserHitCooldown = MathF.Max(0f, _laserHitCooldown - dt);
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
			EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(0f, -48f), "FASE 2: ONDA D'URTO & SPIRALE!", Phase2Amber);
			FireCrossWave(10, 300f, _spiralAngle);
		}
		else if (_phase == 2 && ratio <= 0.35f)
		{
			_phase = 3;
			SoundManager.Instance?.PlayBossWarning();
			EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(0f, -48f), "FASE 3: COLLASSO GEOMETRICO!", Phase3Crimson);
			OnPhase3PlatformCollapse?.Invoke();
			FireCrossWave(14, 330f, _spiralAngle);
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
		float midX = (_arenaMinX + _arenaMaxX) * 0.5f;
		float span = MathF.Max(140f, (_arenaMaxX - _arenaMinX) * 0.34f);
		float speedScale = _phase == 3 ? 1.5f : (_phase == 2 ? 1.22f : 1.0f);

		if (_phase >= 2 && _slamState == 0)
		{
			_slamTimer -= dt;
			if (_slamTimer <= 0f)
			{
				_slamState = 1;
				_slamStateTimer = 0.65f;
				_slamTimer = _phase == 3 ? 4.2f : 5.4f;
			}
		}

		if (_slamState == 1)
		{
			_slamStateTimer -= dt;
			Velocity = new Vector2(0f, (_arenaFloorY - 260f - Position.Y) * 4.5f);
			MoveAndSlide();
			if (_slamStateTimer <= 0f)
			{
				_slamState = 2;
			}
		}
		else if (_slamState == 2)
		{
			Velocity = new Vector2(0f, 920f);
			MoveAndSlide();
			if (GlobalPosition.Y >= _arenaFloorY - 36f)
			{
				_slamState = 0;
				SoundManager.Instance?.PlayExplosion();
				FireGroundShockwaves();
			}
		}
		else
		{
			float targetX = midX + MathF.Sin(_time * 0.85f * speedScale) * span;
			float targetY = _arenaFloorY - 185f + MathF.Cos(_time * 1.5f) * 45f;
			Velocity = new Vector2((targetX - Position.X) * 3.0f, (targetY - Position.Y) * 3.2f);
			MoveAndSlide();
		}

		float rotSpeed = _phase == 3 ? 1.1f : (_phase == 2 ? 0.76f : 0.48f);
		_laserAngle += rotSpeed * dt;

		_laserCycleTimer -= dt;
		if (_laserCycleTimer <= 0f)
		{
			_laserState = (_laserState + 1) % 3;
			_laserCycleTimer = _laserState switch
			{
				0 => _phase == 3 ? 0.85f : 1.35f,
				1 => 0.75f, // Telegraph
				_ => _phase == 3 ? 2.6f : 2.1f
			};
		}

		if (_laserState == 2 && _target is CharacterBody2d player && _laserHitCooldown <= 0f)
		{
			CheckRotatingLaserHit(player);
		}

		_waveTimer -= dt;
		if (_waveTimer <= 0f)
		{
			_waveTimer = _phase == 3 ? 1.1f : (_phase == 2 ? 1.45f : 1.85f);
			_crossIndex++;
			_spiralAngle += 0.34f;
			FireCrossWave(_phase >= 2 ? 8 : 5, _phase == 3 ? 340f : 285f, _spiralAngle + ((_crossIndex & 1) == 1 ? Mathf.Pi * 0.25f : 0f));
		}
	}

	private void FireGroundShockwaves()
	{
		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;

		Color col = GetPhaseColor();
		float waveY = _arenaFloorY - 22f;
		for (int dir = -1; dir <= 1; dir += 2)
		{
			var proj = new Projectile();
			proj.Setup(new Vector2(GlobalPosition.X + dir * 26f, waveY), new Vector2(dir * 460f, 0f), 9f, false, col, 9.0f, 3.6f);
			parent.AddChild(proj);
		}
	}

	private void CheckRotatingLaserHit(CharacterBody2d player)
	{
		Vector2 pCenter = player.GlobalPosition + player.CollisionCenterOffset;
		int beams = _phase == 3 ? 4 : 2;
		for (int i = 0; i < beams; i++)
		{
			float a = _laserAngle + i * (Mathf.Tau / beams);
			Vector2 dir = Vector2.FromAngle(a);
			Vector2 rel = pCenter - GlobalPosition;
			float proj = rel.Dot(dir);
			if (proj > 28f && proj < 760f)
			{
				float perpDist = MathF.Abs(rel.Cross(dir));
				if (perpDist < 16f)
				{
					if (player.IsInvulnerable)
					{
						player.NotifyPerfectDodge(pCenter, GetInstanceId() + (ulong)i);
						return;
					}

					VitalityComponent? vit = player.GetNodeOrNull<VitalityComponent>(VitalityPath);
					if (vit is not null && !vit.IsInvulnerable && !player.TryConsumeKineticShield())
					{
						_laserHitCooldown = 0.6f;
						vit.TakeDamage(10f, this);
						SoundManager.Instance?.PlayDamage();
						EventBus.Instance?.EmitWorldPopup(pCenter + new Vector2(0f, -24f), "-10s LASER", Phase3Crimson);
					}
					return;
				}
			}
		}
	}

	private void FireCrossWave(int count, float speed, float angleOffset = 0f)
	{
		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;

		Color col = GetPhaseColor();
		for (int i = 0; i < count; i++)
		{
			Vector2 dir = Vector2.FromAngle(angleOffset + i * (Mathf.Tau / count));
			var proj = new Projectile();
			proj.Setup(GlobalPosition + dir * 28f, dir * speed, 8f, false, col, 6.5f, 3.2f);
			parent.AddChild(proj);
		}
	}

	private void CheckContactDamage()
	{
		if (!_playerInContact || _target is not CharacterBody2d player) return;
		if (player.IsInvulnerable)
		{
			player.NotifyPerfectDodge(GlobalPosition, GetInstanceId());
			return;
		}
		VitalityComponent? vit = player.GetNodeOrNull<VitalityComponent>(VitalityPath);
		if (vit is not null && !vit.IsInvulnerable && !player.TryConsumeKineticShield())
		{
			vit.TakeDamage(ContactDamage, this);
			SoundManager.Instance?.PlayDamage();
			EventBus.Instance?.EmitWorldPopup(player.GlobalPosition + new Vector2(0f, -26f), $"-{ContactDamage:0}s", GetPhaseColor());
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
		OnDroppedShards?.Invoke(GlobalPosition, 18);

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
				Color = GetPhaseColor(),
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

	private Color GetPhaseColor() => _phase switch
	{
		2 => Phase2Amber,
		3 => Phase3Crimson,
		_ => CoreCyan
	};

	public override void _Draw()
	{
		Color accent = _flashTimer > 0f ? Colors.White : GetPhaseColor();
		Color fill = _flashTimer > 0f ? Colors.White : FillDark;

		// Ground slam telegraph line
		if (_slamState == 1)
		{
			float floorLocalY = _arenaFloorY - GlobalPosition.Y;
			DrawLine(Vector2.Zero, new Vector2(0f, floorLocalY), new Color(Phase2Amber, 0.55f + 0.35f * MathF.Sin(_time * 24f)), 3f);
		}

		// Rotating laser beams
		if (_laserState > 0)
		{
			int beams = _phase == 3 ? 4 : 2;
			for (int i = 0; i < beams; i++)
			{
				Vector2 d = Vector2.FromAngle(_laserAngle + i * (Mathf.Tau / beams));
				Vector2 start = d * 30f;
				Vector2 end = d * 760f;
				if (_laserState == 1)
				{
					float pulse = 0.35f + 0.45f * MathF.Abs(MathF.Sin(_time * 18f));
					DrawLine(start, end, new Color(Phase2Amber, pulse), 2.5f);
				}
				else
				{
					DrawLine(start, end, new Color(accent, 0.35f), 14f);
					DrawLine(start, end, Colors.White, 4f);
				}
			}
		}

		// Modular rotating octagon plates
		DrawCircle(Vector2.Zero, 30f, fill);
		DrawArc(Vector2.Zero, 30f, 0f, Mathf.Tau, 8, accent, 3f);
		for (int i = 0; i < 4; i++)
		{
			float a = -_time * 1.8f + i * (Mathf.Pi * 0.5f);
			Vector2 platePos = Vector2.FromAngle(a) * 38f;
			DrawRect(new Rect2(platePos.X - 6f, platePos.Y - 6f, 12f, 12f), fill);
			DrawRect(new Rect2(platePos.X - 6f, platePos.Y - 6f, 12f, 12f), accent, false, 2f);
		}
		DrawCircle(Vector2.Zero, 11f, accent);
		DrawCircle(Vector2.Zero, 5f, Colors.White);
	}
}
