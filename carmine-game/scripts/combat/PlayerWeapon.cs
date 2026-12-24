using System;
using CarmineGame.Autoload;
using CarmineGame.Components;
using CarmineGame.Resources;
using Godot;

namespace CarmineGame.Combat;

/// <summary>
/// Player weapon component attached to <see cref="CharacterBody2d"/>.
/// Supports 4 switchable weapon archetypes, Chrono Burst active skill ([F]),
/// Orbital Satellites defense, and full StatSheet / Relic scaling.
/// </summary>
public partial class PlayerWeapon : Node2D
{
	private const float ChronoBurstBaseCooldown = 9.5f;
	private const float ChronoBurstRadius = 195f;
	private const int MaxOrbitalSatellites = 5;
	private const float OrbitalRadius = 44f;
	private const float OrbitalRechargeSeconds = 3.5f;

	private static readonly StringName ActionShoot = new("shoot");
	private static readonly StringName GroupEnemies = new("enemies");
	private static readonly StringName GroupEnemyProjectiles = new("enemy_projectiles");
	private static readonly NodePath StatSheetPath = new("StatSheet");
	private static readonly NodePath VitalityPath = new("VitalityComponent");
	private static readonly Color PlayerBoltColor = new("#38f2ff");
	private static readonly Color ScatterBoltColor = new("#ffbe3b");
	private static readonly Color RailBoltColor = new("#4ef29b");
	private static readonly Color GlaiveBoltColor = new("#b88cff");
	private static readonly Color CritBoltColor = new("#fff066");
	private static readonly Color CounterBoltColor = new("#4ef29b");

	private CharacterBody2d? _player;
	private StatSheet? _statSheet;
	private VitalityComponent? _vitality;
	private float _fireCooldown;
	private float _chronoBurstTimer;
	private float _orbitalContactTimer;
	private float _orbitalAngle;
	private int _shotCounter;
	private Vector2 _aimDir = Vector2.Right;
	private float _recoilOffset;
	private float _lastDrawnAimAngle = float.NaN;
	private bool _wasRecoiling;
	private bool _prevWeaponKeyDown;
	private bool _prevBurstKeyDown;

	private readonly float[] _satelliteCooldowns = new float[MaxOrbitalSatellites];

	public Node2D? ProjectileContainer { get; set; }
	public float ChronoBurstRemaining => _chronoBurstTimer;

	public override void _Ready()
	{
		_player = GetParent<CharacterBody2d>();
		_statSheet = _player?.GetNodeOrNull<StatSheet>(StatSheetPath);
		_vitality = _player?.GetNodeOrNull<VitalityComponent>(VitalityPath);
		ZIndex = 4;
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (_player is null || !IsInstanceValid(_player) || _player.IsDead)
		{
			return;
		}

		if (@event is InputEventMouseButton { Pressed: true } mb)
		{
			if (mb.ButtonIndex == MouseButton.WheelUp)
			{
				RunManager.Instance?.CycleWeapon(1);
			}
			else if (mb.ButtonIndex == MouseButton.WheelDown)
			{
				RunManager.Instance?.CycleWeapon(-1);
			}
		}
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

		if (_chronoBurstTimer > 0f)
		{
			_chronoBurstTimer = MathF.Max(0f, _chronoBurstTimer - dt);
		}

		if (_recoilOffset > 0f)
		{
			_recoilOffset = MathF.Max(0f, _recoilOffset - dt * 32f);
		}

		bool weaponKeyDown = Input.IsKeyPressed(Key.Q);
		if (weaponKeyDown && !_prevWeaponKeyDown)
		{
			RunManager.Instance?.CycleWeapon(1);
			if (RunManager.Instance is not null && RunManager.Instance.UnlockedWeapons.Count > 1)
			{
				EventBus.Instance?.EmitWorldPopup(
					_player.GlobalPosition + _player.CollisionCenterOffset + new Vector2(0f, -34f),
					RunManager.GetWeaponDisplayName(RunManager.Instance.ActiveWeapon),
					GetWeaponAccent(RunManager.Instance.ActiveWeapon));
				SoundManager.Instance?.PlayOrbPickup();
			}
		}
		_prevWeaponKeyDown = weaponKeyDown;

		bool burstKeyDown = Input.IsKeyPressed(Key.F);
		if (burstKeyDown && !_prevBurstKeyDown && _chronoBurstTimer <= 0f)
		{
			TriggerChronoBurst();
		}
		_prevBurstKeyDown = burstKeyDown;

		UpdateAimDirection();

		if (InputMap.HasAction(ActionShoot) && Input.IsActionPressed(ActionShoot) && _fireCooldown <= 0f)
		{
			Fire();
		}

		int satCount = GetOrbitalSatelliteCount();
		if (satCount > 0)
		{
			UpdateOrbitalSatellites(dt, satCount);
		}

		float aimAngle = _aimDir.Angle();
		bool isRecoiling = _recoilOffset > 0.01f;
		if (satCount > 0 || isRecoiling || _wasRecoiling || MathF.Abs(aimAngle - _lastDrawnAimAngle) > 0.005f)
		{
			_lastDrawnAimAngle = aimAngle;
			_wasRecoiling = isRecoiling;
			QueueRedraw();
		}
	}

