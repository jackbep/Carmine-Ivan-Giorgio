using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Components;
using CarmineGame.Resources;
using CarmineGame.Visuals;
using Godot;

namespace CarmineGame.Combat;

/// <summary>
/// Manages equipped prosthetics across the 4 anatomical slots (Arm, Shoulder, Back, Head),
/// mounts their procedural visual geometry into <see cref="PlayerVisualRig"/> sockets,
/// and drives Shoulder/Back/Head prosthetic passive &amp; active behaviors.
/// </summary>
public partial class ProstheticRig : Node2D
{
	private static readonly StringName GroupEnemies = new("enemies");
	private static readonly StringName GroupSecrets = new("secret_walls");
	private static readonly NodePath StatSheetPath = new("StatSheet");
	private static readonly NodePath VitalityPath = new("VitalityComponent");

	private readonly Dictionary<ProstheticSlot, ProstheticData> _equipped = new();
	private readonly List<ProstheticData> _unlockedArmProsthetics = new();
	private readonly Dictionary<ProstheticSlot, Node2D> _socketVisuals = new();

	private CharacterBody2d? _player;
	private PlayerVisualRig? _visualRig;
	private StatSheet? _statSheet;
	private VitalityComponent? _vitality;

	private float _turretCooldown;
	private float _clusterCooldown;
	private float _twinDroneCooldown;
	private int _twinDroneSide;
	private float _glidePhase;
	private float _slashFlashTimer;
	private float _slashAngle;
	private float _recoilOffset;
	private Vector2 _aimDir = Vector2.Right;
	private Node2D? _lockedTarget;

	public Node2D? ProjectileContainer { get; set; }
	public IReadOnlyDictionary<ProstheticSlot, ProstheticData> Equipped => _equipped;
	public IReadOnlyList<ProstheticData> UnlockedArms => _unlockedArmProsthetics;

	public event Action? OnProstheticsChanged;

	public override void _Ready()
	{
		_player = GetParent<CharacterBody2d>();
		_statSheet = _player?.GetNodeOrNull<StatSheet>(StatSheetPath);
		_vitality = _player?.GetNodeOrNull<VitalityComponent>(VitalityPath);
	}

	public override void _ExitTree()
	{
		OnProstheticsChanged = null;
		_lockedTarget = null;
		_player = null;
		_visualRig = null;
		_statSheet = null;
		_vitality = null;
	}

	public void BindVisualRig(PlayerVisualRig rig)
	{
		_visualRig = rig;
		_visualRig.EnsureSockets();
		RebuildAllSocketVisuals();
	}

	public ProstheticData? GetEquipped(ProstheticSlot slot) =>
		_equipped.TryGetValue(slot, out ProstheticData? data) ? data : null;

	public bool HasProsthetic(string prostheticId)
	{
		foreach (var kv in _equipped)
		{
			if (kv.Value.ProstheticId == prostheticId)
			{
				return true;
			}
		}

		return false;
	}

	public int GetOffensiveProstheticCount()
	{
		int count = 0;
		if (_equipped.ContainsKey(ProstheticSlot.Arm)) count++;
		if (_equipped.ContainsKey(ProstheticSlot.Shoulder)) count++;
		return count;
	}

