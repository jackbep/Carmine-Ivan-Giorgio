using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Combat;
using CarmineGame.Components;
using Godot;

namespace CarmineGame.Enemies;

/// <summary>
/// Sector 3 / Final Boss: L'OROLOGIO DEL VUOTO.
/// Manipulates global time tempo, spawns holographic decoy clones (real boss identified by
/// gold/cyan pendulum core), and unleashes vertical Chrono Rains + crisscrossed laser beams.
/// </summary>
public partial class VoidClockBoss : CharacterBody2D, IDamageableEnemy
{
	private const uint WorldLayer = 1u;
	private const uint EnemyBodyLayer = 4u;
	private const uint EnemyHurtboxLayer = 16u;
	private const uint PlayerDetectMask = 1u | 2u;

	private static readonly Color RealGold = new("#ffbe3b");
	private static readonly Color RealCyan = new("#38f2ff");
	private static readonly Color DecoyViolet = new("#b88cff");
	private static readonly Color CrimsonBeam = new("#ff3b5c");
	private static readonly Color FillDark = new("#120c1c");
	private static readonly StringName GroupEnemies = new("enemies");
	private static readonly StringName GroupPlayer = new("player");
	private static readonly NodePath VitalityPath = new("VitalityComponent");

	private sealed class DecoyClone
	{
		public Vector2 Offset;
		public bool Alive;
	}

	private float _maxHp = 820f;
	private float _hp = 820f;
	private float _arenaMinX;
	private float _arenaMaxX;
	private float _arenaFloorY;
	private int _levelScaling = 9;
	private float _time;
	private float _flashTimer;
	private float _slowTimer;
	private float _slowFactor = 1.0f;
	private int _phase = 1;
	private bool _dead;
	private float _introTimer = 0.85f;

	private float _patternTimer = 1.8f;
	private float _rainTimer = 0.2f;
	private int _rainRemaining;
	private float _safeLaneX;
	private float _laserTimer;
	private int _laserState; // 0=off, 1=warn, 2=active
	private float _laserY;
	private float _diagSlope;
	private float _laserHitCd;
	private float _timeWarpTimer;
	private bool _timeWarpActive;

	private readonly DecoyClone[] _decoys = { new(), new() };
	private int _realSlot = 1;

	private CharacterBody2D? _target;
	private Node2D? _projectileContainer;
	private Area2D? _hurtbox;
	private Area2D? _contactArea;
	private bool _playerInContact;