	private int GetOrbitalSatelliteCount()
	{
		if (RunManager.Instance is null || !RunManager.Instance.HasRelic("orbital_satellites"))
		{
			return 0;
		}

		return Math.Min(MaxOrbitalSatellites, 1 + RunManager.Instance.GetRelicStacks("orbital_satellites"));
	}

	private void UpdateOrbitalSatellites(float dt, int count)
	{
		if (_player is null)
		{
			return;
		}

		_orbitalAngle += dt * 3.4f;
		if (_orbitalContactTimer > 0f)
		{
			_orbitalContactTimer = MathF.Max(0f, _orbitalContactTimer - dt);
		}

		Vector2 center = _player.GlobalPosition + _player.CollisionCenterOffset;
		var projectiles = GetTree()?.GetNodesInGroup(GroupEnemyProjectiles);

		for (int i = 0; i < count; i++)
		{
			if (_satelliteCooldowns[i] > 0f)
			{
				_satelliteCooldowns[i] = MathF.Max(0f, _satelliteCooldowns[i] - dt);
				continue;
			}

			float a = _orbitalAngle + i * (Mathf.Tau / count);
			Vector2 satPos = center + Vector2.FromAngle(a) * OrbitalRadius;

			if (projectiles is not null)
			{
				foreach (Node node in projectiles)
				{
					if (node is Projectile proj && IsInstanceValid(proj) && proj.GlobalPosition.DistanceSquaredTo(satPos) <= 18f * 18f)
					{
						proj.Vaporize();
						_satelliteCooldowns[i] = OrbitalRechargeSeconds;
						SoundManager.Instance?.PlayHit(false);
						break;
					}
				}
			}
		}

		if (_orbitalContactTimer <= 0f && _statSheet is not null)
		{
			var enemies = GetTree()?.GetNodesInGroup(GroupEnemies);
			if (enemies is not null)
			{
				float satDmg = _statSheet.GetStat(StatType.BulletDamage) * 0.65f;
				float hitSq = (OrbitalRadius + 16f) * (OrbitalRadius + 16f);
				bool hitAny = false;
				foreach (Node node in enemies)
				{
					if (node is IDamageableEnemy enemy && enemy.IsAlive && enemy.EnemyNode.GlobalPosition.DistanceSquaredTo(center) <= hitSq)
					{
						Vector2 push = (enemy.EnemyNode.GlobalPosition - center).Normalized() * 140f;
						enemy.TakeDamage(satDmg, false, push);
						hitAny = true;
					}
				}

				if (hitAny)
				{
					_orbitalContactTimer = 0.45f;
				}
			}
		}
	}

	private void UpdateAimDirection()
	{
		if (_player is null)
		{
			return;
		}

		float joyX = Input.GetJoyAxis(0, JoyAxis.RightX);
		float joyY = Input.GetJoyAxis(0, JoyAxis.RightY);
		if (joyX * joyX + joyY * joyY > 0.09f)
		{
			_aimDir = new Vector2(joyX, joyY).Normalized();
		}
		else
		{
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
		}

		Position = _player.CollisionCenterOffset;
	}

