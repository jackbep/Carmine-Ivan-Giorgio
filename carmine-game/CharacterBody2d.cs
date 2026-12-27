using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Combat;
using CarmineGame.Components;
using CarmineGame.Resources;
using CarmineGame.Visuals;
using Godot;

public partial class CharacterBody2d : CharacterBody2D
{
	[Signal]
	public delegate void DashChargesChangedEventHandler(int currentCharges, int maxCharges);

	[ExportCategory("Movimento e Sprint")]
	[Export] public float WalkSpeed = 520.0f;
	[Export] public float SprintSpeed = 780.0f;
	[Export] public float MomentumBuildRate = 115.0f;
	[Export] public float MomentumDecayRate = 950.0f;
	[Export] public float CrouchSpeed = 280.0f;
	[Export] public float GroundAcceleration = 4400.0f;
	[Export] public float GroundFriction = 4200.0f;
	[Export] public float AirAcceleration = 3100.0f;
	[Export] public float AirFriction = 2000.0f;

	[ExportCategory("Accovacciata (Crouch)")]
	[Export(PropertyHint.Range, "0.35,0.85,0.05")] public float CrouchHeightMultiplier = 0.55f;
	[Export(PropertyHint.Range, "0.35,1.00,0.02")] public float CrouchVisualScaleY = 0.96f;
	[Export] public float CrouchDashSpeed = 760.0f;
	[Export] public float CrouchDashDuration = 0.21f;
	[Export] public float SlideFriction = 140.0f;
	[Export] public float SlideMinSpeed = 320.0f;
	[Export] public float SlideMaxDuration = 1.25f;
	[Export] public Color SlideTint = new(0.65f, 0.90f, 1.0f, 1.0f);
	[Export] public float SlideAfterimageInterval = 0.045f;
	[Export] public float SlideAfterimageFadeDuration = 0.11f;
	[Export(PropertyHint.Range, "0.0,1.0,0.05")] public float SlideAfterimageAlpha = 0.35f;

	[ExportCategory("Aggrappo e Risalita Bordi (Grab)")]
	[Export] public bool EnableLedgeGrab = true;
	[Export] public float LedgeReachDistance = 12.0f;
	[Export] public float LedgeHeadClearance = 18.0f;
	[Export] public float LedgeMaxGrabHeight = 20.0f;
	[Export] public float LedgeHangOffsetY = 14.0f;
	[Export] public float LedgeHangWallGap = 2.0f;
	[Export] public float LedgeClimbDuration = 0.22f;
	[Export] public float LedgeClimbExitSpeed = 160.0f;
	[Export] public Vector2 LedgeJumpVelocity = new(420.0f, -540.0f);
	[Export] public float LedgeRegrabCooldown = 0.22f;
	[Export] public bool AutoClimbOnGrab = false;

	[ExportCategory("Salto Reattivo e Discesa")]
	[Export] public int MaxJumps = 2;
	[Export] public float JumpVelocity = -580.0f;
	[Export] public float DoubleJumpVelocity = -540.0f;
	[Export] public float JumpCutMultiplier = 0.45f;
	[Export] public float FallGravityMultiplier = 1.85f;
	[Export] public float MaxFallSpeed = 950.0f;
	[Export] public float FastFallGravityMultiplier = 3.20f;
	[Export] public float FastFallMaxSpeed = 1450.0f;
	[Export] public float CoyoteTime = 0.10f;
	[Export] public float JumpBufferTime = 0.12f;
	[Export] public float ApexHangThreshold = 95.0f;
	[Export] public float ApexGravityMultiplier = 0.55f;

	[ExportCategory("Wall Slide e Wall Jump")]
	[Export] public bool EnableWallSlide = true;
	[Export] public float WallSlideMaxSpeed = 145.0f;
	[Export] public Vector2 WallJumpVelocity = new(540.0f, -560.0f);
	[Export] public float WallCoyoteTime = 0.14f;

	[ExportCategory("Dash ed Effetti")]
	[Export] public float DashSpeed = 820.0f;
	[Export] public float DashDuration = 0.18f;
	[Export] public int MaxDashCharges = 3;
	[Export] public float DashChargeCooldown = 2.00f;
	[Export(PropertyHint.Layers2DPhysics)] public uint DashObstacleCollisionMask = 2;
	[Export(PropertyHint.Layers2DPhysics)] public uint DashPlayerCollisionLayer = 1;
	[Export] public float PostDashInvulnerabilityGrace = 0.12f;
	[Export] public Color DashTint = new(0.45f, 0.85f, 1.0f, 1.0f);
	[Export] public float DashAfterimageInterval = 0.025f;
	[Export] public float DashAfterimageFadeDuration = 0.18f;
	[Export(PropertyHint.Range, "0.0,1.0,0.05")] public float DashAfterimageAlpha = 0.55f;
	[Export] public float SquashStretchRecoverySpeed = 18.0f;

	[ExportCategory("Barra Orbe e Dash Prolungato")]
	[Export] public float MaxOrbEnergy = 100.0f;
	[Export] public float OrbEnergyPerPickup = 34.0f;
	[Export] public float OrbEnergyDrainPerSecond = 62.0f;
	[Export] public float OverdriveDashSpeed = 720.0f;
	[Export] public float OverdriveSpeedBonusMultiplier = 1.15f;
	[Export] public float OverdriveLingeringSpeedDuration = 1.2f;
	[Export] public Color OverdriveDashTint = new(1.0f, 0.78f, 0.25f, 1.0f);

	[ExportCategory("Scia Corsa")]
	[Export] public bool EnableRunTrail = true;
	[Export] public Color RunTrailColor = new(0.85f, 0.95f, 1.0f, 0.55f);
	[Export] public float RunTrailWidth = 10.0f;
	[Export] public float RunTrailMinSpeed = 90.0f;
	[Export] public float RunTrailPointSpacing = 6.0f;
	[Export] public float RunTrailFadeDuration = 0.25f;
	[Export] public int RunTrailMaxPoints = 22;

	[ExportCategory("Telecamera")]
	[Export] public bool ManageCamera = true;
	[Export] public float CameraSmoothingSpeed = 8.5f;
	[Export(PropertyHint.Range, "0.25,4.0,0.05")] public float CameraZoom = 1.0f;
	[Export] public bool AutoReloadOnDeath = false;

	private const int UnconstrainedCameraLimit = 10_000_000;
	private const double DeathReloadDelaySeconds = 0.5;
	private const float LandingSquashMinFallSpeed = 80.0f;
	private const float SurfaceModifierGraceSeconds = 0.05f;
	private const float OrbBarWidth = 96.0f;
	private const float OrbBarHeight = 5.0f;

	private static readonly StringName ActionMoveLeft = new("move_left");
	private static readonly StringName ActionMoveRight = new("move_right");
	private static readonly StringName ActionMoveUp = new("move_up");
	private static readonly StringName ActionMoveDown = new("move_down");
	private static readonly StringName ActionCrouch = new("crouch");
	private static readonly StringName ActionJump = new("jump");
	private static readonly StringName ActionDash = new("dash");
	private static readonly StringName ActionSprint = new("sprint");
	private static readonly StringName ActionTimeDilation = new("time_dilation");

	private static readonly NodePath VitalityComponentPath = new("VitalityComponent");
	private static readonly NodePath StatSheetPath = new("StatSheet");
	private static readonly NodePath AnimatedSpritePath = new("AnimatedSprite2D");
	private static readonly NodePath CollisionShapePath = new("CollisionShape2D");
	private static readonly NodePath ModulateAlphaPath = new("modulate:a");
	private static readonly StringName AnimIdle = new("idle");
	private static readonly StringName AnimWalk = new("walk");
	private static readonly StringName AnimJump = new("jump");
	private static readonly StringName AnimCrouch = new("crouch");
	private static readonly StringName AnimSlide = new("slide");
	private static readonly StringName AnimDash = new("dash");
	private static readonly StringName AnimGrab = new("grab");

	private VitalityComponent? _vitalityComponent;
	private StatSheet? _statSheet;
	private InventoryComponent? _inventory;
	private PlayerWeapon? _weapon;
	private ProstheticRig? _prostheticRig;
	private PlayerVisualRig? _visualRig;
	private CharacterArchetype _archetype = CharacterArchetype.Get(CharacterId.Vector);
	private Camera2D? _camera;
	private AnimatedSprite2D? _sprite;
	private CollisionShape2D? _collisionShape;
	private Shape2D? _standingShape;
	private PhysicsShapeQueryParameters2D? _standUpQuery;
	private PhysicsRayQueryParameters2D? _ledgeRayQuery;
	private Godot.Collections.Array<Rid>? _excludeRids;
	private SceneTreeTimer? _reloadTimer;
	private Line2D? _activeRunTrail;

	private CanvasLayer? _topHudLayer;
	private Label? _speedCounterLabel;
	private Label? _orbBarLabel;
	private Label? _dashPipsLabel;
	private Label? _abilityHudLabel;
	private ColorRect? _orbBarFill;
	private int _lastDisplayedSpeed = -1;
	private float _lastDisplayedOrbRatio = -1f;
	private int _lastDisplayedDashCharges = -1;
	private int _lastDisplayedMaxDashCharges = -1;
	private int _lastDisplayedBurstState = -2;
	private float _perfectDodgeCooldown;
	private ulong _lastDodgedSourceId;
	private float _kineticShieldTimer;
	private bool _dodgeCritBuffActive;
	private float _hyperSlideShotCooldown;

	private Vector2 _baseVisualScale = Vector2.One;
	private Vector2 _baseVisualPosition = Vector2.Zero;
	private Color _baseVisualModulate = Colors.White;
	private float _visualBottomOffset;
	private bool _baseFlipH;

	private Vector2 _baseCollisionPosition = Vector2.Zero;
	private Vector2 _baseRectSize = Vector2.Zero;
	private float _baseCapsuleHeight;
	private float _baseCapsuleRadius;
	private float _baseShapeHalfHeight;
	private float _baseShapeHalfWidth;
	private uint _baseCollisionLayer;
	private uint _baseCollisionMask;

	private bool _isDead;
	private bool _wasOnFloor;
	private bool _isCrouching;
	private bool _isCrouchDashing;
	private bool _isOverdriveDashing;
	private bool _isSliding;
	private float _slideTimer;
	private float _slideGhostTimer;
	private float _facingDirection = 1.0f;
	private float _lastAirVerticalVelocity;
	private Vector2 _squashStretch = Vector2.One;

	// Stato aggrappo e risalita bordo ("grab")
	private bool _isGrabbingLedge;
	private bool _isClimbingLedge;
	private float _ledgeClimbElapsed;
	private float _ledgeClimbTotalDuration;
	private float _ledgeRegrabTimer;
	private float _ledgeSideDir = 1.0f;
	private Node2D? _ledgePlatformBody;
	private Vector2 _ledgeLocalAnchor;
	private Vector2 _ledgeClimbStartGlobal;
	private Vector2 _ledgeClimbEndGlobal;

	private int _jumpsRemaining;
	private float _coyoteTimer;
	private float _jumpBufferTimer;
	private float _dashTimer;
	private int _currentDashCharges;
	private float _dashChargeTimer;
	private float _postDashGraceTimer;
	private float _ghostSpawnTimer;
	private float _orbEnergy;

	private float _momentumBonusSpeed;
	private float _surfaceSpeedMultiplier = 1.0f;
	private float _surfaceTractionMultiplier = 1.0f;
	private float _surfaceModifierTimer;
	private float _speedBoostMultiplier = 1.0f;
	private float _speedBoostTimer;

	private float _externalGravityMultiplier = 1.0f;
	private float _externalWindX;

	private bool _isWallSliding;
	private float _wallCoyoteTimer;
	private float _lastWallNormalX;
	private float _wallJumpLockTimer;
	private float _wallDustTimer;
	private float _dropThroughTimer;
	private float _dashJumpWindowTimer;
	private bool _wasFastFalling;