	public void EquipProsthetic(ProstheticData data, bool announce = true)
	{
		if (data is null)
		{
			return;
		}

		if (data.Slot == ProstheticSlot.Arm)
		{
			bool alreadyUnlocked = false;
			for (int i = 0; i < _unlockedArmProsthetics.Count; i++)
			{
				if (_unlockedArmProsthetics[i].ProstheticId == data.ProstheticId)
				{
					alreadyUnlocked = true;
					break;
				}
			}

			if (!alreadyUnlocked)
			{
				_unlockedArmProsthetics.Add(data);
			}
		}

		// Remove previous modifiers from the replaced slot
		if (_equipped.TryGetValue(data.Slot, out ProstheticData? prev) && _statSheet is not null && IsInstanceValid(_statSheet))
		{
			_statSheet.RemoveModifiersBySource(new StringName($"prosthetic_{prev.ProstheticId}"));
		}

		_equipped[data.Slot] = data;

		if (_statSheet is not null && IsInstanceValid(_statSheet))
		{
			for (int i = 0; i < data.Modifiers.Count; i++)
			{
				StatModifier mod = data.Modifiers[i];
				if (mod is not null)
				{
					_statSheet.AddModifier(mod);
				}
			}
		}

		// Sync RunManager active weapon & prosthetic list
		if (RunManager.Instance is not null)
		{
			RunManager.Instance.RegisterEquippedProsthetic(data);
			if (data.Slot == ProstheticSlot.Arm)
			{
				WeaponKind mapped = MapStyleToWeaponKind(data.Style);
				RunManager.Instance.UnlockOrSelectWeapon(mapped);
			}
		}

		RebuildSocketVisual(data.Slot);
		OnProstheticsChanged?.Invoke();

		if (announce && _player is not null && IsInstanceValid(_player))
		{
			EventBus.Instance?.EmitWorldPopup(
				_player.GlobalPosition + _player.CollisionCenterOffset + new Vector2(0f, -40f),
				$"INNESTO: {data.Title.ToUpperInvariant()}",
				data.AccentColor);
		}
	}

	public void CycleArmProsthetic(int step = 1)
	{
		if (_unlockedArmProsthetics.Count <= 1)
		{
			return;
		}

		ProstheticData? current = GetEquipped(ProstheticSlot.Arm);
		int idx = 0;
		if (current is not null)
		{
			for (int i = 0; i < _unlockedArmProsthetics.Count; i++)
			{
				if (_unlockedArmProsthetics[i].ProstheticId == current.ProstheticId)
				{
					idx = i;
					break;
				}
			}
		}

		int next = (idx + step % _unlockedArmProsthetics.Count + _unlockedArmProsthetics.Count) % _unlockedArmProsthetics.Count;
		EquipProsthetic(_unlockedArmProsthetics[next], announce: true);
	}

	public void SetAimAndRecoil(Vector2 aimDir, float recoilOffset)
	{
		_aimDir = aimDir;
		_recoilOffset = recoilOffset;
		if (_socketVisuals.TryGetValue(ProstheticSlot.Arm, out Node2D? armVis) && IsInstanceValid(armVis))
		{
			armVis.QueueRedraw();
		}
	}

	public void TriggerSlashVisual(float angle)
	{
		_slashFlashTimer = 0.16f;
		_slashAngle = angle;
		if (_socketVisuals.TryGetValue(ProstheticSlot.Arm, out Node2D? armVis) && IsInstanceValid(armVis))
		{
			armVis.QueueRedraw();
		}
	}

	public void OnPlayerFired()
	{
		if (_player is null || _statSheet is null)
		{
			return;
		}

		if (HasProsthetic("cluster_launcher") && _clusterCooldown <= 0f)
		{
			float cdScale = Mathf.Clamp(_statSheet.GetStat(StatType.AbilityCooldownScale), 0.35f, 2.0f);
			_clusterCooldown = 1.65f * cdScale;
			FireClusterMissiles();
		}
	}

	public void OnPlayerDash(Vector2 center, float facingDir)
	{
		if (_player is null || _statSheet is null)
		{
			return;
		}

		if (HasProsthetic("kinetic_thruster"))
		{
			float dmg = _statSheet.GetStat(StatType.BulletDamage) * 1.45f;
			_player.Weapon?.TriggerDashShockwave(center - new Vector2(facingDir * 18f, 0f), 115f, dmg);
			SoundManager.Instance?.PlayExplosion();
		}

		if (HasProsthetic("dorsal_discharge"))
		{
			_player.Weapon?.FireCounterBolts(center, 5);
		}
	}

	public void OnPlayerSlide(Vector2 center)
	{
		if (_player is null || _statSheet is null) return;
		if (HasProsthetic("dorsal_discharge"))
		{
			_player.Weapon?.FireCounterBolts(center, 4);
		}
	}

