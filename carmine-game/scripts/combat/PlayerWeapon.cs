using System;
using CarmineGame.Autoload;
using CarmineGame.Components;
using CarmineGame.Resources;
using Godot;

namespace CarmineGame.Combat;

/// <summary>
/// Player weapon component attached to <see cref="CharacterBody2d"/>.
/// Reads live stats from <see cref="StatSheet"/>, aims toward mouse cursor or facing direction,
/// and applies roguelike relic weapon modifications (multishot, pierce, bounce, explosion, lightning, vampiric).
/// </summary>
public partial class PlayerWeapon : Node2D
{
	private static readonly StringName ActionShoot = new("shoot");
	private static readonly Color PlayerBoltColor = new("#38f2ff");
	private static readonly Color CritBoltColor = new("#ffbe3b");
	private static readonly Color CounterBoltColor = new("#4ef29b");

	private CharacterBody2d? _player;
	private StatSheet? _statSheet;
	private float _fireCooldown;
	private int _shotCounter;
	private Vector2 _aimDir = Vector2.Right;
	private float _recoilOffset;

	public Node2D? ProjectileContainer { get; set; }

	public override void _Ready()
	{
		_player = GetParent<CharacterBody2d>();
		_statSheet = _player?.GetNodeOrNull<StatSheet>("StatSheet");
		ZIndex = 4;
	}

	public override void _Process(double delta)
	{
		if (_player is null || !IsInstanceValid(_player) || _player.IsDead)
		{
			return;
		}

		float dt = (float)delta;
		if (_fireCooldown > 0f)
		{
			_fireCooldown = MathF.Max(0f, _fireCooldown - dt);
		}

		if (_recoilOffset > 0f)
		{
			_recoilOffset = MathF.Max(0f, _recoilOffset - dt * 32f);
		}

		UpdateAimDirection();

		if (InputMap.HasAction(ActionShoot) && Input.IsActionPressed(ActionShoot) && _fireCooldown <= 0f)
		{
			Fire();
		}

		QueueRedraw();
	}

	private void UpdateAimDirection()
	{
		if (_player is null)
		{
			return;
		}

		Vector2 mousePos = GetGlobalMousePosition();
		Vector2 origin = _player.GlobalPosition + _player.CollisionCenterOffset;
		Vector2 delta = mousePos - origin;
		if (delta.LengthSquared() > 16f)
		{
			_aimDir = delta.Normalized();
		}
		else
		{
			_aimDir = new Vector2(_player.FacingDirection, 0f);
		}

		Position = _player.CollisionCenterOffset;
	}

	private void Fire()
	{
		if (_player is null || _statSheet is null)
		{
			return;
		}

		Node parent = ProjectileContainer is not null && IsInstanceValid(ProjectileContainer)
			? ProjectileContainer
			: GetTree()?.CurrentScene ?? _player.GetParent() ?? (Node)_player;

		float fireRate = MathF.Max(0.5f, _statSheet.GetStat(StatType.FireRate));
		_fireCooldown = 1.0f / fireRate;
		_recoilOffset = 6f;
		_shotCounter++;

		float baseDmg = _statSheet.GetStat(StatType.BulletDamage);
		if (RunManager.Instance is not null && RunManager.Instance.HasRelic("void_hunger"))
		{
			baseDmg *= RunManager.Instance.ComboDamageMultiplier;
		}

		float bulletSpeed = MathF.Max(220f, _statSheet.GetStat(StatType.BulletSpeed));
		float critChance = Mathf.Clamp(_statSheet.GetStat(StatType.CritChance), 0f, 0.95f);
		float critMult = MathF.Max(1.25f, _statSheet.GetStat(StatType.CritDamage));
		int count = Math.Clamp(Mathf.RoundToInt(_statSheet.GetStat(StatType.ProjectileCount)), 1, 9);
		int pierce = Math.Max(0, Mathf.RoundToInt(_statSheet.GetStat(StatType.ProjectilePierce)));
		int bounce = Math.Max(0, Mathf.RoundToInt(_statSheet.GetStat(StatType.ProjectileBounce)));
		float explosionRadius = MathF.Max(0f, _statSheet.GetStat(StatType.ExplosionRadius));
		int chainCount = Math.Max(0, Mathf.RoundToInt(_statSheet.GetStat(StatType.ChainLightningCount)));

		float vampHeal = 0f;
		if (RunManager.Instance is not null && RunManager.Instance.HasRelic("vampiric_hourglass") && (_shotCounter % 4 == 0))
		{
			vampHeal = 1.6f * RunManager.Instance.GetRelicStacks("vampiric_hourglass");
		}

		float spreadStep = count > 1 ? 0.14f : 0f;
		float startAngle = -spreadStep * (count - 1) * 0.5f;
		float baseAngle = _aimDir.Angle();
		Vector2 spawnOrigin = _player.GlobalPosition + _player.CollisionCenterOffset + _aimDir * 16f;

		for (int i = 0; i < count; i++)
		{
			bool isCrit = GD.Randf() < critChance;
			float finalDmg = isCrit ? baseDmg * critMult : baseDmg;
			float angle = baseAngle + startAngle + i * spreadStep;
			Vector2 dir = Vector2.FromAngle(angle);

			var proj = new Projectile();
			proj.Setup(
				spawnOrigin,
				dir * bulletSpeed,
				finalDmg,
				isPlayerProjectile: true,
				color: isCrit ? CritBoltColor : PlayerBoltColor,
				radius: isCrit ? 6f : 4.8f,
				lifetime: 2.2f,
				isCrit: isCrit,
				pierceCount: pierce,
				bounceCount: bounce,
				explosionRadius: explosionRadius,
				chainCount: chainCount,
				lifestealVitality: vampHeal);

			parent.AddChild(proj);
			EventBus.Instance?.EmitProjectileFired(proj);
		}

		SoundManager.Instance?.PlayShoot();
	}