	public bool IsCrouching => _isCrouching;
	public bool IsWallSliding => _isWallSliding;
	public bool IsGrabbingLedge => _isGrabbingLedge || _isClimbingLedge;
	public PlayerWeapon? Weapon => _weapon;
	public ProstheticRig? Prosthetics => _prostheticRig;
	public InventoryComponent? Inventory => _inventory;
	public PlayerVisualRig? VisualRig => _visualRig;
	public CharacterArchetype ActiveArchetype => _archetype;
	public bool IsDashing => _dashTimer > 0f || _isOverdriveDashing;
	public bool IsInvulnerable => _dashTimer > 0f || _isOverdriveDashing || _postDashGraceTimer > 0f;
	public bool IsDead => _isDead;
	public float FacingDirection => _facingDirection;
	public Vector2 CollisionCenterOffset => _baseCollisionPosition;
	public int JumpsRemaining => _jumpsRemaining;
	public int MaxJumpCount => EffectiveMaxJumps;
	public int CurrentDashCharges => _currentDashCharges;
	public int MaxDashChargeCount => EffectiveMaxDashCharges;
	public float OrbEnergy => _orbEnergy;
	public float OrbEnergyRatio => MaxOrbEnergy > 0f ? Mathf.Clamp(_orbEnergy / MaxOrbEnergy, 0f, 1f) : 0f;
	public float DashChargeProgress => _currentDashCharges >= EffectiveMaxDashCharges
	? 1.0f
	: 1.0f - Mathf.Clamp(_dashChargeTimer / Mathf.Max(0.01f, EffectiveDashCooldown), 0f, 1f);
	public bool HasKineticShieldReady => RunManager.Instance?.HasRelic("kinetic_shield") == true && _kineticShieldTimer <= 0f;

	public bool ConsumeDodgeCritBuff()
	{
		if (!_dodgeCritBuffActive)
		{
			return false;
		}

		_dodgeCritBuffActive = false;
		return true;
	}

	private int EffectiveMaxJumps
	{
		get
		{
			int bonus = _statSheet is not null && IsInstanceValid(_statSheet)
				? Mathf.RoundToInt(_statSheet.GetStat(StatType.ExtraJumps))
				: 0;
			return Mathf.Max(1, MaxJumps + bonus);
		}
	}

	private int EffectiveMaxDashCharges
	{
		get
		{
			int baseCharges = _archetype.BaseDashCharges > 0 ? _archetype.BaseDashCharges : MaxDashCharges;
			int bonus = _statSheet is not null && IsInstanceValid(_statSheet)
				? Mathf.RoundToInt(_statSheet.GetStat(StatType.ExtraDashCharges))
				: 0;
			return Mathf.Max(1, baseCharges + bonus);
		}
	}

	private float EffectiveMoveSpeedScale
	{
		get
		{
			if (_statSheet is null || !IsInstanceValid(_statSheet))
			{
				return 1.0f;
			}

			float baseSpd = MathF.Max(1f, _statSheet.GetBaseStat(StatType.MoveSpeed));
			return Mathf.Clamp(_statSheet.GetStat(StatType.MoveSpeed) / baseSpd, 0.3f, 3.0f);
		}
	}

	private float EffectiveDashCooldown
	{
		get
		{
			float styleMult = RunManager.Instance?.StyleDashCooldownMultiplier ?? 1.0f;
			if (_statSheet is null || !IsInstanceValid(_statSheet))
			{
				return DashChargeCooldown * _archetype.DashCooldownScale * styleMult;
			}

			float baseCd = MathF.Max(0.05f, _statSheet.GetBaseStat(StatType.DashCooldown));
			return Mathf.Clamp(DashChargeCooldown * _archetype.DashCooldownScale * styleMult * (_statSheet.GetStat(StatType.DashCooldown) / baseCd), 0.25f, 5.0f);
		}
	}

	private bool HasCrouchAnimation => _sprite?.SpriteFrames is not null && _sprite.SpriteFrames.HasAnimation(AnimCrouch);
	private bool HasSlideAnimation => _sprite?.SpriteFrames is not null && _sprite.SpriteFrames.HasAnimation(AnimSlide);
	private bool HasDashAnimation => _sprite?.SpriteFrames is not null && _sprite.SpriteFrames.HasAnimation(AnimDash);
	private bool HasGrabAnimation => _sprite?.SpriteFrames is not null && _sprite.SpriteFrames.HasAnimation(AnimGrab);

	public override void _Ready()
	{
		AddToGroup("player");
		_baseCollisionLayer = CollisionLayer;
		_baseCollisionMask = CollisionMask;

		_statSheet = GetNodeOrNull<StatSheet>(StatSheetPath);
		if (_statSheet is not null && IsInstanceValid(_statSheet))
		{
			_statSheet.OnStatChanged += HandleStatChanged;
		}

		_archetype = CharacterArchetype.Get(RunManager.Instance?.ActiveCharacter ?? CharacterId.Vector);
		ApplyArchetypeStats();

		_jumpsRemaining = EffectiveMaxJumps;
		_currentDashCharges = EffectiveMaxDashCharges;

		_vitalityComponent = GetNodeOrNull<VitalityComponent>(VitalityComponentPath);
		if (_vitalityComponent is not null && IsInstanceValid(_vitalityComponent))
		{
			_vitalityComponent.OnVitalityDepleted += HandleDeath;
		}
		else
		{
			GD.PushWarning($"{nameof(CharacterBody2d)} on '{Name}' could not find child {nameof(VitalityComponent)}.");
		}

		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnPlayerDamaged += HandlePlayerDamagedVisual;
		}

		InitializeCollisionShape();
		InitializeVisualNodes();
		CreateTopScreenHud();

		_visualRig = new PlayerVisualRig
		{
			Name = "PlayerVisualRig",
			Position = _baseCollisionPosition,
			ZIndex = 2
		};
		AddChild(_visualRig);
		_visualRig.ApplyArchetypeColors(_archetype);

		_prostheticRig = new ProstheticRig { Name = "ProstheticRig", Position = _baseCollisionPosition, ZIndex = 4 };
		AddChild(_prostheticRig);
		_prostheticRig.BindVisualRig(_visualRig);

		_inventory = new InventoryComponent { Name = "InventoryComponent" };
		AddChild(_inventory);
		_inventory.BindProstheticRig(_prostheticRig);

		_weapon = new PlayerWeapon { Name = "PlayerWeapon" };
		AddChild(_weapon);

		// Equip archetype starting prosthetics
		for (int i = 0; i < _archetype.StartingProsthetics.Count; i++)
		{
			ProstheticData? pData = ProstheticCatalog.GetById(_archetype.StartingProsthetics[i]);
			if (pData is not null)
			{
				_prostheticRig.EquipProsthetic(pData, announce: false);
			}
		}