	public bool IsGlideActive(bool isOnFloor, float velocityY, bool jumpHeld)
	{
		return !isOnFloor && velocityY > 20f && jumpHeld && HasProsthetic("phase_wings");
	}

	public override void _Process(double delta)
	{
		if (_player is null || !IsInstanceValid(_player) || _player.IsDead)
		{
			return;
		}

		float dt = (float)delta;
		if (_turretCooldown > 0f) _turretCooldown = MathF.Max(0f, _turretCooldown - dt);
		if (_clusterCooldown > 0f) _clusterCooldown = MathF.Max(0f, _clusterCooldown - dt);
		if (_twinDroneCooldown > 0f) _twinDroneCooldown = MathF.Max(0f, _twinDroneCooldown - dt);
		if (_slashFlashTimer > 0f)
		{
			_slashFlashTimer = MathF.Max(0f, _slashFlashTimer - dt);
			if (_socketVisuals.TryGetValue(ProstheticSlot.Arm, out Node2D? armVis) && IsInstanceValid(armVis))
			{
				armVis.QueueRedraw();
			}
		}

		_glidePhase += dt * 7f;

		if (HasProsthetic("auto_turret") && _turretCooldown <= 0f)
		{
			TryFireAutoTurret();
		}

		if (HasProsthetic("twin_micro_drone") && _twinDroneCooldown <= 0f)
		{
			TryFireTwinDrone();
		}

		if (HasProsthetic("predictive_visor"))
		{
			_lockedTarget = FindNearestEnemy(_player.GlobalPosition + _player.CollisionCenterOffset, 560f);
			QueueRedraw();
		}
		else if (_lockedTarget is not null)
		{
			_lockedTarget = null;
			QueueRedraw();
		}
	}

	private void TryFireAutoTurret()
	{
		if (_player is null || _statSheet is null)
		{
			return;
		}

		Vector2 origin = _visualRig is not null && IsInstanceValid(_visualRig)
			? _visualRig.ShoulderSocket.GlobalPosition
			: _player.GlobalPosition + _player.CollisionCenterOffset + new Vector2(0f, -16f);

		Node2D? target = FindNearestEnemy(origin, 480f);
		if (target is null || !IsInstanceValid(target))
		{
			return;
		}

		float cdScale = Mathf.Clamp(_statSheet.GetStat(StatType.AbilityCooldownScale), 0.35f, 2.0f);
		_turretCooldown = 0.72f * cdScale;

		Vector2 dir = (target.GlobalPosition - origin).Normalized();
		float dmg = _statSheet.GetStat(StatType.BulletDamage) * 0.68f * (RunManager.Instance?.WeaponDamageBonusMultiplier ?? 1f);
		float speed = MathF.Max(540f, _statSheet.GetStat(StatType.BulletSpeed) * 0.9f);

		Node parent = ProjectileContainer is not null && IsInstanceValid(ProjectileContainer)
			? ProjectileContainer
			: GetTree()?.CurrentScene ?? _player.GetParent() ?? (Node)_player;

		var proj = new Projectile();
		proj.Setup(
			origin + dir * 10f,
			dir * speed,
			dmg,
			isPlayerProjectile: true,
			color: new Color("#38f2ff"),
			radius: 4.0f,
			lifetime: 1.6f,
			isCrit: GD.Randf() < _statSheet.GetStat(StatType.CritChance),
			homingStrength: 4.2f,
			homingTarget: target);
		parent.AddChild(proj);
		SoundManager.Instance?.PlayShoot();
	}

