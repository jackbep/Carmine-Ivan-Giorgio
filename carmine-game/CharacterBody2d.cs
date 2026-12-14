using CarmineGame.Components;
using Godot;

public partial class CharacterBody2d : CharacterBody2D
{
	[ExportCategory("Movimento e Sprint")]
	[Export] public float WalkSpeed = 300.0f;
	[Export] public float SprintSpeed = 480.0f;
	[Export] public float CrouchSpeed = 140.0f;
	[Export] public float GroundAcceleration = 2800.0f;
	[Export] public float GroundFriction = 3000.0f;
	[Export] public float AirAcceleration = 1900.0f;
	[Export] public float AirFriction = 1400.0f;

	[ExportCategory("Accovacciata (Crouch)")]
	[Export(PropertyHint.Range, "0.35,0.85,0.05")] public float CrouchHeightMultiplier = 0.55f;
	[Export(PropertyHint.Range, "0.35,0.90,0.05")] public float CrouchVisualScaleY = 0.58f;
	[Export] public float CrouchDashSpeed = 580.0f;
	[Export] public float CrouchDashDuration = 0.16f;

	[ExportCategory("Salto Reattivo")]
	[Export] public float JumpVelocity = -560.0f;
	[Export] public float JumpCutMultiplier = 0.45f;
	[Export] public float FallGravityMultiplier = 1.85f;
	[Export] public float MaxFallSpeed = 950.0f;
	[Export] public float CoyoteTime = 0.10f;
	[Export] public float JumpBufferTime = 0.12f;

	[ExportCategory("Dash ed Effetti")]
	[Export] public float DashSpeed = 620.0f;
	[Export] public float DashDuration = 0.12f;
	[Export] public float DashCooldown = 1.00f;
	[Export(PropertyHint.Layers2DPhysics)] public uint DashObstacleCollisionMask = 2;
	[Export(PropertyHint.Layers2DPhysics)] public uint DashPlayerCollisionLayer = 1;
	[Export] public float PostDashInvulnerabilityGrace = 0.12f;
	[Export] public Color DashTint = new(0.45f, 0.85f, 1.0f, 1.0f);
	[Export] public float DashAfterimageInterval = 0.025f;
	[Export] public float DashAfterimageFadeDuration = 0.18f;
	[Export(PropertyHint.Range, "0.0,1.0,0.05")] public float DashAfterimageAlpha = 0.55f;
	[Export] public float SquashStretchRecoverySpeed = 18.0f;

	[ExportCategory("Telecamera")]
	[Export] public bool ManageCamera = true;
	[Export] public float CameraSmoothingSpeed = 8.5f;
	[Export(PropertyHint.Range, "0.25,4.0,0.05")] public float CameraZoom = 1.0f;

	private const int UnconstrainedCameraLimit = 10_000_000;
	private const double DeathReloadDelaySeconds = 0.5;
	private const float LandingSquashMinFallSpeed = 80.0f;
	private const float SurfaceModifierGraceSeconds = 0.05f;

	private static readonly StringName ActionMoveLeft = new("move_left");
	private static readonly StringName ActionMoveRight = new("move_right");
	private static readonly StringName ActionMoveDown = new("move_down");
	private static readonly StringName ActionCrouch = new("crouch");
	private static readonly StringName ActionJump = new("jump");
	private static readonly StringName ActionDash = new("dash");

	private static readonly NodePath VitalityComponentPath = new("VitalityComponent");
	private static readonly NodePath AnimatedSpritePath = new("AnimatedSprite2D");
	private static readonly NodePath CollisionShapePath = new("CollisionShape2D");
	private static readonly NodePath ModulateAlphaPath = new("modulate:a");
	private static readonly StringName AnimIdle = new("idle");
	private static readonly StringName AnimWalk = new("walk");
	private static readonly StringName AnimJump = new("jump");

	private VitalityComponent? _vitalityComponent;
	private Camera2D? _camera;
	private AnimatedSprite2D? _sprite;
	private CollisionShape2D? _collisionShape;
	private Shape2D? _standingShape;
	private PhysicsShapeQueryParameters2D? _standUpQuery;
	private Godot.Collections.Array<Rid>? _excludeRids;
	private SceneTreeTimer? _reloadTimer;

	private Vector2 _baseVisualScale = Vector2.One;
	private Vector2 _baseVisualPosition = Vector2.Zero;
	private Color _baseVisualModulate = Colors.White;
	private float _visualBottomOffset;
	private bool _baseFlipH;