		if (ManageCamera)
		{
			EnsureCamera();
		}
	}

	private void ApplyArchetypeStats()
	{
		if (_statSheet is null || !IsInstanceValid(_statSheet))
		{
			return;
		}

		_statSheet.SetBaseStat(StatType.MaxVitality, _archetype.MaxVitality);
		_statSheet.SetBaseStat(StatType.VitalityDecayRate, _archetype.VitalityDecayRate);
		_statSheet.SetBaseStat(StatType.VitalityGainKill, _archetype.VitalityGainKill);
		_statSheet.SetBaseStat(StatType.VitalityGainDodge, _archetype.VitalityGainDodge);

		var archSrc = new StringName("archetype_passive");
		_statSheet.RemoveModifiersBySource(archSrc);

		if (!Mathf.IsEqualApprox(_archetype.MoveSpeedScale, 1.0f))
		{
			_statSheet.AddModifier(new StatModifier(StatType.MoveSpeed, ModifierOperation.Multiply, _archetype.MoveSpeedScale, archSrc));
		}

		if (!Mathf.IsEqualApprox(_archetype.DamageTakenMultiplier, 1.0f))
		{
			_statSheet.AddModifier(new StatModifier(StatType.DamageTakenMultiplier, ModifierOperation.Multiply, _archetype.DamageTakenMultiplier, archSrc));
		}

		if (!Mathf.IsEqualApprox(_archetype.DamageScale, 1.0f))
		{
			_statSheet.AddModifier(new StatModifier(StatType.BulletDamage, ModifierOperation.Multiply, _archetype.DamageScale, archSrc));
		}

		if (!Mathf.IsEqualApprox(_archetype.FireRateScale, 1.0f))
		{
			_statSheet.AddModifier(new StatModifier(StatType.FireRate, ModifierOperation.Multiply, _archetype.FireRateScale, archSrc));
		}
	}

	public override void _ExitTree()
	{
		if (_vitalityComponent is not null && IsInstanceValid(_vitalityComponent))
		{
			_vitalityComponent.OnVitalityDepleted -= HandleDeath;
		}

		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnPlayerDamaged -= HandlePlayerDamagedVisual;
		}

		if (_statSheet is not null && IsInstanceValid(_statSheet))
		{
			_statSheet.OnStatChanged -= HandleStatChanged;
		}

		if (_reloadTimer is not null && IsInstanceValid(_reloadTimer))
		{
			_reloadTimer.Timeout -= HandleReloadTimeout;
		}

		if (_activeRunTrail is not null && IsInstanceValid(_activeRunTrail))
		{
			_activeRunTrail.QueueFree();
		}

		_activeRunTrail = null;
		_reloadTimer = null;
		_ledgePlatformBody = null;
	}

	public void SetProjectileContainer(Node2D? container)
	{
		if (_weapon is not null && IsInstanceValid(_weapon))
		{
			_weapon.ProjectileContainer = container;
		}

		if (_prostheticRig is not null && IsInstanceValid(_prostheticRig))
		{
			_prostheticRig.ProjectileContainer = container;
		}
	}

	public void NotifyPerfectDodge(Vector2 pos, ulong sourceId)
	{
		if (_isDead || (_perfectDodgeCooldown > 0f && _lastDodgedSourceId == sourceId))
		{
			return;
		}

		_perfectDodgeCooldown = 0.36f;
		_lastDodgedSourceId = sourceId;
		_dodgeCritBuffActive = true;

		EventBus.Instance?.EmitPerfectDodgePerformed(pos);
		SoundManager.Instance?.PlayPerfectDodge();
		EventBus.Instance?.EmitWorldPopup(GlobalPosition + _baseCollisionPosition + new Vector2(0f, -34f), "SCHIVATA PERFETTA!", new Color("#4ef29b"));

		// Brief tactical slow-mo + expanding wave ring
		_inventory?.TriggerTacticalSlowMo(0.10f, 0.50f);
		_weapon?.TriggerDashShockwave(GlobalPosition + _baseCollisionPosition, 85f, 0f);

		if (RunManager.Instance is not null && RunManager.Instance.HasRelic("temporal_parry"))
		{
			int stacks = RunManager.Instance.GetRelicStacks("temporal_parry");
			int maxCharges = EffectiveMaxDashCharges;
			if (_currentDashCharges < maxCharges)
			{
				_currentDashCharges = Mathf.Min(maxCharges, _currentDashCharges + 1);
				EmitSignal(SignalName.DashChargesChanged, _currentDashCharges, maxCharges);
			}

			_weapon?.FireCounterBolts(GlobalPosition + _baseCollisionPosition, 4 * stacks);
		}
	}

	public bool TryConsumeKineticShield()
	{
		if (RunManager.Instance is null || !RunManager.Instance.HasRelic("kinetic_shield") || _kineticShieldTimer > 0f)
		{
			return false;
		}

		_kineticShieldTimer = 10.0f;
		_vitalityComponent?.StartInvulnerability(0.85f);
		SoundManager.Instance?.PlayPerfectDodge();
		EventBus.Instance?.EmitWorldPopup(GlobalPosition + _baseCollisionPosition + new Vector2(0f, -34f), "SCUDO CINETICO!", new Color("#38f2ff"));
		return true;
	}

	private void HandleStatChanged(StatType stat, float newValue)
	{
		if (stat == StatType.ExtraDashCharges)
		{
			int maxCharges = EffectiveMaxDashCharges;
			_currentDashCharges = Mathf.Min(maxCharges, _currentDashCharges + 1);
			EmitSignal(SignalName.DashChargesChanged, _currentDashCharges, maxCharges);
			UpdateTopHud();
		}
	}

	public Camera2D EnsureCamera()
	{
		if (_camera is null || !IsInstanceValid(_camera))
		{
			foreach (Node child in GetChildren())
			{
				if (child is Camera2D existing)
				{
					_camera = existing;
					break;
				}
			}

			if (_camera is null)
			{
				_camera = new Camera2D { Name = "PlayerCamera" };
				AddChild(_camera);
			}
		}

		_camera.Position = _baseCollisionPosition;
		_camera.AnchorMode = Camera2D.AnchorModeEnum.DragCenter;
		_camera.ProcessCallback = Camera2D.Camera2DProcessCallback.Physics;
		_camera.DragHorizontalEnabled = false;
		_camera.DragVerticalEnabled = false;
		_camera.PositionSmoothingEnabled = false;
		_camera.LimitSmoothed = false;
		_camera.LimitLeft = -UnconstrainedCameraLimit;
		_camera.LimitTop = -UnconstrainedCameraLimit;
		_camera.LimitRight = UnconstrainedCameraLimit;
		_camera.LimitBottom = UnconstrainedCameraLimit;
		float zoom = Mathf.Clamp(CarmineGame.Autoload.SettingsManager.Instance?.CameraZoom ?? CameraZoom, 0.4f, 2.0f);
		_camera.Zoom = new Vector2(zoom, zoom);
		_camera.MakeCurrent();
		return _camera;
	}

	public void SetFacingDirection(float direction)
	{
		if (Mathf.Abs(direction) <= 0.01f)
		{
			return;
		}

		_facingDirection = Mathf.Sign(direction);
		ApplyVisualTransform();
	}

	public void AddOrbEnergy(float amount = -1f)
	{
		float gain = amount > 0f ? amount : OrbEnergyPerPickup;
		_orbEnergy = Mathf.Clamp(_orbEnergy + gain, 0f, Mathf.Max(1f, MaxOrbEnergy));
		UpdateTopHud();
	}

	public void ApplySurfaceModifier(float speedMultiplier, float tractionMultiplier)
	{
		_surfaceSpeedMultiplier = Mathf.Max(0.05f, speedMultiplier);
		_surfaceTractionMultiplier = Mathf.Max(0.05f, tractionMultiplier);
		_surfaceModifierTimer = SurfaceModifierGraceSeconds;

		if (speedMultiplier < 0.85f)
		{
			_momentumBonusSpeed *= 0.65f;
		}
	}

	public void ApplySpeedBoost(float speedMultiplier, float duration)
	{
		_speedBoostMultiplier = Mathf.Max(0.1f, speedMultiplier);
		_speedBoostTimer = Mathf.Max(_speedBoostTimer, duration);
	}

	public void OnObstacleHitSlowdown(float keepRatio = 0.25f)
	{
		float clamped = Mathf.Clamp(keepRatio, 0f, 1f);
		_momentumBonusSpeed *= clamped;
		Velocity = new Vector2(Velocity.X * Mathf.Max(0.45f, clamped), Velocity.Y);
	}

	public void SetLevelPhysicsModifiers(float gravityMultiplier, float windX)
	{
		_externalGravityMultiplier = Mathf.Clamp(gravityMultiplier, 0.35f, 2.0f);
		_externalWindX = windX;
	}

	public void ResetMovementModifiers()
	{
		CancelLedgeState(0f);
		_momentumBonusSpeed = 0.0f;
		_surfaceSpeedMultiplier = 1.0f;
		_surfaceTractionMultiplier = 1.0f;
		_surfaceModifierTimer = 0.0f;
		_speedBoostMultiplier = 1.0f;
		_speedBoostTimer = 0.0f;
		_externalGravityMultiplier = 1.0f;
		_externalWindX = 0.0f;
		_isWallSliding = false;
		_wallCoyoteTimer = 0.0f;
		_wallJumpLockTimer = 0.0f;
		_dropThroughTimer = 0.0f;
		_dashJumpWindowTimer = 0.0f;
		_wasFastFalling = false;
	}

	public override void _PhysicsProcess(double delta)
	{
		if (_isDead)
		{
			Velocity = Vector2.Zero;
			UpdateTopHud();
			return;
		}

		float dt = (float)delta;
		if (_archetype.HasTimeDilationAbility && IsTimeDilationPressed())
		{
			if (_vitalityComponent is not null && _vitalityComponent.CurrentVitality > 6f && RunManager.Instance?.TryActivateTimeDilation() == true)
			{
				_vitalityComponent.ModifyVitality(-4.0f);
				_weapon?.TriggerDashShockwave(GlobalPosition + _baseCollisionPosition, 160f, 0f);
				EventBus.Instance?.EmitWorldPopup(GlobalPosition + _baseCollisionPosition + new Vector2(0f, -44f), "STASI TEMPORALE (-4s)!", new Color("#7cf7ff"));
			}
		}

		Vector2 velocity = Velocity;
		bool onFloor = IsOnFloor();
		int maxJumps = EffectiveMaxJumps;

		if (_perfectDodgeCooldown > 0f)
		{
			_perfectDodgeCooldown = MathF.Max(0f, _perfectDodgeCooldown - dt);
		}

		if (_kineticShieldTimer > 0f)
		{
			_kineticShieldTimer = MathF.Max(0f, _kineticShieldTimer - dt);
		}

		if (_hyperSlideShotCooldown > 0f)
		{
			_hyperSlideShotCooldown = MathF.Max(0f, _hyperSlideShotCooldown - dt);
		}

		UpdatePlatformModifiers(dt, onFloor);
		UpdateDashCharges(dt);

		if (_ledgeRegrabTimer > 0f)
		{
			_ledgeRegrabTimer = Mathf.Max(0f, _ledgeRegrabTimer - dt);
		}

		if (_wallCoyoteTimer > 0f)
		{
			_wallCoyoteTimer = Mathf.Max(0f, _wallCoyoteTimer - dt);
		}

		if (_wallJumpLockTimer > 0f)
		{
			_wallJumpLockTimer = Mathf.Max(0f, _wallJumpLockTimer - dt);
		}

		if (_dropThroughTimer > 0f)
		{
			_dropThroughTimer = Mathf.Max(0f, _dropThroughTimer - dt);
		}

		if (_dashJumpWindowTimer > 0f)
		{
			_dashJumpWindowTimer = Mathf.Max(0f, _dashJumpWindowTimer - dt);
		}

		_isWallSliding = false;

		if (_postDashGraceTimer > 0f)
		{
			_postDashGraceTimer -= dt;
			if (_postDashGraceTimer <= 0f && _dashTimer <= 0f && !_isOverdriveDashing)
			{
				_postDashGraceTimer = 0f;
				SetDashInvulnerability(false);
			}
		}

		// Gestione dedicata se il personaggio e' aggrappato o sta risalendo un bordo
		if (_isGrabbingLedge || _isClimbingLedge)
		{
			ProcessLedgeGrabAndClimb(dt);
			return;
		}

		_coyoteTimer = onFloor ? CoyoteTime : Mathf.Max(0f, _coyoteTimer - dt);

		if (onFloor)
		{
			_jumpsRemaining = maxJumps;
		}
		else if (_coyoteTimer <= 0f && _jumpsRemaining >= maxJumps)
		{
			_jumpsRemaining = Mathf.Max(0, maxJumps - 1);
		}

		_jumpBufferTimer = Input.IsActionJustPressed(ActionJump)
		? JumpBufferTime
		: Mathf.Max(0f, _jumpBufferTimer - dt);

		if (onFloor && !_wasOnFloor && _lastAirVerticalVelocity > LandingSquashMinFallSpeed)
		{
			float crouchBaseY = HasCrouchAnimation ? 0.98f : CrouchVisualScaleY;
			_squashStretch = _isCrouching
			? new Vector2(1.08f, crouchBaseY * 0.94f)
			: new Vector2(1.22f, 0.80f);
			SpawnLandingDust(_lastAirVerticalVelocity > 620f);

			if (_wasFastFalling && _lastAirVerticalVelocity > 600f
				&& RunManager.Instance is not null && RunManager.Instance.HasRelic("aftershock_slam"))
			{
				int stacks = RunManager.Instance.GetRelicStacks("aftershock_slam");
				_weapon?.TriggerDashShockwave(GlobalPosition + _baseCollisionPosition, 140f, 26f * stacks);
			}

			if (_archetype.SeismicLandingDamage > 0f && _lastAirVerticalVelocity > 520f)
			{
				float dmgScale = _statSheet is not null && IsInstanceValid(_statSheet)
					? _statSheet.GetStat(StatType.BulletDamage) / 14f
					: 1f;
				_weapon?.TriggerDashShockwave(
					GlobalPosition + _baseCollisionPosition + new Vector2(0f, 18f),
					_archetype.SeismicLandingRadius,
					_archetype.SeismicLandingDamage * dmgScale);
				SoundManager.Instance?.PlayExplosion();
			}

			_wasFastFalling = false;
		}

		float inputX = Input.GetAxis(ActionMoveLeft, ActionMoveRight);
		if (_wallJumpLockTimer > 0f)
		{
			inputX = 0f;
		}
		else if (Mathf.Abs(inputX) > 0.01f)
		{
			_facingDirection = Mathf.Sign(inputX);
		}

		bool wantsCrouch = IsCrouchPressed();
		bool dashHeld = Input.IsActionPressed(ActionDash);

		if (_dashTimer <= 0f && !_isOverdriveDashing)
		{
			if (onFloor && wantsCrouch)
			{
				SetCrouching(true);
			}
			else if (_isCrouching && (!wantsCrouch || !onFloor) && CanStandUp())
			{
				SetCrouching(false);
			}
		}

		if (Input.IsActionJustPressed(ActionDash) && _dashTimer <= 0f && !_isOverdriveDashing)
		{
			if (_currentDashCharges > 0)
			{
				StartDash(onFloor && (wantsCrouch || _isCrouching));
			}
			else if (_orbEnergy > 2f)
			{
				StartOverdriveDash(onFloor && (wantsCrouch || _isCrouching));
			}
		}

		// Hyper Dash-Jump: jumping during a ground dash preserves burst speed into a long jump
		if (onFloor && Input.IsActionJustPressed(ActionJump)
			&& (_dashTimer > 0f || _isOverdriveDashing || _dashJumpWindowTimer > 0f)
			&& (!Input.IsActionPressed(ActionMoveDown) || !IsStandingOnOneWay()))
		{
			_dashTimer = 0f;
			_isOverdriveDashing = false;
			_dashJumpWindowTimer = 0f;
			_isCrouchDashing = false;
			_postDashGraceTimer = PostDashInvulnerabilityGrace;
			if (_sprite is not null)
			{
				_sprite.Modulate = _baseVisualModulate;
			}

			if (_isCrouching && CanStandUp())
			{
				SetCrouching(false);
			}

			float burstSpeed = Mathf.Max(Mathf.Abs(velocity.X), DashSpeed * 0.98f);
			velocity.X = _facingDirection * burstSpeed;
			velocity.Y = JumpVelocity * 0.92f;
			_momentumBonusSpeed = Mathf.Max(_momentumBonusSpeed, 145f);
			_jumpsRemaining = Mathf.Max(0, maxJumps - 1);
			_jumpBufferTimer = 0f;
			_coyoteTimer = 0f;
			_squashStretch = new Vector2(1.16f, 0.86f);
			SoundManager.Instance?.PlayJump(false);
			SpawnLandingDust(false);
		}
		else if (_isOverdriveDashing)
		{
			if (!dashHeld || _orbEnergy <= 0f)
			{
				_isOverdriveDashing = false;
				ApplySpeedBoost(OverdriveSpeedBonusMultiplier, OverdriveLingeringSpeedDuration);
				EndDash(onFloor, wantsCrouch);
			}
			else
			{
				_orbEnergy = Mathf.Max(0f, _orbEnergy - OrbEnergyDrainPerSecond * dt);
				if (onFloor && wantsCrouch && !_isCrouching)
				{
					_isCrouchDashing = true;
					SetCrouching(true);
				}

				float minTurbo = OverdriveDashSpeed * Mathf.Max(1.0f, _speedBoostMultiplier);
				float turboSpeed = Mathf.Max(minTurbo, Mathf.Abs(velocity.X));
				velocity.X = _facingDirection * turboSpeed;
				velocity.Y = 0f;
				float dashScaleY = (_isCrouching && HasCrouchAnimation) ? 0.95f : (HasDashAnimation ? 0.96f : 0.72f);
				_squashStretch = new Vector2(1.24f, dashScaleY);

				ApplyVisualTransform();

				_ghostSpawnTimer -= dt;
				if (_ghostSpawnTimer <= 0f)
				{
					SpawnDashAfterimage(OverdriveDashTint);
					_ghostSpawnTimer = DashAfterimageInterval * 0.85f;
				}
			}
		}
		else if (_dashTimer > 0f)
		{
			if (onFloor && wantsCrouch && !_isCrouching)
			{
				_isCrouchDashing = true;
				SetCrouching(true);
				_squashStretch = HasCrouchAnimation
				? new Vector2(1.16f, 0.96f)
				: new Vector2(1.30f, CrouchVisualScaleY * 0.92f);
			}

			_dashTimer -= dt;
			float baseDash = (_isCrouchDashing ? CrouchDashSpeed : DashSpeed) * _speedBoostMultiplier;
			float activeDashSpeed = Mathf.Max(baseDash, Mathf.Abs(velocity.X));
			velocity.X = _facingDirection * activeDashSpeed;
			velocity.Y = 0f;

			ApplyVisualTransform();

			_ghostSpawnTimer -= dt;
			if (_ghostSpawnTimer <= 0f)
			{
				SpawnDashAfterimage(DashTint);
				_ghostSpawnTimer = DashAfterimageInterval;
			}

			if (_dashTimer <= 0f)
			{
				if (dashHeld && _orbEnergy > 1f)
				{
					StartOverdriveDash(_isCrouchDashing);
				}
				else
				{
					EndDash(onFloor, wantsCrouch);
				}
			}
		}
		else
		{
			if (!onFloor)
			{
				bool isDownPressed = Input.IsActionPressed(ActionMoveDown);
				if (Input.IsActionJustPressed(ActionMoveDown) && velocity.Y < 0f)
				{
					velocity.Y *= 0.5f;
				}

				if (isDownPressed && velocity.Y > 360f)
				{
					_wasFastFalling = true;
				}

				float gravityScale = isDownPressed
				? FastFallGravityMultiplier
				: (velocity.Y > 0f ? FallGravityMultiplier : 1.0f);

				if (!isDownPressed && Mathf.Abs(velocity.Y) < ApexHangThreshold && Input.IsActionPressed(ActionJump))
				{
					gravityScale *= ApexGravityMultiplier;
				}

				velocity += GetGravity() * gravityScale * _externalGravityMultiplier * dt;

				if (EnableWallSlide && IsOnWallOnly() && _dropThroughTimer <= 0f)
				{
					Vector2 wallNormal = GetWallNormal();
					if (Mathf.Abs(wallNormal.X) > 0.7f)
					{
						_wallCoyoteTimer = WallCoyoteTime;
						_lastWallNormalX = wallNormal.X;
						if (velocity.Y > 0f && inputX * wallNormal.X < -0.1f)
						{
							_isWallSliding = true;
							_facingDirection = wallNormal.X;
							if (velocity.Y > WallSlideMaxSpeed)
							{
								velocity.Y = WallSlideMaxSpeed;
							}

							_wallDustTimer -= dt;
							if (_wallDustTimer <= 0f)
							{
								_wallDustTimer = 0.08f;
								SpawnWallSlideSpark(wallNormal.X);
							}
						}
					}
				}

				float currentMaxFall = isDownPressed ? FastFallMaxSpeed : MaxFallSpeed;
				if (!isDownPressed && _prostheticRig is not null && _prostheticRig.IsGlideActive(onFloor, velocity.Y, Input.IsActionPressed(ActionJump)))
				{
					currentMaxFall = 115f;
				}
				if (velocity.Y > currentMaxFall)
				{
					velocity.Y = currentMaxFall;
				}
			}

			// One-Way platform drop-through when pressing Down + Jump while standing on a OneWay plank
			bool droppedThrough = false;
			if (onFloor && _dropThroughTimer <= 0f && Input.IsActionPressed(ActionMoveDown) && Input.IsActionJustPressed(ActionJump) && IsStandingOnOneWay())
			{
				GlobalPosition += new Vector2(0f, 8.0f);
				velocity.Y = Mathf.Max(velocity.Y, 180f);
				_coyoteTimer = 0f;
				_jumpBufferTimer = 0f;
				_dropThroughTimer = 0.14f;
				droppedThrough = true;
			}

			if (!droppedThrough && _jumpBufferTimer > 0f)
			{
				bool canGroundJump = _coyoteTimer > 0f;
				if (canGroundJump && _jumpsRemaining > 0)
				{
					if (!_isCrouching || CanStandUp())
					{
						if (_isCrouching)
						{
							SetCrouching(false);
						}

						velocity.Y = JumpVelocity;
						_jumpsRemaining = Mathf.Max(0, maxJumps - 1);
						_jumpBufferTimer = 0f;
						_coyoteTimer = 0f;
						_squashStretch = new Vector2(0.82f, 1.20f);
						SoundManager.Instance?.PlayJump(false);
						SpawnLandingDust(false);
					}
				}
				else if (_wallCoyoteTimer > 0f && EnableWallSlide)
				{
					if (_isCrouching && CanStandUp())
					{
						SetCrouching(false);
					}

					velocity.X = _lastWallNormalX * WallJumpVelocity.X;
					velocity.Y = WallJumpVelocity.Y;
					_facingDirection = _lastWallNormalX;
					_wallCoyoteTimer = 0f;
					_jumpBufferTimer = 0f;
					_wallJumpLockTimer = 0.12f;
					_isWallSliding = false;
					_squashStretch = new Vector2(0.78f, 1.24f);
					SoundManager.Instance?.PlayJump(true);
					SpawnWallSlideSpark(_lastWallNormalX);
				}
				else if (_jumpsRemaining > 0)
				{
					if (!_isCrouching || CanStandUp())
					{
						if (_isCrouching)
						{
							SetCrouching(false);
						}

						velocity.Y = DoubleJumpVelocity;
						_jumpsRemaining--;
						_jumpBufferTimer = 0f;
						_lastAirVerticalVelocity = 0f;
						_squashStretch = new Vector2(0.78f, 1.24f);
						SoundManager.Instance?.PlayJump(true);

						if (_sprite?.SpriteFrames is not null && _sprite.SpriteFrames.HasAnimation(AnimJump))
						{
							_sprite.Stop();
							_sprite.Play(AnimJump);
						}
					}
				}
			}

			if (Input.IsActionJustReleased(ActionJump) && velocity.Y < 0f)
			{
				velocity.Y *= JumpCutMultiplier;
			}

			float accel = onFloor
			? GroundAcceleration * _surfaceTractionMultiplier * Mathf.Max(1.0f, _speedBoostMultiplier)
			: AirAcceleration;
			float friction = onFloor
			? GroundFriction * _surfaceTractionMultiplier
			: AirFriction;

			float crouchTargetSpeed = CrouchSpeed * _surfaceSpeedMultiplier * _speedBoostMultiplier;
			bool canContinueSlide = _isCrouching
			&& onFloor
			&& (_slideTimer > 0f || !CanStandUp())
			&& Mathf.Abs(velocity.X) > Mathf.Max(crouchTargetSpeed + 10f, SlideMinSpeed * 0.65f)
			&& (Mathf.Abs(inputX) <= 0.01f || Mathf.Sign(inputX) == Mathf.Sign(velocity.X));

			if (canContinueSlide)
			{
				_isSliding = true;
				if (CanStandUp())
				{
					_slideTimer -= dt;
				}

				float slideDecel = SlideFriction * 0.55f * _surfaceTractionMultiplier;
				velocity.X = Mathf.MoveToward(velocity.X, Mathf.Sign(velocity.X) * crouchTargetSpeed, slideDecel * dt);

				_squashStretch = (HasSlideAnimation || HasCrouchAnimation)
				? new Vector2(1.06f, 0.97f)
				: new Vector2(1.14f, 0.90f);

				if (_sprite is not null)
				{
					_sprite.Modulate = SlideTint;
				}

				_slideGhostTimer -= dt;
				if (_slideGhostTimer <= 0f)
				{
					SpawnAfterimage(SlideTint, SlideAfterimageAlpha, SlideAfterimageFadeDuration);
					_slideGhostTimer = SlideAfterimageInterval;
				}

				if (_inventory is not null && _inventory.HasHyperSlide && _hyperSlideShotCooldown <= 0f)
				{
					_hyperSlideShotCooldown = 0.24f;
					_weapon?.FireHyperSlideDarts(GlobalPosition + _baseCollisionPosition, _facingDirection);
				}
			}
			else
			{
				if (_isSliding)
				{
					EndSlideVisuals();
				}

				if (_isCrouching)
				{
					_momentumBonusSpeed = Mathf.MoveToward(_momentumBonusSpeed, 0f, MomentumDecayRate * dt);
					if (Mathf.Abs(inputX) > 0.01f)
					{
						velocity.X = Mathf.MoveToward(velocity.X, inputX * crouchTargetSpeed, accel * dt);
					}
					else
					{
						velocity.X = Mathf.MoveToward(velocity.X, 0f, friction * dt);
					}
				}
				else if (Mathf.Abs(inputX) > 0.01f)
				{
					float dirSign = Mathf.Sign(inputX);
					bool reversing = velocity.X * dirSign < -10f;

					bool sprintHeld = InputMap.HasAction(ActionSprint) && Input.IsActionPressed(ActionSprint);
					float sprintRateBoost = sprintHeld ? (_statSheet?.GetStat(StatType.SprintMultiplier) ?? 1.4f) : 1.0f;

					if (reversing)
					{
						_momentumBonusSpeed = 0f;
					}
					else if (Mathf.Abs(velocity.X) >= SprintSpeed * 0.92f && _surfaceSpeedMultiplier >= 0.95f)
					{
						_momentumBonusSpeed += MomentumBuildRate * sprintRateBoost * dt;
					}

					float uncappedTargetSpeed = (SprintSpeed * EffectiveMoveSpeedScale + _momentumBonusSpeed) * _surfaceSpeedMultiplier * _speedBoostMultiplier;
					float moveStep = onFloor && reversing
					? Mathf.Max(accel, friction)
					: accel;

					velocity.X = Mathf.MoveToward(velocity.X, inputX * uncappedTargetSpeed, moveStep * dt);
				}
				else
				{
					velocity.X = Mathf.MoveToward(velocity.X, 0f, friction * dt);
					_momentumBonusSpeed = Mathf.Max(0f, Mathf.Abs(velocity.X) - SprintSpeed);
				}
			}

			if (!onFloor && Mathf.Abs(_externalWindX) > 0.01f)
			{
				velocity.X += _externalWindX * dt;
			}
		}

		if (!onFloor)
		{
			_lastAirVerticalVelocity = velocity.Y;
		}
		else
		{
			_lastAirVerticalVelocity = 0f;
		}

		Velocity = velocity;
		MoveAndSlide();

		// Corner correction: if rising and barely clipping a platform edge by <= 7px, nudge around it
		if (!IsOnFloor() && IsOnCeiling() && _lastAirVerticalVelocity < -80f && _dashTimer <= 0f && !_isOverdriveDashing)
		{
			TryApplyCornerCorrection(_lastAirVerticalVelocity);
		}

		// Controlla se il giocatore puo' aggrapparsi a un bordo mentre e' in aria
		if (!IsOnFloor() && _dashTimer <= 0f && !_isOverdriveDashing && TryGrabLedge(inputX))
		{
			UpdateRunTrail(false);
			UpdateVisualSquashAndStretch(dt);
			UpdateTopHud();
			return;
		}

		if (IsOnWall() && Mathf.Abs(Velocity.X) < SprintSpeed * 0.5f)
		{
			_momentumBonusSpeed = 0f;
		}
		else if (_dashTimer <= 0f && !_isOverdriveDashing && !_isSliding)
		{
			float realExcess = Mathf.Max(0f, Mathf.Abs(Velocity.X) - SprintSpeed);
			if (realExcess + 25f < _momentumBonusSpeed)
			{
				_momentumBonusSpeed = realExcess;
			}
		}

		_wasOnFloor = onFloor;

		UpdateRunTrail(IsOnFloor());
		UpdateVisualAnimation(inputX);
		UpdateVisualSquashAndStretch(dt);
		UpdateTopHud();
	}

	// ---- Aggrappo e Risalita Bordi ("grab") -----------------------------------------------------------------

	private bool TryGrabLedge(float inputX)
	{
		if (!EnableLedgeGrab || _ledgeRegrabTimer > 0f || Velocity.Y < -140f)
		{
			return false;
		}

		if (Input.IsActionPressed(ActionMoveDown))
		{
			return false;
		}

		float dir = Mathf.Abs(inputX) > 0.05f ? Mathf.Sign(inputX) : _facingDirection;
		if (Mathf.Abs(dir) <= 0.01f)
		{
			return false;
		}

		// Richiede che si stia spingendo verso il bordo o toccando la parete con slancio in avanti
		bool pushingTowardLedge = inputX * dir > 0.05f || (IsOnWall() && Mathf.Sign(GetWallNormal().X) == -dir);
		if (!pushingTowardLedge)
		{
			return false;
		}

		PhysicsDirectSpaceState2D? spaceState = GetWorld2D()?.DirectSpaceState;
		if (spaceState is null || _ledgeRayQuery is null)
		{
			return false;
		}

		Vector2 bodyCenter = ToGlobal(_baseCollisionPosition);
		float bodyTopY = bodyCenter.Y - _baseShapeHalfHeight;
		float frontEdgeX = bodyCenter.X + dir * _baseShapeHalfWidth;
		float probeEndX = frontEdgeX + dir * LedgeReachDistance;

		// 1) Controlla che sopra la testa ci sia spazio libero (nessun muro continuo)
		float highRayY = bodyTopY - LedgeHeadClearance;
		_ledgeRayQuery.From = new Vector2(bodyCenter.X, highRayY);
		_ledgeRayQuery.To = new Vector2(probeEndX, highRayY);
		_ledgeRayQuery.CollisionMask = _baseCollisionMask;
		if (spaceState.IntersectRay(_ledgeRayQuery).Count > 0)
		{
			return false;
		}

		// 2) Controlla che all'altezza delle mani/petto ci sia una parete solida a cui aggrapparsi
		float chestRayY = bodyTopY + LedgeMaxGrabHeight;
		_ledgeRayQuery.From = new Vector2(bodyCenter.X, chestRayY);
		_ledgeRayQuery.To = new Vector2(probeEndX, chestRayY);
		var wallHit = spaceState.IntersectRay(_ledgeRayQuery);
		if (wallHit.Count == 0)
		{
			return false;
		}

		// Ignora piattaforme One-Way traversabili dal basso
		if (wallHit.TryGetValue("collider", out Variant colliderVar)
			&& colliderVar.AsGodotObject() is Node colliderNode
			&& IsOneWayCollider(colliderNode))
		{
			return false;
		}

		Vector2 wallPos = (Vector2)wallHit["position"];

		// 3) Scende verticalmente poco oltre il bordo per trovare la quota esatta della superficie superiore
		float topProbeX = wallPos.X + dir * 4.0f;
		_ledgeRayQuery.From = new Vector2(topProbeX, highRayY);
		_ledgeRayQuery.To = new Vector2(topProbeX, chestRayY + 2.0f);
		var topHit = spaceState.IntersectRay(_ledgeRayQuery);
		if (topHit.Count == 0)
		{
			return false;
		}

		Vector2 ledgeTopPos = (Vector2)topHit["position"];
		Vector2 ledgeCorner = new(wallPos.X, ledgeTopPos.Y);

		// Verifica che ci sia abbastanza altezza libera per stare in piedi sopra il bordo
		if (_standUpQuery is not null && _standingShape is not null)
		{
			Vector2 standTargetGlobal = new Vector2(
				ledgeCorner.X + dir * (_baseShapeHalfWidth + 4.0f),
													ledgeCorner.Y - _baseShapeHalfHeight - 1.5f);
			Transform2D checkTransform = GlobalTransform;
			checkTransform.Origin = standTargetGlobal;
			_standUpQuery.Transform = checkTransform;
			_standUpQuery.CollisionMask = _baseCollisionMask;
			if (spaceState.IntersectShape(_standUpQuery, 1).Count > 0)
			{
				return false;
			}
		}

		BeginLedgeGrab(ledgeCorner, dir, wallHit.TryGetValue("collider", out Variant colObj) ? colObj.AsGodotObject() as Node2D : null);
		return true;
	}

	private static bool IsOneWayCollider(Node colliderNode)
	{
		foreach (Node child in colliderNode.GetChildren())
		{
			if (child is CollisionShape2D cs && cs.OneWayCollision)
			{
				return true;
			}
		}

		return false;
	}

	private void BeginLedgeGrab(Vector2 ledgeCornerGlobal, float dir, Node2D? platformBody)
	{
		if (_isCrouching)
		{
			SetCrouching(false);
		}

		EndSlideVisuals();
		_isGrabbingLedge = true;
		_isClimbingLedge = false;
		_ledgeSideDir = dir;
		_facingDirection = dir;
		_momentumBonusSpeed = 0f;
		_jumpsRemaining = Mathf.Max(1, MaxJumps);
		_coyoteTimer = 0f;
		_jumpBufferTimer = 0f;
		_lastAirVerticalVelocity = 0f;
		Velocity = Vector2.Zero;

		_ledgePlatformBody = platformBody is not null && IsInstanceValid(platformBody) ? platformBody : null;
		_ledgeLocalAnchor = _ledgePlatformBody is not null
		? _ledgePlatformBody.ToLocal(ledgeCornerGlobal)
		: ledgeCornerGlobal;

		SnapPlayerToLedgeCorner(ledgeCornerGlobal);
		_squashStretch = new Vector2(0.92f, 1.08f);

		if (_sprite is not null && HasGrabAnimation)
		{
			_sprite.Stop();
			_sprite.Play(AnimGrab);
			_sprite.Frame = 0;
			_sprite.Pause();
		}

		ApplyVisualTransform();

		if (AutoClimbOnGrab)
		{
			StartLedgeClimb(ledgeCornerGlobal);
		}
	}

	private void ProcessLedgeGrabAndClimb(float dt)
	{
		Vector2 cornerGlobal = GetCurrentLedgeCornerGlobal();

		if (_isClimbingLedge)
		{
			_ledgeClimbElapsed += dt;
			Vector2 endGlobal = ComputeLedgeStandGlobal(cornerGlobal, _ledgeSideDir);
			_ledgeClimbEndGlobal = endGlobal;

			float duration = Mathf.Max(0.05f, _ledgeClimbTotalDuration);
			float t = Mathf.Clamp(_ledgeClimbElapsed / duration, 0f, 1f);

			// Prima sale verticalmente sopra il bordo, poi avanza sopra la piattaforma
			float smoothT = t * t * (3f - 2f * t);
			float vertT = Mathf.Clamp(smoothT / 0.65f, 0f, 1f);
			float horizT = Mathf.Clamp((smoothT - 0.35f) / 0.65f, 0f, 1f);

			GlobalPosition = new Vector2(
				Mathf.Lerp(_ledgeClimbStartGlobal.X, endGlobal.X, horizT),
										 Mathf.Lerp(_ledgeClimbStartGlobal.Y, endGlobal.Y, vertT));
			Velocity = Vector2.Zero;

			if (_sprite is not null && HasGrabAnimation && _sprite.SpriteFrames is not null)
			{
				int frameCount = _sprite.SpriteFrames.GetFrameCount(AnimGrab);
				if (frameCount > 1)
				{
					int targetFrame = Mathf.Clamp(Mathf.FloorToInt(t * frameCount), 0, frameCount - 1);
					_sprite.Animation = AnimGrab;
					_sprite.Frame = targetFrame;
				}
			}

			UpdateVisualSquashAndStretch(dt);
			UpdateTopHud();

			if (t >= 1f)
			{
				FinishLedgeClimb();
			}

			return;
		}

		// Rimane agganciato seguendo eventuali piattaforme mobili
		SnapPlayerToLedgeCorner(cornerGlobal);
		Velocity = Vector2.Zero;

		float inputX = Input.GetAxis(ActionMoveLeft, ActionMoveRight);
		bool dropPressed = Input.IsActionJustPressed(ActionMoveDown)
		|| (InputMap.HasAction(ActionCrouch) && Input.IsActionJustPressed(ActionCrouch));
		bool jumpPressed = Input.IsActionJustPressed(ActionJump);
		bool upPressed = InputMap.HasAction(ActionMoveUp) && Input.IsActionJustPressed(ActionMoveUp);
		bool pushIntoWall = inputX * _ledgeSideDir > 0.35f;
		bool pushAwayFromWall = inputX * _ledgeSideDir < -0.35f;

		if (dropPressed)
		{
			CancelLedgeState(LedgeRegrabCooldown);
			return;
		}

		if (jumpPressed && pushAwayFromWall)
		{
			// Salto indietro via dal bordo
			float awayDir = -_ledgeSideDir;
			CancelLedgeState(LedgeRegrabCooldown);
			_facingDirection = awayDir;
			Velocity = new Vector2(awayDir * LedgeJumpVelocity.X, LedgeJumpVelocity.Y);
			_jumpsRemaining = Mathf.Max(0, Mathf.Max(1, MaxJumps) - 1);
			_squashStretch = new Vector2(0.80f, 1.22f);
			ApplyVisualTransform();
			return;
		}

		if (jumpPressed || upPressed || pushIntoWall)
		{
			StartLedgeClimb(cornerGlobal);
			return;
		}

		UpdateVisualSquashAndStretch(dt);
		UpdateTopHud();
	}

	private void StartLedgeClimb(Vector2 cornerGlobal)
	{
		_isGrabbingLedge = false;
		_isClimbingLedge = true;
		_ledgeClimbElapsed = 0f;
		_ledgeClimbStartGlobal = GlobalPosition;
		_ledgeClimbEndGlobal = ComputeLedgeStandGlobal(cornerGlobal, _ledgeSideDir);
		_ledgeClimbTotalDuration = ResolveGrabClimbDuration();

		if (_sprite is not null && HasGrabAnimation)
		{
			_sprite.Animation = AnimGrab;
			_sprite.Frame = 0;
			_sprite.Play(AnimGrab);
		}
	}

	private void FinishLedgeClimb()
	{
		float dir = _ledgeSideDir;
		GlobalPosition = _ledgeClimbEndGlobal;
		CancelLedgeState(0.08f);
		_facingDirection = dir;
		_jumpsRemaining = Mathf.Max(1, MaxJumps);
		_wasOnFloor = true;
		Velocity = new Vector2(dir * LedgeClimbExitSpeed, 0f);
		_squashStretch = new Vector2(1.08f, 0.94f);
		ApplyVisualTransform();
	}

	private void CancelLedgeState(float regrabCooldown)
	{
		_isGrabbingLedge = false;
		_isClimbingLedge = false;
		_ledgeClimbElapsed = 0f;
		_ledgePlatformBody = null;
		_ledgeRegrabTimer = Mathf.Max(_ledgeRegrabTimer, regrabCooldown);
	}

	private Vector2 GetCurrentLedgeCornerGlobal()
	{
		if (_ledgePlatformBody is not null && IsInstanceValid(_ledgePlatformBody))
		{
			return _ledgePlatformBody.ToGlobal(_ledgeLocalAnchor);
		}

		return _ledgeLocalAnchor;
	}

	private void SnapPlayerToLedgeCorner(Vector2 cornerGlobal)
	{
		Vector2 desiredCenter = new(
			cornerGlobal.X - _ledgeSideDir * (_baseShapeHalfWidth + LedgeHangWallGap),
									cornerGlobal.Y + _baseShapeHalfHeight - LedgeHangOffsetY);
		GlobalPosition = desiredCenter - _baseCollisionPosition;
	}

	private Vector2 ComputeLedgeStandGlobal(Vector2 cornerGlobal, float dir)
	{
		Vector2 standCenter = new(
			cornerGlobal.X + dir * (_baseShapeHalfWidth + 4.0f),
								  cornerGlobal.Y - _baseShapeHalfHeight - 1.0f);
		return standCenter - _baseCollisionPosition;
	}

	private float ResolveGrabClimbDuration()
	{
		if (_sprite?.SpriteFrames is null || !HasGrabAnimation)
		{
			return Mathf.Max(0.08f, LedgeClimbDuration);
		}

		// Se l'animazione "grab" non e' in loop, sincronizza la risalita sulla durata reale dei frame
		if (_sprite.SpriteFrames.GetAnimationLoopMode(AnimGrab) == SpriteFrames.LoopMode.None)
		{
			int count = _sprite.SpriteFrames.GetFrameCount(AnimGrab);
			double fps = _sprite.SpriteFrames.GetAnimationSpeed(AnimGrab);
			if (count > 1 && fps > 0.1)
			{
				double total = 0.0;
				for (int i = 0; i < count; i++)
				{
					total += _sprite.SpriteFrames.GetFrameDuration(AnimGrab, i) / fps;
				}

				if (total > 0.05)
				{
					return Mathf.Clamp((float)total, 0.10f, 0.65f);
				}
			}
		}

		return Mathf.Max(0.08f, LedgeClimbDuration);
	}

	// ---- HUD e Risorse -------------------------------------------------------------------------------------

	private void CreateTopScreenHud()
	{
		_topHudLayer = new CanvasLayer { Layer = 6 };

		var glassPanel = new PanelContainer
		{
			AnchorLeft = 0.5f,
			AnchorRight = 0.5f,
			OffsetLeft = -118f,
			OffsetRight = 118f,
			OffsetTop = 8f,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		glassPanel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
		{
			BgColor = new Color(0.05f, 0.07f, 0.11f, 0.72f),
			BorderColor = new Color(0.22f, 0.95f, 1.0f, 0.28f),
			BorderWidthLeft = 1,
			BorderWidthTop = 1,
			BorderWidthRight = 1,
			BorderWidthBottom = 1,
			CornerRadiusTopLeft = 6,
			CornerRadiusTopRight = 6,
			CornerRadiusBottomRight = 6,
			CornerRadiusBottomLeft = 6,
			ContentMarginLeft = 10,
			ContentMarginTop = 5,
			ContentMarginRight = 10,
			ContentMarginBottom = 5
		});

		var panel = new VBoxContainer
		{
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		panel.AddThemeConstantOverride("separation", 2);
		glassPanel.AddChild(panel);

		_speedCounterLabel = new Label
		{
			Text = "VELOCITÀ: 0",
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_speedCounterLabel.AddThemeFontSizeOverride("font_size", 13);
		_speedCounterLabel.AddThemeColorOverride("font_color", new Color("#e8f4ff"));
		panel.AddChild(_speedCounterLabel);

		var barCenter = new CenterContainer
		{
			MouseFilter = Control.MouseFilterEnum.Ignore
		};

		var barBg = new ColorRect
		{
			CustomMinimumSize = new Vector2(OrbBarWidth, OrbBarHeight),
			Color = new Color(0.10f, 0.13f, 0.18f, 0.85f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};

		_orbBarFill = new ColorRect
		{
			Position = new Vector2(1f, 1f),
			Size = new Vector2(0f, OrbBarHeight - 2f),
			Color = new Color("#ffbe3b"),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		barBg.AddChild(_orbBarFill);
		barCenter.AddChild(barBg);
		panel.AddChild(barCenter);

		_orbBarLabel = new Label
		{
			Text = "DASH: 0%",
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_orbBarLabel.AddThemeFontSizeOverride("font_size", 9);
		_orbBarLabel.AddThemeColorOverride("font_color", new Color("#ffbe3b"));
		panel.AddChild(_orbBarLabel);

		_dashPipsLabel = new Label
		{
			Text = "SCATTI: ■ ■ ■",
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_dashPipsLabel.AddThemeFontSizeOverride("font_size", 10);
		_dashPipsLabel.AddThemeColorOverride("font_color", new Color("#38f2ff"));
		panel.AddChild(_dashPipsLabel);

		_abilityHudLabel = new Label
		{
			Text = "[F] ONDA CRONO: PRONTA",
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_abilityHudLabel.AddThemeFontSizeOverride("font_size", 9);
		_abilityHudLabel.AddThemeColorOverride("font_color", new Color("#4ef29b"));
		panel.AddChild(_abilityHudLabel);

		_topHudLayer.AddChild(glassPanel);
		AddChild(_topHudLayer);
		UpdateTopHud();
	}

	private void UpdateTopHud()
	{
		int speed = Mathf.RoundToInt(Mathf.Abs(Velocity.X));
		if (_speedCounterLabel is not null && speed != _lastDisplayedSpeed)
		{
			_lastDisplayedSpeed = speed;
			_speedCounterLabel.Text = $"VELOCITÀ: {speed}";
			Color speedCol = _isOverdriveDashing || _speedBoostTimer > 0f
			? OverdriveDashTint
			: (speed >= 1300
			? new Color("#ff5cf4")
			: (speed >= 980
			? new Color("#4ef29b")
			: (speed >= 760 ? new Color("#38f2ff") : new Color("#e8f4ff"))));
			_speedCounterLabel.AddThemeColorOverride("font_color", speedCol);
		}

		float ratio = OrbEnergyRatio;
		if (!Mathf.IsEqualApprox(ratio, _lastDisplayedOrbRatio))
		{
			_lastDisplayedOrbRatio = ratio;
			if (_orbBarFill is not null)
			{
				_orbBarFill.Size = new Vector2((OrbBarWidth - 2f) * ratio, OrbBarHeight - 2f);
				_orbBarFill.Color = ratio >= 0.99f ? new Color("#4ef29b") : OverdriveDashTint;
			}

			if (_orbBarLabel is not null)
			{
				int pct = Mathf.RoundToInt(ratio * 100f);
				_orbBarLabel.Text = ratio > 0.01f
				? $"DASH: {pct}% (TIENI)"
				: "DASH: 0%";
				_orbBarLabel.AddThemeColorOverride("font_color", ratio >= 0.99f ? new Color("#4ef29b") : OverdriveDashTint);
			}
		}

		int maxCharges = EffectiveMaxDashCharges;
		if (_dashPipsLabel is not null && (_currentDashCharges != _lastDisplayedDashCharges || maxCharges != _lastDisplayedMaxDashCharges))
		{
			_lastDisplayedDashCharges = _currentDashCharges;
			_lastDisplayedMaxDashCharges = maxCharges;
			Span<char> chars = stackalloc char[maxCharges * 2];
			int pos = 0;
			for (int i = 0; i < maxCharges; i++)
			{
				chars[pos++] = i < _currentDashCharges ? '■' : '□';
				if (i + 1 < maxCharges)
				{
					chars[pos++] = ' ';
				}
			}

			_dashPipsLabel.Text = new string(chars[..pos]);
		}

		if (_abilityHudLabel is not null && _weapon is not null && IsInstanceValid(_weapon))
		{
			float rem = _weapon.ChronoBurstRemaining;
			int stateKey = rem <= 0.01f ? 0 : Mathf.CeilToInt(rem);
			if (stateKey != _lastDisplayedBurstState)
			{
				_lastDisplayedBurstState = stateKey;
				if (stateKey == 0)
				{
					_abilityHudLabel.Text = "[F] ONDA CRONO: PRONTA";
					_abilityHudLabel.AddThemeColorOverride("font_color", new Color("#4ef29b"));
				}
				else
				{
					_abilityHudLabel.Text = $"[F] ONDA CRONO: {stateKey}s";
					_abilityHudLabel.AddThemeColorOverride("font_color", new Color("#94a3b8"));
				}
			}
		}
	}

	private void UpdateDashCharges(float dt)
	{
		int maxCharges = EffectiveMaxDashCharges;
		if (_currentDashCharges >= maxCharges)
		{
			_currentDashCharges = maxCharges;
			_dashChargeTimer = 0f;
			return;
		}

		_dashChargeTimer -= dt;
		if (_dashChargeTimer <= 0f)
		{
			_currentDashCharges++;
			if (_currentDashCharges < maxCharges)
			{
				_dashChargeTimer += Mathf.Max(0.1f, EffectiveDashCooldown);
			}
			else
			{
				_dashChargeTimer = 0f;
			}

			EmitSignal(SignalName.DashChargesChanged, _currentDashCharges, maxCharges);
		}
	}

	private void UpdatePlatformModifiers(float dt, bool onFloor)
	{
		if (_surfaceModifierTimer > 0f)
		{
			_surfaceModifierTimer -= dt;
			if (_surfaceModifierTimer <= 0f || !onFloor)
			{
				_surfaceModifierTimer = 0f;
				_surfaceSpeedMultiplier = 1.0f;
				_surfaceTractionMultiplier = 1.0f;
			}
		}

		if (_speedBoostTimer > 0f)
		{
			_speedBoostTimer -= dt;
			if (_speedBoostTimer <= 0f)
			{
				_speedBoostTimer = 0f;
				_speedBoostMultiplier = 1.0f;
			}
		}
	}

	private void InitializeCollisionShape()
	{
		_collisionShape = GetNodeOrNull<CollisionShape2D>(CollisionShapePath);
		if (_collisionShape?.Shape is null)
		{
			return;
		}

		_baseCollisionPosition = _collisionShape.Position;
		_standingShape = (Shape2D)_collisionShape.Shape.Duplicate();
		_collisionShape.Shape = (Shape2D)_collisionShape.Shape.Duplicate();
		_excludeRids = new Godot.Collections.Array<Rid> { GetRid() };
		_standUpQuery = new PhysicsShapeQueryParameters2D
		{
			Shape = _standingShape,
			Exclude = _excludeRids
		};
		_ledgeRayQuery = new PhysicsRayQueryParameters2D
		{
			Exclude = _excludeRids,
			CollideWithAreas = false,
			CollideWithBodies = true
		};

		if (_collisionShape.Shape is RectangleShape2D rect)
		{
			_baseRectSize = rect.Size;
			_baseShapeHalfHeight = rect.Size.Y * 0.5f;
			_baseShapeHalfWidth = rect.Size.X * 0.5f;
		}
		else if (_collisionShape.Shape is CapsuleShape2D capsule)
		{
			_baseCapsuleHeight = capsule.Height;
			_baseCapsuleRadius = capsule.Radius;
			_baseShapeHalfHeight = capsule.Height * 0.5f;
			_baseShapeHalfWidth = capsule.Radius;
		}
	}

	private void SetCrouching(bool crouch)
	{
		if (_isCrouching == crouch)
		{
			return;
		}

		_isCrouching = crouch;
		UpdateCrouchCollision(crouch);

		if (crouch && IsOnFloor() && Mathf.Abs(Velocity.X) >= SlideMinSpeed)
		{
			_isSliding = true;
			_slideTimer = SlideMaxDuration;
			_slideGhostTimer = 0f;
			_prostheticRig?.OnPlayerSlide(GlobalPosition + _baseCollisionPosition);
			_squashStretch = (HasSlideAnimation || HasCrouchAnimation)
			? new Vector2(1.06f, 0.97f)
			: new Vector2(1.16f, 0.90f);
		}
		else
		{
			EndSlideVisuals();
			if (HasCrouchAnimation)
			{
				_squashStretch = crouch
				? new Vector2(1.03f, 0.97f)
				: new Vector2(0.97f, 1.03f);
			}
			else
			{
				_squashStretch = crouch
				? new Vector2(1.12f, CrouchVisualScaleY)
				: new Vector2(0.92f, 1.06f);
			}
		}
	}

	private void EndSlideVisuals()
	{
		_isSliding = false;
		_slideTimer = 0f;
		if (_sprite is not null && _dashTimer <= 0f && !_isOverdriveDashing)
		{
			_sprite.Modulate = _baseVisualModulate;
		}
	}

	private void UpdateCrouchCollision(bool crouch)
	{
		if (_collisionShape?.Shape is RectangleShape2D rect)
		{
			float targetHeight = crouch ? _baseRectSize.Y * CrouchHeightMultiplier : _baseRectSize.Y;
			float offsetY = (_baseRectSize.Y - targetHeight) * 0.5f;
			rect.Size = new Vector2(_baseRectSize.X, targetHeight);
			_collisionShape.Position = new Vector2(_baseCollisionPosition.X, _baseCollisionPosition.Y + offsetY);
		}
		else if (_collisionShape?.Shape is CapsuleShape2D capsule)
		{
			float minHeight = _baseCapsuleRadius * 2.0f;
			float targetHeight = crouch
			? Mathf.Max(minHeight, _baseCapsuleHeight * CrouchHeightMultiplier)
			: _baseCapsuleHeight;
			float offsetY = (_baseCapsuleHeight - targetHeight) * 0.5f;
			capsule.Height = targetHeight;
			_collisionShape.Position = new Vector2(_baseCollisionPosition.X, _baseCollisionPosition.Y + offsetY);
		}
	}

	private bool CanStandUp()
	{
		if (_collisionShape is null || _standingShape is null || _standUpQuery is null)
		{
			return true;
		}

		PhysicsDirectSpaceState2D? spaceState = GetWorld2D()?.DirectSpaceState;
		if (spaceState is null)
		{
			return true;
		}

		Transform2D checkTransform = GlobalTransform;
		checkTransform.Origin = ToGlobal(_baseCollisionPosition + new Vector2(0f, -1.5f));

		_standUpQuery.Transform = checkTransform;
		_standUpQuery.CollisionMask = _baseCollisionMask;

		return spaceState.IntersectShape(_standUpQuery, 1).Count == 0;
	}

	private static bool IsTimeDilationPressed()
	{
		if (InputMap.HasAction(ActionTimeDilation) && Input.IsActionJustPressed(ActionTimeDilation))
		{
			return true;
		}
		return Input.IsKeyPressed(Key.C) || Input.IsMouseButtonPressed(MouseButton.Right);
	}

	private static bool IsCrouchPressed()
	{
		if (InputMap.HasAction(ActionCrouch) && Input.IsActionPressed(ActionCrouch))
		{
			return true;
		}
		return Input.IsActionPressed(ActionMoveDown);
	}

	private void InitializeVisualNodes()
	{
		_sprite = GetNodeOrNull<AnimatedSprite2D>(AnimatedSpritePath);
		if (_sprite is null)
		{
			return;
		}

		// Replace legacy sprite rendering with procedural minimal PlayerVisualRig
		_sprite.Visible = false;
		_baseVisualModulate = _sprite.Modulate;
		_baseVisualScale = new Vector2(Mathf.Abs(_sprite.Scale.X), Mathf.Abs(_sprite.Scale.Y));
		_baseVisualPosition = _sprite.Position;
		_baseFlipH = _sprite.FlipH;

		Texture2D? frameTex = _sprite.SpriteFrames?.GetFrameTexture(_sprite.Animation, _sprite.Frame);
		if (frameTex is not null)
		{
			float factor = _sprite.Centered ? 0.5f : 1.0f;
			_visualBottomOffset = (factor * frameTex.GetSize().Y - _sprite.Offset.Y) * _baseVisualScale.Y;
		}
	}

	private void StartDash(bool asCrouchDash)
	{
		int maxCharges = EffectiveMaxDashCharges;
		if (_currentDashCharges <= 0)
		{
			return;
		}

		_currentDashCharges--;
		if (_dashChargeTimer <= 0f)
		{
			_dashChargeTimer = Mathf.Max(0.1f, EffectiveDashCooldown);
		}

		EmitSignal(SignalName.DashChargesChanged, _currentDashCharges, maxCharges);
		EndSlideVisuals();
		SoundManager.Instance?.PlayDash(false);

		if (RunManager.Instance is not null && RunManager.Instance.HasRelic("explosive_step"))
		{
			int stacks = RunManager.Instance.GetRelicStacks("explosive_step");
			_weapon?.TriggerDashShockwave(GlobalPosition + _baseCollisionPosition, 110f, 18f * stacks);
		}

		if (RunManager.Instance is not null && RunManager.Instance.HasRelic("dash_reload"))
		{
			int stacks = RunManager.Instance.GetRelicStacks("dash_reload");
			_weapon?.FireCounterBolts(GlobalPosition + _baseCollisionPosition, 2 + stacks);
		}

		_prostheticRig?.OnPlayerDash(GlobalPosition + _baseCollisionPosition, _facingDirection);
		if (asCrouchDash && _inventory is not null && _inventory.HasHyperSlide)
		{
			_weapon?.FireHyperSlideDarts(GlobalPosition + _baseCollisionPosition, _facingDirection);
		}

		_isCrouchDashing = asCrouchDash;
		_dashTimer = asCrouchDash ? CrouchDashDuration * _archetype.SlideBonusMultiplier : DashDuration;
		_postDashGraceTimer = 0f;
		_ghostSpawnTimer = 0f;

		SetDashInvulnerability(true);

		if (asCrouchDash)
		{
			SetCrouching(true);
			_squashStretch = HasCrouchAnimation
			? new Vector2(1.16f, 0.96f)
			: new Vector2(1.28f, CrouchVisualScaleY * 0.92f);
		}
		else
		{
			_squashStretch = new Vector2(1.18f, 0.86f);
		}

		if (_sprite is not null)
		{
			_sprite.Modulate = DashTint;
			if (HasDashAnimation)
			{
				_sprite.Play(AnimDash);
			}
			else if (asCrouchDash && HasCrouchAnimation)
			{
				_sprite.Play(AnimCrouch);
			}
		}

		ApplyVisualTransform();
	}

	private void StartOverdriveDash(bool asCrouchDash)
	{
		_isOverdriveDashing = true;
		_isCrouchDashing = asCrouchDash;
		_dashTimer = 0f;
		_postDashGraceTimer = 0f;
		_ghostSpawnTimer = 0f;
		EndSlideVisuals();
		SoundManager.Instance?.PlayDash(true);

		SetDashInvulnerability(true);

		if (asCrouchDash)
		{
			SetCrouching(true);
		}

		if (_sprite is not null)
		{
			_sprite.Modulate = OverdriveDashTint;
			if (HasDashAnimation)
			{
				_sprite.Play(AnimDash);
			}
			else if (asCrouchDash && HasCrouchAnimation)
			{
				_sprite.Play(AnimCrouch);
			}
		}

		ApplyVisualTransform();
	}

	private void EndDash(bool onFloor, bool wantsCrouch)
	{
		_isCrouchDashing = false;
		_isOverdriveDashing = false;
		_postDashGraceTimer = PostDashInvulnerabilityGrace + _archetype.ExtraDodgeGraceSeconds;
		if (onFloor)
		{
			_dashJumpWindowTimer = 0.09f;
		}

		if (_postDashGraceTimer <= 0f)
		{
			SetDashInvulnerability(false);
		}

		if (_sprite is not null)
		{
			_sprite.Modulate = _baseVisualModulate;
		}

		if (_isCrouching && (!onFloor || !wantsCrouch) && CanStandUp())
		{
			SetCrouching(false);
		}
	}

	private void SetDashInvulnerability(bool active)
	{
		// Keep World & Sensor layer bits intact so BoostRings, Shards, and Perfect Dodge sensors keep firing mid-dash.
		CollisionMask = _baseCollisionMask;
		CollisionLayer = _baseCollisionLayer;

		if (_vitalityComponent is not null && IsInstanceValid(_vitalityComponent))
		{
			_vitalityComponent.SetManualInvulnerable(active);
			if (active)
			{
				_vitalityComponent.StartInvulnerability(Mathf.Max(DashDuration, CrouchDashDuration) + PostDashInvulnerabilityGrace);
			}
		}
	}

	private bool IsStandingOnOneWay()
	{
		int count = GetSlideCollisionCount();
		for (int i = 0; i < count; i++)
		{
			KinematicCollision2D? col = GetSlideCollision(i);
			if (col is null || col.GetNormal().Y > -0.5f)
			{
				continue;
			}

			if (col.GetCollider() is Node colliderNode && IsOneWayCollider(colliderNode))
			{
				return true;
			}
		}

		return false;
	}

	private void TryApplyCornerCorrection(float risingVelY)
	{
		const float maxNudge = 7.0f;
		Transform2D baseXform = GlobalTransform;
		for (float step = 2.0f; step <= maxNudge; step += 2.5f)
		{
			Transform2D rightXform = baseXform;
			rightXform.Origin = new Vector2(baseXform.Origin.X + step, baseXform.Origin.Y);
			if (!TestMove(rightXform, new Vector2(0f, -4f)))
			{
				GlobalPosition = new Vector2(GlobalPosition.X + step, GlobalPosition.Y);
				Velocity = new Vector2(Velocity.X, risingVelY);
				return;
			}

			Transform2D leftXform = baseXform;
			leftXform.Origin = new Vector2(baseXform.Origin.X - step, baseXform.Origin.Y);
			if (!TestMove(leftXform, new Vector2(0f, -4f)))
			{
				GlobalPosition = new Vector2(GlobalPosition.X - step, GlobalPosition.Y);
				Velocity = new Vector2(Velocity.X, risingVelY);
				return;
			}
		}
	}

	private void SpawnLandingDust(bool heavy)
	{
		Node? parent = GetParent();
		if (parent is null || !IsInstanceValid(parent))
		{
			return;
		}

		var dust = new CpuParticles2D
		{
			Position = ToGlobal(_baseCollisionPosition + new Vector2(0f, _baseShapeHalfHeight)),
			Emitting = true,
			OneShot = true,
			Explosiveness = 1.0f,
			Amount = heavy ? 12 : 6,
			Lifetime = heavy ? 0.34f : 0.22f,
			Direction = new Vector2(0f, -1f),
			Spread = 75f,
			InitialVelocityMin = heavy ? 45f : 25f,
			InitialVelocityMax = heavy ? 120f : 65f,
			Gravity = new Vector2(0f, 180f),
			ScaleAmountMin = 2.0f,
			ScaleAmountMax = heavy ? 4.2f : 3.0f,
			Color = new Color(0.85f, 0.94f, 1.0f, 0.6f),
			ZIndex = ZIndex - 1
		};
		parent.AddChild(dust);
		dust.Finished += dust.QueueFree;
	}

	private void SpawnWallSlideSpark(float wallNormalX)
	{
		Node? parent = GetParent();
		if (parent is null || !IsInstanceValid(parent))
		{
			return;
		}

		var spark = new CpuParticles2D
		{
			Position = ToGlobal(_baseCollisionPosition + new Vector2(-wallNormalX * _baseShapeHalfWidth, 0f)),
			Emitting = true,
			OneShot = true,
			Explosiveness = 0.9f,
			Amount = 4,
			Lifetime = 0.2f,
			Direction = new Vector2(wallNormalX, -0.5f),
			Spread = 45f,
			InitialVelocityMin = 30f,
			InitialVelocityMax = 80f,
			Gravity = new Vector2(0f, 160f),
			ScaleAmountMin = 1.8f,
			ScaleAmountMax = 2.8f,
			Color = new Color("#38f2ff"),
			ZIndex = ZIndex - 1
		};
		parent.AddChild(spark);
		spark.Finished += spark.QueueFree;
	}

	private void SpawnDashAfterimage(Color tint)
	{
		SpawnAfterimage(tint, DashAfterimageAlpha, DashAfterimageFadeDuration);
	}

	private void SpawnAfterimage(Color tint, float alpha, float fadeDuration)
	{
		Node? parent = GetParent();
		if (parent is null)
		{
			return;
		}

		if (_visualRig is not null && IsInstanceValid(_visualRig))
		{
			var ghost = new Node2D
			{
				Position = ToGlobal(_baseCollisionPosition),
				Scale = _squashStretch,
				ZIndex = ZIndex - 1,
				Modulate = new Color(tint.R, tint.G, tint.B, alpha)
			};
			float dir = _facingDirection;
			bool crouch = _isCrouching;
			ghost.Draw += () =>
			{
				float h = crouch ? 26f : 44f;
				float top = crouch ? 2f : -18f;
				ghost.DrawRect(new Rect2(-7f, top, 14f, h), Colors.White);
				ghost.DrawLine(new Vector2(0f, top + 6f), new Vector2(-dir * 16f, top + 10f), Colors.White, 3.5f);
			};
			parent.AddChild(ghost);
			Tween tw = ghost.CreateTween();
			tw.TweenProperty(ghost, ModulateAlphaPath, 0.0f, fadeDuration);
			tw.TweenCallback(Callable.From(ghost.QueueFree));
			return;
		}

		if (_sprite is null)
		{
			return;
		}

		var spriteGhost = new AnimatedSprite2D
		{
			SpriteFrames = _sprite.SpriteFrames,
			Animation = _sprite.Animation,
			Frame = _sprite.Frame,
			FrameProgress = _sprite.FrameProgress,
			Centered = _sprite.Centered,
			Offset = _sprite.Offset,
			FlipH = _sprite.FlipH,
			FlipV = _sprite.FlipV,
			TextureFilter = _sprite.TextureFilter,
			ZIndex = ZIndex,
			Modulate = new Color(tint.R, tint.G, tint.B, alpha)
		};

		parent.AddChild(spriteGhost);
		parent.MoveChild(spriteGhost, GetIndex());
		spriteGhost.GlobalPosition = _sprite.GlobalPosition;
		spriteGhost.GlobalRotation = _sprite.GlobalRotation;
		spriteGhost.GlobalScale = _sprite.GlobalScale;

		Tween spriteTween = spriteGhost.CreateTween();
		spriteTween.TweenProperty(spriteGhost, ModulateAlphaPath, 0.0f, fadeDuration);
		spriteTween.TweenCallback(Callable.From(spriteGhost.QueueFree));
	}

	private void UpdateRunTrail(bool onFloor)
	{
		bool isRunningOnFloor = EnableRunTrail
		&& onFloor
		&& _dashTimer <= 0f
		&& !_isOverdriveDashing
		&& !_isSliding
		&& Mathf.Abs(Velocity.X) >= RunTrailMinSpeed;

		if (!isRunningOnFloor)
		{
			FinishRunTrail();
			return;
		}

		Vector2 footPos = ToGlobal(_baseCollisionPosition + new Vector2(0f, Mathf.Max(0f, _baseShapeHalfHeight - 2.0f)));

		if (_activeRunTrail is null || !IsInstanceValid(_activeRunTrail))
		{
			_activeRunTrail = CreateRunTrailLine();
			if (_activeRunTrail is null)
			{
				return;
			}

			_activeRunTrail.AddPoint(footPos);
			_activeRunTrail.AddPoint(footPos);
			return;
		}

		int pointCount = _activeRunTrail.GetPointCount();
		if (pointCount < 2)
		{
			_activeRunTrail.AddPoint(footPos);
			return;
		}

		Vector2 anchorPoint = _activeRunTrail.GetPointPosition(pointCount - 2);
		if (anchorPoint.DistanceTo(footPos) >= RunTrailPointSpacing)
		{
			_activeRunTrail.AddPoint(footPos);
			while (_activeRunTrail.GetPointCount() > Mathf.Max(3, RunTrailMaxPoints))
			{
				_activeRunTrail.RemovePoint(0);
			}
		}
		else
		{
			_activeRunTrail.SetPointPosition(pointCount - 1, footPos);
		}
	}

	private Line2D? CreateRunTrailLine()
	{
		Node? parent = GetParent();
		if (parent is null)
		{
			return null;
		}

		var gradient = new Gradient();
		gradient.SetOffset(0, 0.0f);
		gradient.SetColor(0, new Color(RunTrailColor.R, RunTrailColor.G, RunTrailColor.B, 0.0f));
		gradient.SetOffset(1, 1.0f);
		gradient.SetColor(1, RunTrailColor);

		var widthCurve = new Curve();
		widthCurve.AddPoint(new Vector2(0.0f, 0.0f));
		widthCurve.AddPoint(new Vector2(1.0f, 1.0f));

		var trail = new Line2D
		{
			TopLevel = true,
			Width = RunTrailWidth,
			WidthCurve = widthCurve,
			DefaultColor = Colors.White,
			Gradient = gradient,
			JointMode = Line2D.LineJointMode.Round,
			BeginCapMode = Line2D.LineCapMode.Round,
			EndCapMode = Line2D.LineCapMode.Round,
			ZIndex = ZIndex - 1
		};

		parent.AddChild(trail);
		return trail;
	}

	private void FinishRunTrail()
	{
		if (_activeRunTrail is null)
		{
			return;
		}

		Line2D trail = _activeRunTrail;
		_activeRunTrail = null;

		if (!IsInstanceValid(trail))
		{
			return;
		}

		Tween tween = trail.CreateTween();
		tween.TweenProperty(trail, ModulateAlphaPath, 0.0f, Mathf.Max(0.05f, RunTrailFadeDuration));
		tween.TweenCallback(Callable.From(trail.QueueFree));
	}

	private void UpdateVisualAnimation(float inputX)
	{
		if (_visualRig is not null && IsInstanceValid(_visualRig))
		{
			RigPoseState pose;
			if (IsGrabbingLedge)
			{
				pose = RigPoseState.LedgeGrab;
			}
			else if (IsDashing)
			{
				pose = RigPoseState.Dash;
			}
			else if (_isWallSliding)
			{
				pose = RigPoseState.WallSlide;
			}
			else if (!IsOnFloor())
			{
				pose = Velocity.Y < 0f ? RigPoseState.Jump : RigPoseState.Fall;
			}
			else if (_isSliding)
			{
				pose = RigPoseState.Slide;
			}
			else if (_isCrouching)
			{
				pose = RigPoseState.Crouch;
			}
			else if (Mathf.Abs(inputX) > 0.01f || Mathf.Abs(Velocity.X) > 10.0f)
			{
				pose = RigPoseState.Run;
			}
			else
			{
				pose = RigPoseState.Idle;
			}

			float vitRatio = _vitalityComponent is not null && _statSheet is not null && IsInstanceValid(_statSheet)
				? Mathf.Clamp(_vitalityComponent.CurrentVitality / MathF.Max(1f, _statSheet.GetStat(StatType.MaxVitality)), 0f, 1f)
				: 1f;
			float burstRatio = _weapon is not null && IsInstanceValid(_weapon)
				? 1f - Mathf.Clamp(_weapon.ChronoBurstRemaining / 9.5f, 0f, 1f)
				: 1f;
			int styleIdx = (int)(RunManager.Instance?.CurrentStyleRank ?? StyleRank.D);
			float aimAngle = _weapon is not null && IsInstanceValid(_weapon)
				? _weapon.AimDirection.Angle()
				: (_facingDirection >= 0f ? 0f : Mathf.Pi);

			_visualRig.UpdateRigState(
				(float)GetPhysicsProcessDeltaTime(),
				pose,
				_facingDirection,
				aimAngle,
				Velocity,
				_squashStretch,
				vitRatio,
				_currentDashCharges,
				EffectiveMaxDashCharges,
				DashChargeProgress,
				burstRatio,
				styleIdx,
				IsInvulnerable,
				HasKineticShieldReady);
		}

		if (_sprite?.SpriteFrames is null)
		{
			return;
		}

		StringName targetAnim;
		if (IsGrabbingLedge && HasGrabAnimation)
		{
			targetAnim = AnimGrab;
		}
		else if (IsDashing && HasDashAnimation)
		{
			targetAnim = AnimDash;
		}
		else if (!IsOnFloor())
		{
			targetAnim = AnimJump;
		}
		else if (_isSliding && HasSlideAnimation)
		{
			targetAnim = AnimSlide;
		}
		else if (_isCrouching && HasCrouchAnimation)
		{
			targetAnim = AnimCrouch;
		}
		else if (Mathf.Abs(inputX) > 0.01f || Mathf.Abs(Velocity.X) > 10.0f)
		{
			targetAnim = AnimWalk;
		}
		else
		{
			targetAnim = AnimIdle;
		}

		if (_sprite.SpriteFrames.HasAnimation(targetAnim) && _sprite.Animation != targetAnim)
		{
			_sprite.Play(targetAnim);
		}
	}

	private void UpdateVisualSquashAndStretch(float dt)
	{
		Vector2 targetSquash = Vector2.One;

		if (HasDashAnimation && IsDashing)
		{
			targetSquash = new Vector2(1.05f, 0.98f);
		}
		else if ((HasSlideAnimation || HasCrouchAnimation) && _isSliding)
		{
			targetSquash = new Vector2(1.05f, 0.98f);
		}
		else if (_isCrouching)
		{
			targetSquash = HasCrouchAnimation
			? Vector2.One
			: new Vector2(1.05f, CrouchVisualScaleY);
		}

		_squashStretch = _squashStretch.Lerp(targetSquash, Mathf.Clamp(dt * SquashStretchRecoverySpeed, 0f, 1f));
		ApplyVisualTransform();
	}

	private void ApplyVisualTransform()
	{
		if (_sprite is null)
		{
			return;
		}

		bool flipFacing = _facingDirection < 0f;
		_sprite.FlipH = flipFacing ? !_baseFlipH : _baseFlipH;
		_sprite.Scale = new Vector2(
			_baseVisualScale.X * _squashStretch.X,
			_baseVisualScale.Y * _squashStretch.Y
		);
		_sprite.Position = new Vector2(
			_baseVisualPosition.X,
			_baseVisualPosition.Y + _visualBottomOffset * (1.0f - _squashStretch.Y)
		);
	}

	private void HandlePlayerDamagedVisual(float _amount, Node2D? _source)
	{
		_visualRig?.TriggerDamageFlash();
	}

	private void HandleDeath()
	{
		if (_isDead)
		{
			return;
		}

		_isDead = true;
		_visualRig?.TriggerDeathDissolve();
		_jumpsRemaining = 0;
		_dashTimer = 0f;
		_postDashGraceTimer = 0f;
		_isCrouchDashing = false;
		_isOverdriveDashing = false;
		CancelLedgeState(0f);
		EndSlideVisuals();
		FinishRunTrail();
		SetDashInvulnerability(false);
		ResetMovementModifiers();
		if (_sprite is not null)
		{
			_sprite.Modulate = _baseVisualModulate;
		}

		Velocity = Vector2.Zero;
		SetPhysicsProcess(false);
		SetProcessInput(false);
		SetProcessUnhandledInput(false);

		if (AutoReloadOnDeath)
		{
			SceneTree? tree = GetTree();
			if (tree is not null)
			{
				_reloadTimer = tree.CreateTimer(DeathReloadDelaySeconds, processAlways: false);
				_reloadTimer.Timeout += HandleReloadTimeout;
			}
		}
	}

	private void HandleReloadTimeout()
	{
		if (!IsInsideTree())
		{
			return;
		}

		GetTree().ReloadCurrentScene();
	}
}
