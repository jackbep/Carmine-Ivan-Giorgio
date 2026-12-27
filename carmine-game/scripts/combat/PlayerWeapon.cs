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
	private ProstheticRig? _prostheticRig;
	private InventoryComponent? _inventory;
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
	public Vector2 AimDirection => _aimDir;

	public override void _Ready()
	{
		_player = GetParent<CharacterBody2d>();
		_statSheet = _player?.GetNodeOrNull<StatSheet>(StatSheetPath);
		_vitality = _player?.GetNodeOrNull<VitalityComponent>(VitalityPath);
		_prostheticRig = _player?.GetNodeOrNull<ProstheticRig>("ProstheticRig");
		_inventory = _player?.GetNodeOrNull<InventoryComponent>("InventoryComponent");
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
				if (_prostheticRig is not null && _prostheticRig.UnlockedArms.Count > 1)
				{
					_prostheticRig.CycleArmProsthetic(1);
				}
				else
				{
					RunManager.Instance?.CycleWeapon(1);
				}
			}
			else if (mb.ButtonIndex == MouseButton.WheelDown)
			{
				if (_prostheticRig is not null && _prostheticRig.UnlockedArms.Count > 1)
				{
					_prostheticRig.CycleArmProsthetic(-1);
				}
				else
				{
					RunManager.Instance?.CycleWeapon(-1);
				}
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
			if (_prostheticRig is not null && _prostheticRig.UnlockedArms.Count > 1)
			{
				_prostheticRig.CycleArmProsthetic(1);
				SoundManager.Instance?.PlayOrbPickup();
			}
			else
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
		}
		_prevWeaponKeyDown = weaponKeyDown;

		bool burstKeyDown = Input.IsKeyPressed(Key.F);
		if (burstKeyDown && !_prevBurstKeyDown && _chronoBurstTimer <= 0f)
		{
			TriggerChronoBurst();
		}
		_prevBurstKeyDown = burstKeyDown;

		UpdateAimDirection();
		_prostheticRig?.SetAimAndRecoil(_aimDir, _recoilOffset);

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

		ProstheticData? armProsthetic = _prostheticRig?.GetEquipped(ProstheticSlot.Arm);
		ProstheticAttackStyle armStyle = armProsthetic?.Style ?? ProstheticAttackStyle.PulseBolt;
		WeaponKind weapon = RunManager.Instance?.ActiveWeapon ?? WeaponKind.PulseCarbine;

		float rateMult = armStyle switch
		{
			ProstheticAttackStyle.ScatterShot => 0.56f,
			ProstheticAttackStyle.LaserBeam => 0.48f,
			ProstheticAttackStyle.RailPiercer => 0.40f,
			ProstheticAttackStyle.NeedleBurst => 1.35f,
			ProstheticAttackStyle.MeleeSlash => 0.82f,
			ProstheticAttackStyle.VoltaicArcBlade => 0.76f,
			ProstheticAttackStyle.BouncingMortar => 0.50f,
			ProstheticAttackStyle.PlasmaBomb => 0.46f,
			_ => 1.0f
		};
		float dmgMult = armStyle switch
		{
			ProstheticAttackStyle.ScatterShot => 0.48f,
			ProstheticAttackStyle.LaserBeam => 2.20f,
			ProstheticAttackStyle.RailPiercer => 2.55f,
			ProstheticAttackStyle.NeedleBurst => 0.42f,
			ProstheticAttackStyle.MeleeSlash => 1.65f,
			ProstheticAttackStyle.VoltaicArcBlade => 1.80f,
			ProstheticAttackStyle.BouncingMortar => 1.60f,
			ProstheticAttackStyle.PlasmaBomb => 1.85f,
			_ => 1.0f
		};
		float speedMult = armStyle switch
		{
			ProstheticAttackStyle.ScatterShot => 0.92f,
			ProstheticAttackStyle.LaserBeam => 1.85f,
			ProstheticAttackStyle.RailPiercer => 2.15f,
			ProstheticAttackStyle.NeedleBurst => 1.30f,
			ProstheticAttackStyle.MeleeSlash or ProstheticAttackStyle.VoltaicArcBlade => 0.95f,
			ProstheticAttackStyle.BouncingMortar or ProstheticAttackStyle.PlasmaBomb => 0.72f,
			_ => 1.0f
		};

		float styleScale = 1.0f + (RunManager.Instance?.StyleChroniclerBonus ?? 0f);
		float fireRate = MathF.Max(0.4f, _statSheet.GetStat(StatType.FireRate) * rateMult * styleScale);
		_fireCooldown = 1.0f / fireRate;
		_recoilOffset = armStyle is ProstheticAttackStyle.LaserBeam or ProstheticAttackStyle.RailPiercer or ProstheticAttackStyle.ScatterShot ? 9.5f
			: (armStyle == ProstheticAttackStyle.NeedleBurst ? 2.5f : 6.0f);
		_shotCounter++;

		float baseDmg = _statSheet.GetStat(StatType.BulletDamage) * dmgMult * styleScale * (RunManager.Instance?.WeaponDamageBonusMultiplier ?? 1f);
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
		float critChance = Mathf.Clamp(_statSheet.GetStat(StatType.CritChance)
			+ (armStyle == ProstheticAttackStyle.LaserBeam ? 0.18f : 0f)
			+ (RunManager.Instance?.IsTimeDilationActive == true ? 0.25f : 0f), 0f, 0.95f);
		if (_player.ConsumeDodgeCritBuff())
		{
			critChance = 1.0f;
		}

		float critMult = MathF.Max(1.25f, _statSheet.GetStat(StatType.CritDamage));
		int extraProj = Math.Max(0, Mathf.RoundToInt(_statSheet.GetStat(StatType.ProjectileCount)) - 1);
		int count = armStyle == ProstheticAttackStyle.ScatterShot ? Math.Clamp(5 + extraProj, 5, 11)
			: (armStyle == ProstheticAttackStyle.NeedleBurst ? Math.Clamp(3 + extraProj, 3, 7) : Math.Clamp(1 + extraProj, 1, 9));
		int pierce = Math.Max(0, Mathf.RoundToInt(_statSheet.GetStat(StatType.ProjectilePierce))
			+ (armStyle == ProstheticAttackStyle.LaserBeam ? 3 : (armStyle == ProstheticAttackStyle.RailPiercer ? 5 : 0)));
		int bounce = Math.Max(0, Mathf.RoundToInt(_statSheet.GetStat(StatType.ProjectileBounce))
			+ (armStyle == ProstheticAttackStyle.BouncingMortar ? 3 : (armStyle == ProstheticAttackStyle.PlasmaBomb ? 2 : 0)));
		float explosionRadius = MathF.Max(0f, _statSheet.GetStat(StatType.ExplosionRadius))
			+ (armStyle == ProstheticAttackStyle.BouncingMortar ? 48f : (armStyle == ProstheticAttackStyle.PlasmaBomb ? 72f : 0f));
		int chainCount = Math.Max(0, Mathf.RoundToInt(_statSheet.GetStat(StatType.ChainLightningCount))
			+ (armStyle == ProstheticAttackStyle.VoltaicArcBlade ? 2 : 0));
		float cryoDuration = MathF.Max(0f, _statSheet.GetStat(StatType.CryoDuration));
		float homing = weapon == WeaponKind.VoidGlaive && armStyle is not (ProstheticAttackStyle.BouncingMortar or ProstheticAttackStyle.PlasmaBomb) ? 5.8f : 0f;
		float knockScale = armStyle == ProstheticAttackStyle.ScatterShot ? 1.55f : (armStyle is ProstheticAttackStyle.LaserBeam or ProstheticAttackStyle.RailPiercer ? 1.85f : 1.0f);
		float gravityScale = armStyle is ProstheticAttackStyle.BouncingMortar or ProstheticAttackStyle.PlasmaBomb ? 0.58f : 0f;

		float echoChance = Mathf.Clamp(_statSheet.GetStat(StatType.EchoShotChance), 0f, 0.85f);
		bool triggerEcho = (echoChance > 0f && GD.Randf() < echoChance) || (_inventory?.HasDoublePulse == true && _shotCounter % 2 == 0);

		float vampHeal = 0f;
		if (RunManager.Instance is not null && RunManager.Instance.HasRelic("vampiric_hourglass") && (_shotCounter % 4 == 0))
		{
			vampHeal = 1.6f * RunManager.Instance.GetRelicStacks("vampiric_hourglass");
		}

		Vector2 spawnOrigin = _player.GlobalPosition + _player.CollisionCenterOffset + _aimDir * 16f;
		Color weaponColor = armProsthetic?.AccentColor ?? GetWeaponAccent(weapon);

		if (armStyle is ProstheticAttackStyle.MeleeSlash or ProstheticAttackStyle.VoltaicArcBlade)
		{
			ExecuteMeleeSlashAndDeflect(spawnOrigin, baseDmg, critChance, critMult, weaponColor, armStyle == ProstheticAttackStyle.VoltaicArcBlade ? 88f : 72f, chainCount);
		}
		else
		{
			float spreadStep = armStyle == ProstheticAttackStyle.ScatterShot ? 0.11f
				: (armStyle == ProstheticAttackStyle.NeedleBurst ? 0.045f : (count > 1 ? 0.14f : 0f));
			float startAngle = -spreadStep * (count - 1) * 0.5f;
			float baseAngle = _aimDir.Angle();

			SpawnShotVolley(
				spawnOrigin, baseAngle, startAngle, spreadStep, count,
				bulletSpeed, baseDmg, critChance, critMult, weaponColor,
				armStyle is ProstheticAttackStyle.LaserBeam or ProstheticAttackStyle.RailPiercer ? 6.2f
					: (armStyle is ProstheticAttackStyle.BouncingMortar or ProstheticAttackStyle.PlasmaBomb ? 6.8f
					: (armStyle == ProstheticAttackStyle.NeedleBurst ? 3.5f : 4.8f)),
				armStyle == ProstheticAttackStyle.ScatterShot ? 1.15f : 2.3f,
				pierce, bounce, explosionRadius, chainCount, vampHeal, homing, cryoDuration, knockScale, gravityScale);

			if (armStyle is ProstheticAttackStyle.LaserBeam or ProstheticAttackStyle.RailPiercer)
			{
				SpawnLaserBeamTrace(spawnOrigin, _aimDir, weaponColor);
			}
		}

		if (triggerEcho)
		{
			float baseAngle = _aimDir.Angle();
			float spreadStep = armStyle == ProstheticAttackStyle.ScatterShot ? 0.11f : (count > 1 ? 0.14f : 0f);
			float startAngle = -spreadStep * (count - 1) * 0.5f;
			SpawnShotVolley(
				spawnOrigin - _aimDir * 8f, baseAngle + 0.04f, startAngle, spreadStep, Math.Max(1, count / 2),
				bulletSpeed * 1.05f, baseDmg * 0.65f, critChance, critMult, new Color("#a8f9ff"),
				4.4f, 1.8f, pierce, bounce, 0f, 0, 0f, homing, cryoDuration, 0.6f, gravityScale);
		}

		_prostheticRig?.OnPlayerFired();
		SoundManager.Instance?.PlayShoot();
	}

	private void ExecuteMeleeSlashAndDeflect(Vector2 origin, float baseDmg, float critChance, float critMult, Color accent, float slashRadius = 72f, int chainCount = 0)
	{
		if (_player is null)
		{
			return;
		}

		_prostheticRig?.TriggerSlashVisual(_aimDir.Angle());
		Vector2 slashCenter = _player.GlobalPosition + _player.CollisionCenterOffset + _aimDir * 30f;
		float rSq = slashRadius * slashRadius;

		// 1) Cleave enemies in frontal arc
		var enemies = GetTree()?.GetNodesInGroup(GroupEnemies);
		if (enemies is not null)
		{
			foreach (Node node in enemies)
			{
				if (node is IDamageableEnemy enemy && enemy.IsAlive)
				{
					Vector2 toEnemy = enemy.EnemyNode.GlobalPosition - (_player.GlobalPosition + _player.CollisionCenterOffset);
					if (toEnemy.LengthSquared() <= (slashRadius + 24f) * (slashRadius + 24f) && toEnemy.Normalized().Dot(_aimDir) > -0.2f)
					{
						bool isCrit = GD.Randf() < critChance;
						float finalDmg = isCrit ? baseDmg * critMult : baseDmg;
						enemy.TakeDamage(finalDmg, isCrit, _aimDir * 240f);
						SoundManager.Instance?.PlayHit(isCrit);
					}
				}
			}
		}

		// 2) Deflect enemy projectiles back at higher speed & damage!
		int deflected = 0;
		var projectiles = GetTree()?.GetNodesInGroup(GroupEnemyProjectiles);
		if (projectiles is not null)
		{
			foreach (Node node in projectiles)
			{
				if (node is Projectile proj && IsInstanceValid(proj) && proj.GlobalPosition.DistanceSquaredTo(slashCenter) <= rSq)
				{
					if (proj.DeflectByPlayer(_aimDir, 1.70f, 2.5f))
					{
						deflected++;
					}
				}
			}
		}

		if (deflected > 0)
		{
			SoundManager.Instance?.PlayPerfectDodge();
			RunManager.Instance?.AddStylePoints(16f * deflected);
			_inventory?.TriggerTacticalSlowMo(0.06f, 0.45f);
			EventBus.Instance?.EmitWorldPopup(slashCenter + new Vector2(0f, -24f), $"PARRY x{deflected}!", new Color("#4ef29b"));
		}

		// 3) Short-range energy crescent wave projectile
		SpawnShotVolley(
			origin, _aimDir.Angle(), 0f, 0f, 1,
			580f, baseDmg * 0.55f, critChance, critMult, accent,
			6.0f, 0.38f, 2, 0, 0f, chainCount, 0f, 0f, 0f, 1.2f, 0f);
	}

	private void SpawnLaserBeamTrace(Vector2 origin, Vector2 dir, Color col)
	{
		Node parent = ProjectileContainer is not null && IsInstanceValid(ProjectileContainer)
			? ProjectileContainer
			: GetTree()?.CurrentScene ?? (Node)this;

		var beam = new Line2D
		{
			Width = 4.5f,
			DefaultColor = new Color(col, 0.78f),
			ZIndex = 7
		};
		beam.AddPoint(origin);
		beam.AddPoint(origin + dir * 420f);
		parent.AddChild(beam);

		Tween tw = beam.CreateTween();
		tw.TweenProperty(beam, "modulate:a", 0f, 0.14f);
		tw.TweenCallback(Callable.From(beam.QueueFree));
	}

	public void FireHyperSlideDarts(Vector2 origin, float facingDir)
	{
		if (_statSheet is null)
		{
			return;
		}

		float dmg = _statSheet.GetStat(StatType.BulletDamage) * 0.85f;
		float spd = MathF.Max(680f, _statSheet.GetStat(StatType.BulletSpeed) * 1.15f);
		float angle = facingDir >= 0f ? 0f : Mathf.Pi;
		SpawnShotVolley(
			origin + new Vector2(facingDir * 12f, 4f), angle, -0.06f, 0.12f, 2,
			spd, dmg, _statSheet.GetStat(StatType.CritChance), _statSheet.GetStat(StatType.CritDamage),
			new Color("#38f2ff"), 4.5f, 1.2f, 2, 0, 0f, 0, 0f, 0f, 0f, 0.9f, 0f);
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
		float knockScale,
		float gravityScale = 0f)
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
				knockbackScale: knockScale,
				gravityScale: gravityScale);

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

		ProstheticData? arm = _prostheticRig?.GetEquipped(ProstheticSlot.Arm);
		WeaponKind weapon = RunManager.Instance?.ActiveWeapon ?? WeaponKind.PulseCarbine;
		Color accent = arm?.AccentColor ?? GetWeaponAccent(weapon);
		float barrelLength = weapon == WeaponKind.RailLance ? 25f : (weapon == WeaponKind.ScatterNova ? 17f : 20f);

		Vector2 muzzleTip = _aimDir * (barrelLength - _recoilOffset * 0.5f);

		// Tactical laser sight
		DrawLine(muzzleTip, muzzleTip + _aimDir * (weapon == WeaponKind.RailLance ? 140f : 72f), new Color(accent, 0.22f), 1f);

		if (arm is null)
		{
			float barrelWidth = weapon == WeaponKind.ScatterNova ? 3.5f : (weapon == WeaponKind.RailLance ? 2.6f : 2.2f);
			Vector2 muzzleStart = _aimDir * (10f - _recoilOffset * 0.5f);
			Vector2 perp = new(-_aimDir.Y, _aimDir.X);
			DrawLine(muzzleStart, muzzleTip, new Color("#1c2433"), 6.5f);
			DrawLine(muzzleStart, muzzleTip, accent, barrelWidth);
			DrawCircle(muzzleTip + perp * 0.1f, _recoilOffset > 3.5f ? 5.2f : 2.4f, _recoilOffset > 3.5f ? accent : Colors.White);
		}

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