	private Vector2 _baseCollisionPosition = Vector2.Zero;
	private Vector2 _baseRectSize = Vector2.Zero;
	private uint _baseCollisionLayer;
	private uint _baseCollisionMask;

	private bool _isDead;
	private bool _wasOnFloor;
	private bool _isCrouching;
	private bool _isCrouchDashing;
	private float _facingDirection = 1.0f;
	private float _lastAirVerticalVelocity;
	private Vector2 _squashStretch = Vector2.One;

	private float _coyoteTimer;
	private float _jumpBufferTimer;
	private float _dashTimer;
	private float _dashCooldownTimer;
	private float _postDashGraceTimer;
	private float _ghostSpawnTimer;

	// Modificatori delle piattaforme speciali (Slow, Ice, SpeedBoost)
	private float _surfaceSpeedMultiplier = 1.0f;
	private float _surfaceTractionMultiplier = 1.0f;
	private float _surfaceModifierTimer;
	private float _speedBoostMultiplier = 1.0f;
	private float _speedBoostTimer;

	public bool IsCrouching => _isCrouching;
	public bool IsDashing => _dashTimer > 0f;
	public bool IsInvulnerable => _dashTimer > 0f || _postDashGraceTimer > 0f;
	public Vector2 CollisionCenterOffset => _baseCollisionPosition;

	public override void _Ready()
	{
		_baseCollisionLayer = CollisionLayer;
		_baseCollisionMask = CollisionMask;

		_vitalityComponent = GetNodeOrNull<VitalityComponent>(VitalityComponentPath);
		if (_vitalityComponent is not null && IsInstanceValid(_vitalityComponent))
		{
			_vitalityComponent.OnVitalityDepleted += HandleDeath;
		}
		else
		{
			GD.PushWarning($"{nameof(CharacterBody2d)} on '{Name}' could not find child {nameof(VitalityComponent)}.");
		}

		InitializeCollisionShape();
		InitializeVisualNodes();
		if (ManageCamera)
		{
			EnsureCamera();
		}
	}

	public override void _ExitTree()
	{
		if (_vitalityComponent is not null && IsInstanceValid(_vitalityComponent))
		{
			_vitalityComponent.OnVitalityDepleted -= HandleDeath;
		}

		if (_reloadTimer is not null && IsInstanceValid(_reloadTimer))
		{
			_reloadTimer.Timeout -= HandleReloadTimeout;
		}

		_reloadTimer = null;
	}

	/// <summary>
	/// Returns the player's centered <see cref="Camera2D"/>, creating and configuring it if needed.
	/// </summary>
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
		_camera.DragHorizontalEnabled = false;
		_camera.DragVerticalEnabled = false;
		_camera.PositionSmoothingEnabled = true;
		_camera.PositionSmoothingSpeed = CameraSmoothingSpeed;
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

	/// <summary>
	/// Sets horizontal facing direction (+1 right, -1 left) and immediately refreshes the visual transform.
	/// </summary>
	public void SetFacingDirection(float direction)
	{
		if (Mathf.Abs(direction) <= 0.01f)
		{
			return;
		}

		_facingDirection = Mathf.Sign(direction);
		ApplyVisualTransform();
	}

	/// <summary>
	/// Applicato continuamente dalle piattaforme Slow e Ice mentre il player ci cammina sopra.
	/// </summary>
	public void ApplySurfaceModifier(float speedMultiplier, float tractionMultiplier)
	{
		_surfaceSpeedMultiplier = Mathf.Max(0.05f, speedMultiplier);
		_surfaceTractionMultiplier = Mathf.Max(0.05f, tractionMultiplier);
		_surfaceModifierTimer = SurfaceModifierGraceSeconds;
	}

	/// <summary>
	/// Applicato dalle piattaforme SpeedBoost per aumentare la velocita per un certo tempo.
	/// </summary>
	public void ApplySpeedBoost(float speedMultiplier, float duration)
	{
		_speedBoostMultiplier = Mathf.Max(0.1f, speedMultiplier);
		_speedBoostTimer = Mathf.Max(_speedBoostTimer, duration);
	}

	/// <summary>
	/// Ripristina tutti i modificatori di movimento delle piattaforme (usato da LevelGenerator).
	/// </summary>
	public void ResetMovementModifiers()
	{
		_surfaceSpeedMultiplier = 1.0f;
		_surfaceTractionMultiplier = 1.0f;
		_surfaceModifierTimer = 0.0f;
		_speedBoostMultiplier = 1.0f;
		_speedBoostTimer = 0.0f;
	}