	private void TryFireTwinDrone()
	{
		if (_player is null || _statSheet is null) return;
		Vector2 baseOrigin = _visualRig is not null && IsInstanceValid(_visualRig)
			? _visualRig.ShoulderSocket.GlobalPosition
			: _player.GlobalPosition + _player.CollisionCenterOffset + new Vector2(0f, -18f);
		_twinDroneSide = 1 - _twinDroneSide;
		Vector2 origin = baseOrigin + new Vector2(_twinDroneSide == 0 ? -10f : 10f, -8f);

		Node2D? target = FindNearestEnemy(origin, 500f);
		if (target is null || !IsInstanceValid(target)) return;

		float cdScale = Mathf.Clamp(_statSheet.GetStat(StatType.AbilityCooldownScale), 0.35f, 2.0f);
		_twinDroneCooldown = 0.42f * cdScale;

		Vector2 dir = (target.GlobalPosition - origin).Normalized();
		float dmg = _statSheet.GetStat(StatType.BulletDamage) * 0.52f * (RunManager.Instance?.WeaponDamageBonusMultiplier ?? 1f);
		float speed = MathF.Max(580f, _statSheet.GetStat(StatType.BulletSpeed) * 0.95f);

		Node parent = ProjectileContainer is not null && IsInstanceValid(ProjectileContainer)
			? ProjectileContainer
			: GetTree()?.CurrentScene ?? _player.GetParent() ?? (Node)_player;

		var proj = new Projectile();
		proj.Setup(origin, dir * speed, dmg, true, new Color("#64dfdf"), 3.6f, 1.5f, GD.Randf() < _statSheet.GetStat(StatType.CritChance), homingStrength: 5.5f, homingTarget: target);
		parent.AddChild(proj);
	}

	private void FireClusterMissiles()
	{
		if (_player is null || _statSheet is null)
		{
			return;
		}

		Vector2 origin = _visualRig is not null && IsInstanceValid(_visualRig)
			? _visualRig.ShoulderSocket.GlobalPosition
			: _player.GlobalPosition + _player.CollisionCenterOffset + new Vector2(0f, -16f);

		Node parent = ProjectileContainer is not null && IsInstanceValid(ProjectileContainer)
			? ProjectileContainer
			: GetTree()?.CurrentScene ?? _player.GetParent() ?? (Node)_player;

		float dmg = _statSheet.GetStat(StatType.BulletDamage) * 0.75f;
		float speed = MathF.Max(460f, _statSheet.GetStat(StatType.BulletSpeed) * 0.72f);

		for (int i = -1; i <= 1; i++)
		{
			float angle = -Mathf.Pi * 0.5f + i * 0.48f + (_player.FacingDirection > 0 ? 0.25f : -0.25f);
			Vector2 dir = Vector2.FromAngle(angle);
			var proj = new Projectile();
			proj.Setup(
				origin,
				dir * speed,
				dmg,
				isPlayerProjectile: true,
				color: new Color("#ff5e7e"),
				radius: 4.6f,
				lifetime: 2.1f,
				explosionRadius: 42f,
				homingStrength: 7.5f);
			parent.AddChild(proj);
		}
	}

	private Node2D? FindNearestEnemy(Vector2 from, float maxRange)
	{
		var enemies = GetTree()?.GetNodesInGroup(GroupEnemies);
		if (enemies is null)
		{
			return null;
		}

		Node2D? best = null;
		float bestSq = maxRange * maxRange;
		foreach (Node node in enemies)
		{
			if (node is IDamageableEnemy enemy && enemy.IsAlive)
			{
				float dSq = enemy.EnemyNode.GlobalPosition.DistanceSquaredTo(from);
				if (dSq < bestSq)
				{
					bestSq = dSq;
					best = enemy.EnemyNode;
				}
			}
		}

		return best;
	}

	private void RebuildAllSocketVisuals()
	{
		RebuildSocketVisual(ProstheticSlot.Arm);
		RebuildSocketVisual(ProstheticSlot.Shoulder);
		RebuildSocketVisual(ProstheticSlot.Back);
		RebuildSocketVisual(ProstheticSlot.Head);
	}