	private void Fire()
	{
		if (_player is null || _statSheet is null)
		{
			return;
		}

		WeaponKind weapon = RunManager.Instance?.ActiveWeapon ?? WeaponKind.PulseCarbine;

		float rateMult = weapon switch
		{
			WeaponKind.ScatterNova => 0.56f,
			WeaponKind.RailLance => 0.42f,
			WeaponKind.VoidGlaive => 0.72f,
			_ => 1.0f
		};
		float dmgMult = weapon switch
		{
			WeaponKind.ScatterNova => 0.46f,
			WeaponKind.RailLance => 2.35f,
			WeaponKind.VoidGlaive => 1.25f,
			_ => 1.0f
		};
		float speedMult = weapon switch
		{
			WeaponKind.ScatterNova => 0.92f,
			WeaponKind.RailLance => 1.75f,
			WeaponKind.VoidGlaive => 0.85f,
			_ => 1.0f
		};

		float fireRate = MathF.Max(0.4f, _statSheet.GetStat(StatType.FireRate) * rateMult);
		_fireCooldown = 1.0f / fireRate;
		_recoilOffset = weapon == WeaponKind.RailLance ? 9.5f : 6.0f;
		_shotCounter++;

		float baseDmg = _statSheet.GetStat(StatType.BulletDamage) * dmgMult * (RunManager.Instance?.WeaponDamageBonusMultiplier ?? 1f);
		if (RunManager.Instance is not null && RunManager.Instance.HasRelic("void_hunger"))
		{
			baseDmg *= RunManager.Instance.ComboDamageMultiplier;
		}

		if (RunManager.Instance is not null && RunManager.Instance.HasRelic("momentum_capacitor"))
		{
			float speedNorm = Mathf.Clamp(_player.Velocity.Length() / 950f, 0f, 1f);
			baseDmg *= 1.0f + speedNorm * 0.45f * RunManager.Instance.GetRelicStacks("momentum_capacitor");
		}

		float bulletSpeed = MathF.Max(220f, _statSheet.GetStat(StatType.BulletSpeed) * speedMult);
		float critChance = Mathf.Clamp(_statSheet.GetStat(StatType.CritChance) + (weapon == WeaponKind.RailLance ? 0.18f : 0f), 0f, 0.95f);
		float critMult = MathF.Max(1.25f, _statSheet.GetStat(StatType.CritDamage));
		int extraProj = Math.Max(0, Mathf.RoundToInt(_statSheet.GetStat(StatType.ProjectileCount)) - 1);
		int count = weapon == WeaponKind.ScatterNova ? Math.Clamp(4 + extraProj, 4, 11) : Math.Clamp(1 + extraProj, 1, 9);
		int pierce = Math.Max(0, Mathf.RoundToInt(_statSheet.GetStat(StatType.ProjectilePierce)) + (weapon == WeaponKind.RailLance ? 2 : 0));
		int bounce = Math.Max(0, Mathf.RoundToInt(_statSheet.GetStat(StatType.ProjectileBounce)) + (weapon == WeaponKind.VoidGlaive ? 2 : 0));
		float explosionRadius = MathF.Max(0f, _statSheet.GetStat(StatType.ExplosionRadius));
		int chainCount = Math.Max(0, Mathf.RoundToInt(_statSheet.GetStat(StatType.ChainLightningCount)));
		float cryoDuration = MathF.Max(0f, _statSheet.GetStat(StatType.CryoDuration));
		float homing = weapon == WeaponKind.VoidGlaive ? 5.8f : 0f;
		float knockScale = weapon == WeaponKind.ScatterNova ? 1.55f : (weapon == WeaponKind.RailLance ? 1.85f : 1.0f);

		float echoChance = Mathf.Clamp(_statSheet.GetStat(StatType.EchoShotChance), 0f, 0.85f);
		bool triggerEcho = echoChance > 0f && GD.Randf() < echoChance;

		float vampHeal = 0f;
		if (RunManager.Instance is not null && RunManager.Instance.HasRelic("vampiric_hourglass") && (_shotCounter % 4 == 0))
		{
			vampHeal = 1.6f * RunManager.Instance.GetRelicStacks("vampiric_hourglass");
		}

		float spreadStep = weapon == WeaponKind.ScatterNova ? 0.11f : (count > 1 ? 0.14f : 0f);
		float startAngle = -spreadStep * (count - 1) * 0.5f;
		float baseAngle = _aimDir.Angle();
		Vector2 spawnOrigin = _player.GlobalPosition + _player.CollisionCenterOffset + _aimDir * 16f;
		Color weaponColor = GetWeaponAccent(weapon);

		SpawnShotVolley(
			spawnOrigin, baseAngle, startAngle, spreadStep, count,
			bulletSpeed, baseDmg, critChance, critMult, weaponColor,
			weapon == WeaponKind.RailLance ? 6.2f : (weapon == WeaponKind.VoidGlaive ? 6.0f : 4.8f),
			weapon == WeaponKind.ScatterNova ? 1.15f : 2.2f,
			pierce, bounce, explosionRadius, chainCount, vampHeal, homing, cryoDuration, knockScale);

		if (triggerEcho)
		{
			SpawnShotVolley(
				spawnOrigin - _aimDir * 8f, baseAngle + 0.04f, startAngle, spreadStep, Math.Max(1, count / 2),
				bulletSpeed * 1.05f, baseDmg * 0.65f, critChance, critMult, new Color("#a8f9ff"),
				4.4f, 1.8f, pierce, bounce, 0f, 0, 0f, homing, cryoDuration, 0.6f);
		}

		SoundManager.Instance?.PlayShoot();
	}