	public override void _PhysicsProcess(double delta)
	{
		if (_isDead)
		{
			Velocity = Vector2.Zero;
			return;
		}

		float dt = (float)delta;
		Vector2 velocity = Velocity;
		bool onFloor = IsOnFloor();

		UpdatePlatformModifiers(dt, onFloor);

		_dashCooldownTimer = Mathf.Max(0f, _dashCooldownTimer - dt);

		if (_postDashGraceTimer > 0f)
		{
			_postDashGraceTimer -= dt;
			if (_postDashGraceTimer <= 0f && _dashTimer <= 0f)
			{
				_postDashGraceTimer = 0f;
				SetDashInvulnerability(false);
			}
		}

		_coyoteTimer = onFloor ? CoyoteTime : Mathf.Max(0f, _coyoteTimer - dt);
		_jumpBufferTimer = Input.IsActionJustPressed(ActionJump)
			? JumpBufferTime
			: Mathf.Max(0f, _jumpBufferTimer - dt);

		if (onFloor && !_wasOnFloor && _lastAirVerticalVelocity > LandingSquashMinFallSpeed)
		{
			_squashStretch = _isCrouching
				? new Vector2(1.25f, CrouchVisualScaleY * 0.85f)
				: new Vector2(1.25f, 0.78f);
		}

		float inputX = Input.GetAxis(ActionMoveLeft, ActionMoveRight);
		if (Mathf.Abs(inputX) > 0.01f)
		{
			_facingDirection = Mathf.Sign(inputX);
		}

		bool wantsCrouch = IsCrouchPressed();

		if (_dashTimer <= 0f)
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

		if (Input.IsActionJustPressed(ActionDash) && _dashTimer <= 0f && _dashCooldownTimer <= 0f)
		{
			StartDash(onFloor && (wantsCrouch || _isCrouching));
		}

		if (_dashTimer > 0f)
		{
			if (onFloor && wantsCrouch && !_isCrouching)
			{
				_isCrouchDashing = true;
				SetCrouching(true);
				_squashStretch = new Vector2(1.42f, CrouchVisualScaleY * 0.88f);
			}

			_dashTimer -= dt;
			float activeDashSpeed = (_isCrouchDashing ? CrouchDashSpeed : DashSpeed) * _speedBoostMultiplier;
			velocity.X = _facingDirection * activeDashSpeed;
			velocity.Y = 0f;

			ApplyVisualTransform();

			_ghostSpawnTimer -= dt;
			if (_ghostSpawnTimer <= 0f)
			{
				SpawnDashAfterimage();
				_ghostSpawnTimer = DashAfterimageInterval;
			}

			if (_dashTimer <= 0f)
			{
				EndDash(onFloor, wantsCrouch);
			}
		}
		else
		{
			if (!onFloor)
			{
				float gravityScale = velocity.Y > 0f ? FallGravityMultiplier : 1.0f;
				velocity += GetGravity() * gravityScale * dt;
				if (velocity.Y > MaxFallSpeed)
				{
					velocity.Y = MaxFallSpeed;
				}
			}

			if (_jumpBufferTimer > 0f && _coyoteTimer > 0f)
			{
				if (!_isCrouching || CanStandUp())
				{
					if (_isCrouching)
					{
						SetCrouching(false);
					}

					velocity.Y = JumpVelocity;
					_jumpBufferTimer = 0f;
					_coyoteTimer = 0f;
					_squashStretch = new Vector2(0.78f, 1.25f);
				}
			}

			if (Input.IsActionJustReleased(ActionJump) && velocity.Y < 0f)
			{
				velocity.Y *= JumpCutMultiplier;
			}

			// Sprint sempre attivo quando non è accovacciato
			float baseSpeed = _isCrouching ? CrouchSpeed : SprintSpeed;

			float targetSpeed = baseSpeed * _surfaceSpeedMultiplier * _speedBoostMultiplier;
			float accel = onFloor
				? GroundAcceleration * _surfaceTractionMultiplier * Mathf.Max(1.0f, _speedBoostMultiplier)
				: AirAcceleration;
			float friction = onFloor
				? GroundFriction * _surfaceTractionMultiplier
				: AirFriction;

			if (Mathf.Abs(inputX) > 0.01f)
			{
				float moveStep = onFloor && velocity.X * inputX < 0f
					? Mathf.Max(accel, friction)
					: accel;
				velocity.X = Mathf.MoveToward(velocity.X, inputX * targetSpeed, moveStep * dt);
			}
			else
			{
				velocity.X = Mathf.MoveToward(velocity.X, 0f, friction * dt);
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
		_wasOnFloor = onFloor;

		UpdateVisualAnimation(inputX);
		UpdateVisualSquashAndStretch(dt);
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

		if (_collisionShape.Shape is RectangleShape2D rect)
		{
			_baseRectSize = rect.Size;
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

		_squashStretch = crouch
			? new Vector2(1.16f, CrouchVisualScaleY)
			: new Vector2(0.90f, 1.08f);
	}

	private void UpdateCrouchCollision(bool crouch)
	{
		if (_collisionShape?.Shape is not RectangleShape2D rect)
		{
			return;
		}

		float targetHeight = crouch ? _baseRectSize.Y * CrouchHeightMultiplier : _baseRectSize.Y;
		float offsetY = (_baseRectSize.Y - targetHeight) * 0.5f;
		rect.Size = new Vector2(_baseRectSize.X, targetHeight);
		_collisionShape.Position = new Vector2(_baseCollisionPosition.X, _baseCollisionPosition.Y + offsetY);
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
		_isCrouchDashing = asCrouchDash;
		_dashTimer = asCrouchDash ? CrouchDashDuration : DashDuration;
		_dashCooldownTimer = DashCooldown;
		_postDashGraceTimer = 0f;
		_ghostSpawnTimer = 0f;

		SetDashInvulnerability(true);

		if (asCrouchDash)
		{
			SetCrouching(true);
			_squashStretch = new Vector2(1.42f, CrouchVisualScaleY * 0.88f);
		}
		else
		{
			_squashStretch = new Vector2(1.38f, 0.68f);
		}

		if (_sprite is not null)
		{
			_sprite.Modulate = DashTint;
		}

		ApplyVisualTransform();
	}

	private void EndDash(bool onFloor, bool wantsCrouch)
	{
		_isCrouchDashing = false;
		_postDashGraceTimer = PostDashInvulnerabilityGrace;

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
		if (active)
		{
			CollisionMask = _baseCollisionMask & ~DashObstacleCollisionMask;
			CollisionLayer = _baseCollisionLayer & ~DashPlayerCollisionLayer;
		}
		else
		{
			CollisionMask = _baseCollisionMask;
			CollisionLayer = _baseCollisionLayer;
		}

		if (_vitalityComponent is not null && IsInstanceValid(_vitalityComponent))
		{
			_vitalityComponent.SetManualInvulnerable(active);
			if (active)
			{
				_vitalityComponent.StartInvulnerability(Mathf.Max(DashDuration, CrouchDashDuration) + PostDashInvulnerabilityGrace);
			}
		}
	}

	private void SpawnDashAfterimage()
	{
		Node? parent = GetParent();
		if (parent is null || _sprite is null)
		{
			return;
		}

		var ghost = new AnimatedSprite2D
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
			Modulate = new Color(DashTint.R, DashTint.G, DashTint.B, DashAfterimageAlpha)
		};

		parent.AddChild(ghost);
		parent.MoveChild(ghost, GetIndex());
		ghost.GlobalPosition = _sprite.GlobalPosition;
		ghost.GlobalRotation = _sprite.GlobalRotation;
		ghost.GlobalScale = _sprite.GlobalScale;

		Tween tween = ghost.CreateTween();
		tween.TweenProperty(ghost, ModulateAlphaPath, 0.0f, DashAfterimageFadeDuration);
		tween.TweenCallback(Callable.From(ghost.QueueFree));
	}

	private void UpdateVisualAnimation(float inputX)
	{
		if (_sprite?.SpriteFrames is null)
		{
			return;
		}

		StringName targetAnim;
		if (!IsOnFloor())
		{
			targetAnim = AnimJump;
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
		Vector2 targetSquash = _isCrouching
			? new Vector2(1.10f, CrouchVisualScaleY)
			: Vector2.One;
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

	private void HandleDeath()
	{
		if (_isDead || IsInvulnerable)
		{
			return;
		}

		_isDead = true;
		_dashTimer = 0f;
		_postDashGraceTimer = 0f;
		_isCrouchDashing = false;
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

		GD.Print("Player morto: vitalita esaurita (0%). Ricaricamento della scena...");

		SceneTree? tree = GetTree();
		if (tree is not null)
		{
			_reloadTimer = tree.CreateTimer(DeathReloadDelaySeconds, processAlways: false);
			_reloadTimer.Timeout += HandleReloadTimeout;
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