	private void RebuildSocketVisual(ProstheticSlot slot)
	{
		if (_visualRig is null || !IsInstanceValid(_visualRig))
		{
			return;
		}

		if (_socketVisuals.TryGetValue(slot, out Node2D? existing) && IsInstanceValid(existing))
		{
			existing.QueueFree();
		}
		_socketVisuals.Remove(slot);

		if (!_equipped.TryGetValue(slot, out ProstheticData? data))
		{
			return;
		}

		Node2D socket = slot switch
		{
			ProstheticSlot.Arm => _visualRig.ArmSocket,
			ProstheticSlot.Shoulder => _visualRig.ShoulderSocket,
			ProstheticSlot.Back => _visualRig.BackSocket,
			_ => _visualRig.HeadSocket
		};

		var vis = new Node2D { Name = $"Graft_{slot}" };
		ProstheticAttackStyle style = data.Style;
		Color col = data.AccentColor;

		vis.Draw += () => DrawProstheticGraphic(vis, style, col);
		socket.AddChild(vis);
		_socketVisuals[slot] = vis;
		vis.QueueRedraw();
	}

	private void DrawProstheticGraphic(Node2D canvas, ProstheticAttackStyle style, Color col)
	{
		Color dark = new("#151b28");
		float recoil = _recoilOffset * 0.45f;

		switch (style)
		{
			case ProstheticAttackStyle.PulseBolt:
				canvas.DrawLine(new Vector2(2f - recoil, 0f), new Vector2(18f - recoil, 0f), dark, 6f);
				canvas.DrawLine(new Vector2(4f - recoil, 0f), new Vector2(18f - recoil, 0f), col, 2.4f);
				canvas.DrawCircle(new Vector2(18f - recoil, 0f), 2.2f, Colors.White);
				break;

			case ProstheticAttackStyle.ScatterShot:
				canvas.DrawRect(new Rect2(2f - recoil, -4f, 15f, 8f), dark);
				canvas.DrawRect(new Rect2(2f - recoil, -4f, 15f, 8f), col, false, 1.6f);
				canvas.DrawLine(new Vector2(14f - recoil, -2f), new Vector2(20f - recoil, -3.5f), col, 2.5f);
				canvas.DrawLine(new Vector2(14f - recoil, 2f), new Vector2(20f - recoil, 3.5f), col, 2.5f);
				break;

			case ProstheticAttackStyle.MeleeSlash:
				canvas.DrawLine(new Vector2(2f, 0f), new Vector2(16f, -3f), dark, 5f);
				canvas.DrawLine(new Vector2(6f, -1f), new Vector2(24f, -4f), col, 2.8f);
				canvas.DrawLine(new Vector2(14f, -2f), new Vector2(26f, -4f), Colors.White, 1.5f);
				if (_slashFlashTimer > 0f)
				{
					float t = _slashFlashTimer / 0.16f;
					canvas.DrawArc(new Vector2(12f, 0f), 46f, -1.05f, 1.05f, 18, new Color(col, t * 0.85f), 5f * t);
					canvas.DrawArc(new Vector2(12f, 0f), 48f, -0.85f, 0.85f, 14, new Color(Colors.White, t), 2f);
				}
				break;

			case ProstheticAttackStyle.LaserBeam:
				canvas.DrawLine(new Vector2(2f - recoil, 0f), new Vector2(24f - recoil, 0f), dark, 6.5f);
				canvas.DrawLine(new Vector2(4f - recoil, -1.5f), new Vector2(23f - recoil, -1.5f), col, 1.8f);
				canvas.DrawLine(new Vector2(4f - recoil, 1.5f), new Vector2(23f - recoil, 1.5f), col, 1.8f);
				canvas.DrawCircle(new Vector2(24f - recoil, 0f), 2.8f, Colors.White);
				break;

			case ProstheticAttackStyle.BouncingMortar:
				canvas.DrawRect(new Rect2(1f - recoil, -4.5f, 17f, 9f), dark);
				canvas.DrawRect(new Rect2(1f - recoil, -4.5f, 17f, 9f), col, false, 1.8f);
				canvas.DrawCircle(new Vector2(19f - recoil, 0f), 3.6f, col);
				break;

			case ProstheticAttackStyle.AutoTurret:
				canvas.DrawCircle(new Vector2(-2f, -6f), 5.5f, dark);
				canvas.DrawArc(new Vector2(-2f, -6f), 5.5f, 0f, Mathf.Tau, 12, col, 1.6f);
				canvas.DrawLine(new Vector2(2f, -6f), new Vector2(10f, -6f), col, 2.2f);
				break;

			case ProstheticAttackStyle.ClusterMissile:
				canvas.DrawRect(new Rect2(-7f, -9f, 11f, 8f), dark);
				canvas.DrawRect(new Rect2(-7f, -9f, 11f, 8f), col, false, 1.5f);
				canvas.DrawCircle(new Vector2(-3f, -5f), 1.6f, col);
				canvas.DrawCircle(new Vector2(1f, -5f), 1.6f, col);
				break;

			case ProstheticAttackStyle.KineticThruster:
				canvas.DrawRect(new Rect2(-8f, -6f, 8f, 12f), dark);
				canvas.DrawRect(new Rect2(-8f, -6f, 8f, 12f), col, false, 1.5f);
				canvas.DrawLine(new Vector2(-8f, -3f), new Vector2(-14f, -4f), col, 2f);
				canvas.DrawLine(new Vector2(-8f, 3f), new Vector2(-14f, 4f), col, 2f);
				break;

			case ProstheticAttackStyle.PhaseWings:
				float flap = MathF.Sin(_glidePhase) * 2.5f;
				canvas.DrawLine(new Vector2(-2f, -3f), new Vector2(-18f, -13f + flap), col, 2.2f);
				canvas.DrawLine(new Vector2(-2f, 2f), new Vector2(-15f, 1f + flap * 0.6f), new Color(col, 0.7f), 1.8f);
				break;

			case ProstheticAttackStyle.PredictiveVisor:
				canvas.DrawArc(new Vector2(3f, -1f), 6.5f, -0.7f, 0.7f, 8, col, 2.2f);
				canvas.DrawLine(new Vector2(-2f, -6f), new Vector2(4f, -6f), col, 1.6f);
				break;

			case ProstheticAttackStyle.RailPiercer:
				canvas.DrawLine(new Vector2(2f - recoil, 0f), new Vector2(28f - recoil, 0f), dark, 7f);
				canvas.DrawLine(new Vector2(5f - recoil, -2f), new Vector2(28f - recoil, -2f), col, 1.6f);
				canvas.DrawLine(new Vector2(5f - recoil, 2f), new Vector2(28f - recoil, 2f), col, 1.6f);
				canvas.DrawCircle(new Vector2(28f - recoil, 0f), 3.0f, Colors.White);
				break;

			case ProstheticAttackStyle.NeedleBurst:
				canvas.DrawRect(new Rect2(2f - recoil, -3f, 14f, 6f), dark);
				canvas.DrawLine(new Vector2(14f - recoil, -2f), new Vector2(22f - recoil, -2f), col, 1.5f);
				canvas.DrawLine(new Vector2(14f - recoil, 0f), new Vector2(24f - recoil, 0f), Colors.White, 1.5f);
				canvas.DrawLine(new Vector2(14f - recoil, 2f), new Vector2(22f - recoil, 2f), col, 1.5f);
				break;

			case ProstheticAttackStyle.PlasmaBomb:
				canvas.DrawRect(new Rect2(1f - recoil, -5f, 16f, 10f), dark);
				canvas.DrawRect(new Rect2(1f - recoil, -5f, 16f, 10f), col, false, 1.8f);
				canvas.DrawCircle(new Vector2(18f - recoil, 0f), 4.2f, col);
				break;

			case ProstheticAttackStyle.VoltaicArcBlade:
				canvas.DrawLine(new Vector2(2f, 0f), new Vector2(18f, -4f), dark, 5.5f);
				canvas.DrawLine(new Vector2(6f, -2f), new Vector2(27f, -6f), col, 2.8f);
				canvas.DrawLine(new Vector2(6f, 2f), new Vector2(24f, 3f), new Color("#38f2ff"), 2.0f);
				if (_slashFlashTimer > 0f)
				{
					float t = _slashFlashTimer / 0.16f;
					canvas.DrawArc(new Vector2(14f, 0f), 54f, -1.25f, 1.25f, 20, new Color(col, t * 0.9f), 5.5f * t);
				}
				break;

			case ProstheticAttackStyle.TwinDrone:
				canvas.DrawCircle(new Vector2(-4f, -8f), 4.2f, dark);
				canvas.DrawArc(new Vector2(-4f, -8f), 4.2f, 0f, Mathf.Tau, 10, col, 1.6f);
				canvas.DrawCircle(new Vector2(5f, -11f), 4.2f, dark);
				canvas.DrawArc(new Vector2(5f, -11f), 4.2f, 0f, Mathf.Tau, 10, col, 1.6f);
				break;

			case ProstheticAttackStyle.DorsalDischarge:
				canvas.DrawRect(new Rect2(-9f, -7f, 9f, 14f), dark);
				canvas.DrawRect(new Rect2(-9f, -7f, 9f, 14f), col, false, 1.6f);
				canvas.DrawLine(new Vector2(-9f, -4f), new Vector2(-16f, -7f), col, 2.2f);
				canvas.DrawLine(new Vector2(-9f, 0f), new Vector2(-17f, 0f), Colors.White, 2.0f);
				canvas.DrawLine(new Vector2(-9f, 4f), new Vector2(-16f, 7f), col, 2.2f);
				break;
		}
	}