	public Node2D EnemyNode => this;
	public bool IsAlive => !_dead;
	public float ContactDamage => 15f;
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
		_maxHp = (760f + _levelScaling * 75f) * diff.EnemyHpScale;
		_hp = _maxHp;
		HealthChanged?.Invoke(_hp, _maxHp);
	}

	public override void _Ready()
	{
		AddToGroup(GroupEnemies);
		CollisionLayer = EnemyBodyLayer;
		CollisionMask = WorldLayer;

		AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 30f } });

		_hurtbox = new Area2D { Name = "VoidClockHurtbox", CollisionLayer = EnemyHurtboxLayer, CollisionMask = 0, Monitoring = false };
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

		if (_timeWarpActive)
		{
			Engine.TimeScale = 1.0;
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
		if (_laserHitCd > 0f) _laserHitCd = MathF.Max(0f, _laserHitCd - dt);
		if (_slowTimer > 0f)
		{
			_slowTimer = MathF.Max(0f, _slowTimer - dt);
			if (_slowTimer <= 0f) _slowFactor = 1.0f;
		}

		if (_timeWarpActive)
		{
			float unscaled = (float)(delta / Math.Max(0.2, Engine.TimeScale));
			_timeWarpTimer -= unscaled;
			if (_timeWarpTimer <= 0f)
			{
				_timeWarpActive = false;
				Engine.TimeScale = 1.0;
			}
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
			EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(0f, -52f), "FASE 2: DISTORSIONE TEMPORALE!", DecoyViolet);
			TriggerCloneSplit();
		}
		else if (_phase == 2 && ratio <= 0.35f)
		{
			_phase = 3;
			SoundManager.Instance?.PlayBossWarning();
			EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(0f, -52f), "FASE 3: SINGOLARITÀ CRONO!", CrimsonBeam);
			TriggerTimeWarp(1.3f, 0.72f);
			TriggerCloneSplit();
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
		float[] slotX = { midX - 560f, midX, midX + 560f };
		float targetX = slotX[_realSlot] + MathF.Sin(_time * 1.4f) * 45f;
		float targetY = _arenaFloorY - 190f + MathF.Cos(_time * 1.8f) * 35f;

		Velocity = new Vector2((targetX - Position.X) * 3.4f, (targetY - Position.Y) * 3.4f);
		MoveAndSlide();

		// Decoy positions
		int decoyIdx = 0;
		for (int s = 0; s < 3; s++)
		{
			if (s == _realSlot) continue;
			_decoys[decoyIdx].Offset = new Vector2(slotX[s] - Position.X, targetY - Position.Y);
			decoyIdx++;
		}

		// Chrono Rain volley
		if (_rainRemaining > 0)
		{
			_rainTimer -= dt;
			if (_rainTimer <= 0f)
			{
				_rainRemaining--;
				_rainTimer = _phase == 3 ? 0.14f : 0.22f;
				SpawnChronoRainDrop();
			}
		}

		// Crisscross laser
		if (_laserState > 0)
		{
			_laserTimer -= dt;
			if (_laserTimer <= 0f)
			{
				if (_laserState == 1)
				{
					_laserState = 2;
					_laserTimer = 0.85f;
					SoundManager.Instance?.PlayChronoBurst();
				}
				else
				{
					_laserState = 0;
				}
			}

			if (_laserState == 2 && _target is CharacterBody2d player && _laserHitCd <= 0f)
			{
				Vector2 pCenter = player.GlobalPosition + player.CollisionCenterOffset;
				float diagY = (_arenaFloorY - 170f) + (pCenter.X - midX) * _diagSlope;
				bool hitHoriz = MathF.Abs(pCenter.Y - _laserY) < 18f;
				bool hitDiag = _phase >= 2 && MathF.Abs(pCenter.Y - diagY) < 18f;
				if (hitHoriz || hitDiag)
				{
					if (player.IsInvulnerable)
					{
						player.NotifyPerfectDodge(pCenter, GetInstanceId() + 99UL);
					}
					else
					{
						VitalityComponent? vit = player.GetNodeOrNull<VitalityComponent>(VitalityPath);
						if (vit is not null && !vit.IsInvulnerable && !player.TryConsumeKineticShield())
						{
							_laserHitCd = 0.6f;
							vit.TakeDamage(12f, this);
							SoundManager.Instance?.PlayDamage();
							EventBus.Instance?.EmitWorldPopup(pCenter + new Vector2(0f, -24f), "-12s FASCIO CRONO", CrimsonBeam);
						}
					}
				}
			}
		}

		_patternTimer -= dt;
		if (_patternTimer <= 0f)
		{
			_patternTimer = _phase == 3 ? 1.75f : 2.35f;
			int roll = (int)(GD.Randi() % 3);
			if (roll == 0)
			{
				_rainRemaining = _phase >= 2 ? 14 : 9;
				_rainTimer = 0.05f;
				_safeLaneX = Mathf.Lerp(_arenaMinX + 240f, _arenaMaxX - 240f, GD.Randf());
			}
			else if (roll == 1)
			{
				_laserState = 1;
				_laserTimer = 0.85f;
				_laserY = _arenaFloorY - (GD.Randf() < 0.5f ? 32f : 125f);
				_diagSlope = GD.Randf() < 0.5f ? 0.22f : -0.22f;
			}
			else
			{
				TriggerCloneSplit();
				if (_phase >= 2)
				{
					float warpScale = (_phase == 3 && GD.Randf() < 0.45f) ? 1.22f : 0.70f;
					TriggerTimeWarp(1.0f, warpScale);
				}
			}
		}
	}

	private void TriggerCloneSplit()
	{
		_realSlot = (int)(GD.Randi() % 3);
		_decoys[0].Alive = true;
		_decoys[1].Alive = true;
		FireClockVolley(6);
	}

	private void TriggerTimeWarp(float duration, float scale)
	{
		if (GetTree().Paused) return;
		_timeWarpActive = true;
		_timeWarpTimer = duration;
		Engine.TimeScale = scale;
		EventBus.Instance?.EmitWorldPopup(GlobalPosition + new Vector2(0f, -34f), "DILATAZIONE TEMPORALE!", RealCyan);
	}

	private void SpawnChronoRainDrop()
	{
		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;

		float x = Mathf.Lerp(_arenaMinX + 40f, _arenaMaxX - 40f, GD.Randf());
		if (MathF.Abs(x - _safeLaneX) < 95f)
		{
			x = x < _safeLaneX ? _safeLaneX - 105f : _safeLaneX + 105f;
		}
		var proj = new Projectile();
		proj.Setup(new Vector2(x, _arenaFloorY - 460f), new Vector2(0f, _phase == 3 ? 380f : 320f), 8f, false, RealCyan, 6.0f, 2.5f);
		parent.AddChild(proj);
	}

	private void FireClockVolley(int count)
	{
		Node parent = _projectileContainer is not null && IsInstanceValid(_projectileContainer)
			? _projectileContainer
			: GetParent() ?? (Node)this;

		for (int i = 0; i < count; i++)
		{
			Vector2 d = Vector2.FromAngle(i * (Mathf.Tau / count) + _time * 0.5f);
			var proj = new Projectile();
			proj.Setup(GlobalPosition + d * 28f, d * 290f, 8f, false, RealGold, 6.0f, 3.0f);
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
			EventBus.Instance?.EmitWorldPopup(player.GlobalPosition + new Vector2(0f, -26f), $"-{ContactDamage:0}s", RealGold);
		}
	}

	public void TakeDamage(float amount, bool isCrit, Vector2 knockback)
	{
		if (_dead || _introTimer > 0f || amount <= 0f) return;
		_hp = MathF.Max(0f, _hp - amount);
		_flashTimer = 0.08f;
		HealthChanged?.Invoke(_hp, _maxHp);
		EventBus.Instance?.EmitDamageDealt(GlobalPosition + new Vector2((float)GD.RandRange(-14, 14), -42f), amount, isCrit);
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
		if (_timeWarpActive)
		{
			_timeWarpActive = false;
			Engine.TimeScale = 1.0;
		}
		SoundManager.Instance?.PlayExplosion();
		RunManager.Instance?.RegisterBossDefeated();
		EventBus.Instance?.EmitEnemyKilled(this, GlobalPosition, 0f);
		OnDroppedShards?.Invoke(GlobalPosition, 28);

		Node? parent = GetParent();
		if (parent is not null && IsInstanceValid(parent))
		{
			var burst = new CpuParticles2D
			{
				Position = Position,
				Emitting = true,
				OneShot = true,
				Explosiveness = 1f,
				Amount = 54,
				Lifetime = 0.75f,
				Spread = 180f,
				InitialVelocityMin = 95f,
				InitialVelocityMax = 310f,
				ScaleAmountMin = 3.5f,
				ScaleAmountMax = 7.5f,
				Color = RealGold,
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
		Color accent = _flashTimer > 0f ? Colors.White : RealGold;
		Color fill = _flashTimer > 0f ? Colors.White : FillDark;

		// Crisscross laser beams across arena
		if (_laserState > 0)
		{
			float lx0 = _arenaMinX - GlobalPosition.X;
			float lx1 = _arenaMaxX - GlobalPosition.X;
			float ly = _laserY - GlobalPosition.Y;
			float midX = (_arenaMinX + _arenaMaxX) * 0.5f;
			float dy0 = ((_arenaFloorY - 170f) + (_arenaMinX - midX) * _diagSlope) - GlobalPosition.Y;
			float dy1 = ((_arenaFloorY - 170f) + (_arenaMaxX - midX) * _diagSlope) - GlobalPosition.Y;

			if (_laserState == 1)
			{
				float pulse = 0.35f + 0.45f * MathF.Abs(MathF.Sin(_time * 22f));
				DrawLine(new Vector2(lx0, ly), new Vector2(lx1, ly), new Color(RealGold, pulse), 2.5f);
				if (_phase >= 2)
				{
					DrawLine(new Vector2(lx0, dy0), new Vector2(lx1, dy1), new Color(RealGold, pulse), 2.5f);
				}
			}
			else
			{
				DrawLine(new Vector2(lx0, ly), new Vector2(lx1, ly), new Color(CrimsonBeam, 0.4f), 16f);
				DrawLine(new Vector2(lx0, ly), new Vector2(lx1, ly), Colors.White, 4f);
				if (_phase >= 2)
				{
					DrawLine(new Vector2(lx0, dy0), new Vector2(lx1, dy1), new Color(CrimsonBeam, 0.4f), 16f);
					DrawLine(new Vector2(lx0, dy0), new Vector2(lx1, dy1), Colors.White, 4f);
				}
			}
		}

		// Holographic decoys (violet hue, no gold pendulum)
		for (int i = 0; i < _decoys.Length; i++)
		{
			if (!_decoys[i].Alive) continue;
			Vector2 o = _decoys[i].Offset;
			DrawCircle(o, 26f, new Color(FillDark, 0.55f));
			DrawArc(o, 26f, 0f, Mathf.Tau, 24, new Color(DecoyViolet, 0.65f), 2f);
			DrawLine(o, o + Vector2.FromAngle(_time * 2f) * 20f, new Color(DecoyViolet, 0.6f), 2f);
		}

		// Real Void Clock Boss (distinct Gold + Cyan pendulum)
		DrawCircle(Vector2.Zero, 32f, fill);
		DrawArc(Vector2.Zero, 32f, 0f, Mathf.Tau, 32, accent, 3f);
		DrawArc(Vector2.Zero, 40f, _time * 1.4f, _time * 1.4f + Mathf.Pi * 1.4f, 24, RealCyan, 2f);
		// Clock hands
		DrawLine(Vector2.Zero, Vector2.FromAngle(_time * 1.5f) * 22f, RealCyan, 2.5f);
		DrawLine(Vector2.Zero, Vector2.FromAngle(-_time * 0.45f) * 16f, accent, 3.2f);
		DrawCircle(Vector2.Zero, 8f, accent);
		DrawCircle(Vector2.Zero, 3.5f, Colors.White);
	}
}