	private void SpawnShotVolley(
		Vector2 spawnOrigin,
		float baseAngle,
		float startAngle,
		float spreadStep,
		int count,
		float bulletSpeed,
		float baseDmg,
		float critChance,
		float critMult,
		Color baseColor,
		float radius,
		float lifetime,
		int pierce,
		int bounce,
		float explosionRadius,
		int chainCount,
		float vampHeal,
		float homing,
		float cryoDuration,
		float knockScale)
	{
		if (_player is null)
		{
			return;
		}

		Node parent = ProjectileContainer is not null && IsInstanceValid(ProjectileContainer)
			? ProjectileContainer
			: GetTree()?.CurrentScene ?? _player.GetParent() ?? (Node)_player;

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
				color: isCrit ? CritBoltColor : baseColor,
				radius: isCrit ? radius + 1.2f : radius,
				lifetime: lifetime,
				isCrit: isCrit,
				pierceCount: pierce,
				bounceCount: bounce,
				explosionRadius: explosionRadius,
				chainCount: chainCount,
				lifestealVitality: vampHeal,
				homingStrength: homing,
				cryoDuration: cryoDuration,
				knockbackScale: knockScale);

			parent.AddChild(proj);
			EventBus.Instance?.EmitProjectileFired(proj);
		}
	}

	public void TriggerChronoBurst()
	{
		if (_player is null || _statSheet is null || _chronoBurstTimer > 0f)
		{
			return;
		}

		float cdScale = Mathf.Clamp(_statSheet.GetStat(StatType.AbilityCooldownScale), 0.35f, 2.0f);
		_chronoBurstTimer = ChronoBurstBaseCooldown * cdScale;

		Vector2 center = _player.GlobalPosition + _player.CollisionCenterOffset;
		float rSq = ChronoBurstRadius * ChronoBurstRadius;

		// 1) Vaporize enemy projectiles in radius & refund vitality
		int clearedBullets = 0;
		var projectiles = GetTree()?.GetNodesInGroup(GroupEnemyProjectiles);
		if (projectiles is not null)
		{
			foreach (Node node in projectiles)
			{
				if (node is Projectile proj && IsInstanceValid(proj) && proj.GlobalPosition.DistanceSquaredTo(center) <= rSq)
				{
					proj.Vaporize();
					clearedBullets++;
				}
			}
		}

		if (clearedBullets > 0 && _vitality is not null && IsInstanceValid(_vitality))
		{
			float heal = MathF.Min(7.0f, clearedBullets * 1.0f);
			_vitality.ModifyVitality(heal);
		}

		// 2) Damage, knockback & slow enemies in radius
		float burstDmg = _statSheet.GetStat(StatType.BulletDamage) * 1.85f * (RunManager.Instance?.WeaponDamageBonusMultiplier ?? 1f);
		var enemies = GetTree()?.GetNodesInGroup(GroupEnemies);
		if (enemies is not null)
		{
			foreach (Node node in enemies)
			{
				if (node is IDamageableEnemy enemy && enemy.IsAlive && enemy.EnemyNode.GlobalPosition.DistanceSquaredTo(center) <= rSq)
				{
					Vector2 push = (enemy.EnemyNode.GlobalPosition - center).Normalized() * 300f;
					enemy.TakeDamage(burstDmg, true, push);
					enemy.ApplySlow(0.45f, 2.6f);
				}
			}
		}

		_vitality?.StartInvulnerability(0.32f);
		SoundManager.Instance?.PlayChronoBurst();
		EventBus.Instance?.EmitWorldPopup(center + new Vector2(0f, -38f), "ONDA CRONO!", new Color("#38f2ff"));
		SpawnShockwaveRing(center, ChronoBurstRadius, new Color("#38f2ff"));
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
		var enemies = GetTree()?.GetNodesInGroup(GroupEnemies);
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

		SpawnShockwaveRing(center, radius, PlayerBoltColor);
	}

	private void SpawnShockwaveRing(Vector2 center, float radius, Color col)
	{
		Node parent = ProjectileContainer is not null && IsInstanceValid(ProjectileContainer)
			? ProjectileContainer
			: GetTree()?.CurrentScene ?? (Node)this;

		var wave = new Node2D { Position = center, ZIndex = 8 };
		float p = 0f;
		wave.Draw += () =>
		{
			float r = Mathf.Lerp(12f, radius, p);
			wave.DrawArc(Vector2.Zero, r, 0f, Mathf.Tau, 32, new Color(col, 1f - p), 3.5f);
			wave.DrawCircle(Vector2.Zero, r * 0.35f, new Color(col, 0.18f * (1f - p)));
		};
		parent.AddChild(wave);
		Tween tw = wave.CreateTween();
		tw.TweenMethod(Callable.From<float>(v =>
		{
			p = v;
			wave.QueueRedraw();
		}), 0f, 1f, 0.25f);
		tw.TweenCallback(Callable.From(wave.QueueFree));
	}

	private static Color GetWeaponAccent(WeaponKind kind) => kind switch
	{
		WeaponKind.ScatterNova => ScatterBoltColor,
		WeaponKind.RailLance => RailBoltColor,
		WeaponKind.VoidGlaive => GlaiveBoltColor,
		_ => PlayerBoltColor
	};

	public override void _Draw()
	{
		if (_player is null || _player.IsDead)
		{
			return;
		}

		WeaponKind weapon = RunManager.Instance?.ActiveWeapon ?? WeaponKind.PulseCarbine;
		Color accent = GetWeaponAccent(weapon);
		float barrelLength = weapon == WeaponKind.RailLance ? 25f : (weapon == WeaponKind.ScatterNova ? 17f : 20f);
		float barrelWidth = weapon == WeaponKind.ScatterNova ? 3.5f : (weapon == WeaponKind.RailLance ? 2.6f : 2.2f);

		Vector2 muzzleStart = _aimDir * (10f - _recoilOffset * 0.5f);
		Vector2 muzzleTip = _aimDir * (barrelLength - _recoilOffset * 0.5f);
		Vector2 perp = new(-_aimDir.Y, _aimDir.X);

		// Tactical laser sight
		DrawLine(muzzleTip, muzzleTip + _aimDir * (weapon == WeaponKind.RailLance ? 140f : 72f), new Color(accent, 0.22f), 1f);
		DrawLine(muzzleStart, muzzleTip, new Color("#1c2433"), 6.5f);
		DrawLine(muzzleStart, muzzleTip, accent, barrelWidth);
		DrawCircle(muzzleTip + perp * 0.1f, _recoilOffset > 3.5f ? 5.2f : 2.4f, _recoilOffset > 3.5f ? accent : Colors.White);

		// Orbital Satellites
		int satCount = GetOrbitalSatelliteCount();
		if (satCount > 0)
		{
			for (int i = 0; i < satCount; i++)
			{
				bool ready = _satelliteCooldowns[i] <= 0f;
				float a = _orbitalAngle + i * (Mathf.Tau / satCount);
				Vector2 pos = Vector2.FromAngle(a) * OrbitalRadius;
				Color satCol = ready ? new Color("#38f2ff") : new Color("#38f2ff", 0.22f);
				DrawCircle(pos, 6f, new Color(satCol, ready ? 0.25f : 0.08f));
				DrawCircle(pos, 3.6f, satCol);
				if (ready)
				{
					DrawCircle(pos, 1.5f, Colors.White);
				}
			}
		}
	}
}