	public override void _Draw()
	{
		if (!HasProsthetic("predictive_visor") || _player is null)
		{
			return;
		}

		// Lock-on reticle on nearest enemy
		if (_lockedTarget is not null && IsInstanceValid(_lockedTarget))
		{
			Vector2 localTarget = ToLocal(_lockedTarget.GlobalPosition);
			Color retCol = new("#ffe066");
			const float r = 18f;
			DrawArc(localTarget, r, 0f, Mathf.Tau, 16, new Color(retCol, 0.45f), 1.2f);
			DrawLine(localTarget + new Vector2(-r - 4f, 0f), localTarget + new Vector2(-r + 4f, 0f), retCol, 1.8f);
			DrawLine(localTarget + new Vector2(r - 4f, 0f), localTarget + new Vector2(r + 4f, 0f), retCol, 1.8f);
			DrawLine(localTarget + new Vector2(0f, -r - 4f), localTarget + new Vector2(0f, -r + 4f), retCol, 1.8f);
			DrawLine(localTarget + new Vector2(0f, r - 4f), localTarget + new Vector2(0f, r + 4f), retCol, 1.8f);
		}

		// Highlight secret walls / hidden rooms in range
		var secrets = GetTree()?.GetNodesInGroup(GroupSecrets);
		if (secrets is not null)
		{
			Color secCol = new("#4ef29b");
			foreach (Node s in secrets)
			{
				if (s is Node2D sNode && IsInstanceValid(sNode))
				{
					Vector2 lp = ToLocal(sNode.GlobalPosition);
					if (lp.LengthSquared() < 680f * 680f)
					{
						DrawArc(lp, 20f + MathF.Sin(_glidePhase) * 3f, 0f, Mathf.Tau, 16, new Color(secCol, 0.65f), 1.6f);
					}
				}
			}
		}
	}

	public static WeaponKind MapStyleToWeaponKind(ProstheticAttackStyle style) => style switch
	{
		ProstheticAttackStyle.ScatterShot or ProstheticAttackStyle.NeedleBurst => WeaponKind.ScatterNova,
		ProstheticAttackStyle.LaserBeam or ProstheticAttackStyle.RailPiercer => WeaponKind.RailLance,
		ProstheticAttackStyle.BouncingMortar or ProstheticAttackStyle.PlasmaBomb => WeaponKind.VoidGlaive,
		_ => WeaponKind.PulseCarbine
	};
}