	public void FireCounterBolts(Vector2 origin, int count)
	{
		if (_player is null || _statSheet is null || count <= 0)
		{
			return;
		}

		Node parent = ProjectileContainer is not null && IsInstanceValid(ProjectileContainer)
			? ProjectileContainer
			: GetTree()?.CurrentScene ?? _player.GetParent() ?? (Node)_player;

		float dmg = _statSheet.GetStat(StatType.BulletDamage) * 1.15f;
		float speed = MathF.Max(520f, _statSheet.GetStat(StatType.BulletSpeed) * 0.9f);

		for (int i = 0; i < count; i++)
		{
			float angle = (Mathf.Tau / count) * i - Mathf.Pi * 0.5f;
			var proj = new Projectile();
			proj.Setup(
				origin,
				Vector2.FromAngle(angle) * speed,
				dmg,
				isPlayerProjectile: true,
				color: CounterBoltColor,
				radius: 5.5f,
				lifetime: 1.8f,
				isCrit: true,
				homingStrength: 9.5f);
			parent.AddChild(proj);
		}
	}

	public void TriggerDashShockwave(Vector2 center, float radius, float damage)
	{
		var enemies = GetTree()?.GetNodesInGroup("enemies");
		if (enemies is not null)
		{
			float rSq = radius * radius;
			foreach (Node node in enemies)
			{
				if (node is IDamageableEnemy enemy && enemy.IsAlive)
				{
					if (enemy.EnemyNode.GlobalPosition.DistanceSquaredTo(center) <= rSq)
					{
						Vector2 push = (enemy.EnemyNode.GlobalPosition - center).Normalized() * 240f;
						enemy.TakeDamage(damage, true, push);
					}
				}
			}
		}

		Node parent = ProjectileContainer is not null && IsInstanceValid(ProjectileContainer)
			? ProjectileContainer
			: GetTree()?.CurrentScene ?? (Node)this;

		var wave = new Node2D { Position = center, ZIndex = 8 };
		float p = 0f;
		wave.Draw += () =>
		{
			float r = Mathf.Lerp(12f, radius, p);
			wave.DrawArc(Vector2.Zero, r, 0f, Mathf.Tau, 28, new Color("#38f2ff", 1f - p), 3f);
		};
		parent.AddChild(wave);
		Tween tw = wave.CreateTween();
		tw.TweenMethod(Callable.From<float>(v =>
		{
			p = v;
			wave.QueueRedraw();
		}), 0f, 1f, 0.24f);
		tw.TweenCallback(Callable.From(wave.QueueFree));
	}

	public override void _Draw()
	{
		if (_player is null || _player.IsDead)
		{
			return;
		}

		Vector2 muzzleStart = _aimDir * (10f - _recoilOffset * 0.5f);
		Vector2 muzzleTip = _aimDir * (20f - _recoilOffset * 0.5f);
		Vector2 perp = new(-_aimDir.Y, _aimDir.X);

		// Subtle tactical laser sight
		DrawLine(muzzleTip, muzzleTip + _aimDir * 72f, new Color(PlayerBoltColor, 0.18f), 1f);
		// Sleek cyber-barrel
		DrawLine(muzzleStart, muzzleTip, new Color("#1c2433"), 6f);
		DrawLine(muzzleStart, muzzleTip, PlayerBoltColor, 2.2f);
		DrawCircle(muzzleTip + perp * 0.1f, 2.2f, Colors.White);
	}
}
