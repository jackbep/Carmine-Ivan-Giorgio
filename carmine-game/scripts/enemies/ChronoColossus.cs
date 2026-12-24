using System;
using CarmineGame.Autoload;
using CarmineGame.Combat;
using CarmineGame.Components;
using Godot;

namespace CarmineGame.Enemies;

/// <summary>
/// Second Boss encounter ("COLOSSO CRONO-CORROTTO") appearing on every second boss cycle (Lv.8, 16...).
/// Heavy grounded juggernaut with seismic leap slams, dual ground shockwaves, sweeping fan volleys,
/// and Phase-2 overdrive slams.
/// </summary>
public partial class ChronoColossus : CharacterBody2D, IDamageableEnemy
{
	private const uint WorldLayer = 1u;
	private const uint EnemyBodyLayer = 4u;
	private const uint EnemyHurtboxLayer = 16u;
	private const uint PlayerDetectMask = 1u | 2u;

	private static readonly Color BossColor = new("#ff8c38");
	private static readonly Color Phase2Color = new("#ff3b5c");
	private static readonly Color BossFill = new("#181018");
	private static readonly StringName GroupEnemies = new("enemies");
	private static readonly StringName GroupPlayer = new("player");
	private static readonly NodePath VitalityPath = new("VitalityComponent");

	private enum ColossusState
	{
		Patrol,
		TelegraphJump,
		AirborneSlam,
		SweepVolley
	}

	private float _maxHp = 600f;
	private float _hp = 600f;
	private float _arenaMinX;
	private float _arenaMaxX;
	private float _arenaFloorY;
	private int _levelScaling = 1;
	private float _time;
	private float _flashTimer;
	private float _slowTimer;
	private float _slowFactor = 1.0f;
	private float _stateTimer = 1.3f;
	private int _volleyLeft;
	private float _volleyTimer;
	private float _patrolDir = -1f;
	private bool _isPhase2;
	private bool _dead;
	private ColossusState _state = ColossusState.Patrol;

	private CharacterBody2D? _target;
	private Node2D? _projectileContainer;
	private Area2D? _hurtbox;
	private Area2D? _contactArea;
	private bool _playerInContact;

	public Node2D EnemyNode => this;
	public bool IsAlive => !_dead;
	public float ContactDamage => 14f;
	public float HealthRatio => _maxHp > 0f ? Mathf.Clamp(_hp / _maxHp, 0f, 1f) : 0f;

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

		_maxHp = 540f + (_levelScaling / 4) * 250f;
		_hp = _maxHp;
		HealthChanged?.Invoke(_hp, _maxHp);
	}

	public override void _Ready()
	{
		AddToGroup(GroupEnemies);
		CollisionLayer = EnemyBodyLayer;
		CollisionMask = WorldLayer;

		AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new Vector2(56f, 68f) } });

		_hurtbox = new Area2D
		{
			Name = "ColossusHurtbox",
			CollisionLayer = EnemyHurtboxLayer,
			CollisionMask = 0,
			Monitoring = false
		};
		_hurtbox.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new Vector2(64f, 76f) } });
		AddChild(_hurtbox);

		_contactArea = new Area2D
		{
			CollisionLayer = 0,
			CollisionMask = PlayerDetectMask,
			Monitorable = false
		};
		_contactArea.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new Vector2(58f, 70f) } });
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
			EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(0f, -54f), "FASE 2: SOVRACCARICO!", Phase2Color);
			EmitShockwaveBolts(4);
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
		float speedScale = _isPhase2 ? 1.3f : 1.0f;
		Vector2 vel = Velocity;
		if (!IsOnFloor())
		{
			vel += GetGravity() * 1.35f * dt;
		}

		switch (_state)
		{
			case ColossusState.Patrol:
				if (GlobalPosition.X <= _arenaMinX + 40f) _patrolDir = 1f;
				else if (GlobalPosition.X >= _arenaMaxX - 40f) _patrolDir = -1f;
				else if (_target is not null && IsInstanceValid(_target))
				{
					_patrolDir = _target.GlobalPosition.X >= GlobalPosition.X ? 1f : -1f;
				}

				vel.X = Mathf.MoveToward(vel.X, _patrolDir * 140f * speedScale, 420f * dt);
				_stateTimer -= dt;
				if (_stateTimer <= 0f)
				{
					if (GD.Randf() < 0.55f)
					{
						_state = ColossusState.TelegraphJump;
						_stateTimer = _isPhase2 ? 0.36f : 0.48f;
					}
					else
					{
						_state = ColossusState.SweepVolley;
						_volleyLeft = _isPhase2 ? 4 : 3;
						_volleyTimer = 0.05f;
						_stateTimer = _isPhase2 ? 1.3f : 1.7f;
					}
				}
				break;

			case ColossusState.TelegraphJump:
				vel.X = Mathf.MoveToward(vel.X, 0f, 800f * dt);
				_stateTimer -= dt;
				if (_stateTimer <= 0f)
				{
					float jumpX = _target is not null && IsInstanceValid(_target)
						? Mathf.Clamp((_target.GlobalPosition.X - GlobalPosition.X) * 1.25f, -460f, 460f)
						: _patrolDir * 240f;
					vel = new Vector2(jumpX, -620f);
					_state = ColossusState.AirborneSlam;
					SoundManager.Instance?.PlayJump(true);
				}
				break;

			case ColossusState.AirborneSlam:
				if (IsOnFloor() && vel.Y >= 0f)
				{
					SoundManager.Instance?.PlayExplosion();
					EmitShockwaveBolts(_isPhase2 ? 4 : 2);
					_state = ColossusState.Patrol;
					_stateTimer = _isPhase2 ? 0.95f : 1.35f;
				}
				break;

			case ColossusState.SweepVolley:
				vel.X = Mathf.MoveToward(vel.X, 0f, 600f * dt);
				if (_volleyLeft > 0)
				{
					_volleyTimer -= dt;
					if (_volleyTimer <= 0f)
					{
						_volleyLeft--;
						_volleyTimer = _isPhase2 ? 0.22f : 0.28f;
						FireSweepFan(_isPhase2 ? 5 : 3);
					}
				}
				else
				{
					_state = ColossusState.Patrol;
					_stateTimer = _isPhase2 ? 1.0f : 1.45f;
				}
				break;
		}

		Velocity = vel;
		MoveAndSlide();
	}

	private void EmitShockwaveBolts(int count)
	{
		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;

		Color col = _isPhase2 ? Phase2Color : BossColor;
		int pairs = Math.Max(1, count / 2);
		for (int p = 0; p < pairs; p++)
		{
			float speed = 320f + p * 140f;
			for (int dir = -1; dir <= 1; dir += 2)
			{
				var proj = new Projectile();
				proj.Setup(GlobalPosition + new Vector2(dir * 26f, 20f), new Vector2(dir * speed, 0f), 10f, false, col, 8f, 2.8f);
				parent.AddChild(proj);
			}
		}

		if (_isPhase2)
		{
			for (int i = -1; i <= 1; i++)
			{
				Vector2 d = Vector2.FromAngle(-Mathf.Pi * 0.5f + i * 0.45f);
				var arc = new Projectile();
				arc.Setup(GlobalPosition + new Vector2(0f, -20f), d * 280f, 8f, false, col, 6f, 2.8f, homingStrength: 1.8f, homingTarget: _target);
				parent.AddChild(arc);
			}
		}
	}

	private void FireSweepFan(int count)
	{
		if (_target is null || !IsInstanceValid(_target))
		{
			return;
		}

		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;

		Vector2 toPlayer = (_target.GlobalPosition - GlobalPosition).Normalized();
		float baseAngle = toPlayer.Angle();
		const float spread = 0.24f;
		float start = -spread * (count - 1) * 0.5f;
		Color col = _isPhase2 ? Phase2Color : BossColor;

		for (int i = 0; i < count; i++)
		{
			Vector2 d = Vector2.FromAngle(baseAngle + start + i * spread);
			var proj = new Projectile();
			proj.Setup(GlobalPosition + d * 34f, d * 340f, 9f, false, col, 6.5f, 3.0f);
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
		if (vit is not null && !vit.IsInvulnerable && !player.TryConsumeKineticShield())
		{
			vit.TakeDamage(ContactDamage, this);
			SoundManager.Instance?.PlayDamage();
			EventBus.Instance?.EmitWorldPopup(player.GlobalPosition + new Vector2(0f, -26f), $"-{ContactDamage:0}s", BossColor);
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
		EventBus.Instance?.EmitDamageDealt(GlobalPosition + new Vector2((float)GD.RandRange(-16, 16), -42f), amount, isCrit);

		if (_hp <= 0f)
		{
			Die();
		}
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
		OnDroppedShards?.Invoke(GlobalPosition, 20);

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
				InitialVelocityMin = 95f,
				InitialVelocityMax = 290f,
				ScaleAmountMin = 3.5f,
				ScaleAmountMax = 7.5f,
				Color = BossColor,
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
		if (body is CharacterBody2D) _playerInContact = true;
	}

	private void OnContactExited(Node2D body)
	{
		if (body is CharacterBody2D) _playerInContact = false;
	}

	public override void _Draw()
	{
		Color accent = _flashTimer > 0f ? Colors.White : (_isPhase2 ? Phase2Color : BossColor);
		Color fill = _flashTimer > 0f ? Colors.White : BossFill;

		DrawRect(new Rect2(-28f, -34f, 56f, 68f), fill);
		DrawRect(new Rect2(-28f, -34f, 56f, 68f), accent, false, 3f);
		DrawRect(new Rect2(-18f, -20f, 36f, 14f), new Color(accent, 0.25f));
		DrawCircle(new Vector2(_patrolDir * 8f, -13f), 5f, accent);
		DrawCircle(new Vector2(_patrolDir * 8f, -13f), 2f, Colors.White);

		if (_state == ColossusState.TelegraphJump)
		{
			DrawArc(Vector2.Zero, 42f + Mathf.Sin(_time * 24f) * 4f, 0f, Mathf.Tau, 24, accent, 2f);
		}
	}
}
