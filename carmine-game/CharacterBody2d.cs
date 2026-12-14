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
	[Export] public float CrouchDashSpeed = 860.0f;
	[Export] public float CrouchDashDuration = 0.20f;

	[ExportCategory("Salto Reattivo")]
	[Export] public float JumpVelocity = -560.0f;
	[Export] public float JumpCutMultiplier = 0.45f;
	[Export] public float FallGravityMultiplier = 1.85f;
	[Export] public float MaxFallSpeed = 950.0f;
	[Export] public float CoyoteTime = 0.10f;
	[Export] public float JumpBufferTime = 0.12f;

	[ExportCategory("Dash ed Effetti")]
	[Export] public float DashSpeed = 920.0f;
	[Export] public float DashDuration = 0.15f;
	[Export] public float DashCooldown = 0.40f;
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
	private static readonly StringName ActionSprint = new("sprint");

	private static readonly NodePath VitalityComponentPath = new("VitalityComponent");
	private static readonly NodePath VisualRootPath = new("VisualRoot");
	private static readonly NodePath ModulateAlphaPath = new("modulate:a");

	private VitalityComponent? _vitalityComponent;
	private Camera2D? _camera;
	private CanvasItem? _visualNode;
	private CanvasItem? _visualTransformNode;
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
	private float _baseCapsuleHeight;
	private float _baseCapsuleRadius;
	private float _baseCircleRadius;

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
	private float _ghostSpawnTimer;

	// Modificatori delle piattaforme speciali (Slow, Ice, SpeedBoost)
	private float _surfaceSpeedMultiplier = 1.0f;
	private float _surfaceTractionMultiplier = 1.0f;
	private float _surfaceModifierTimer;
	private float _speedBoostMultiplier = 1.0f;
	private float _speedBoostTimer;

	public bool IsCrouching => _isCrouching;
	public Vector2 CollisionCenterOffset => _baseCollisionPosition;

	public override void _Ready()
	{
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
		float zoom = Mathf.Max(0.25f, CameraZoom);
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

			bool isSprinting = !_isCrouching && IsSprintPressed();
			float baseSpeed = _isCrouching
				? CrouchSpeed
				: (isSprinting ? SprintSpeed : WalkSpeed);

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
		_collisionShape = GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
		if (_collisionShape is null)
		{
			foreach (Node child in GetChildren())
			{
				if (child is CollisionShape2D found)
				{
					_collisionShape = found;
					break;
				}
			}
		}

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

		switch (_collisionShape.Shape)
		{
			case RectangleShape2D rect:
				_baseRectSize = rect.Size;
				break;
			case CapsuleShape2D capsule:
				_baseCapsuleHeight = capsule.Height;
				_baseCapsuleRadius = capsule.Radius;
				break;
			case CircleShape2D circle:
				_baseCircleRadius = circle.Radius;
				break;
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

		if (crouch)
		{
			_squashStretch = new Vector2(1.16f, CrouchVisualScaleY);
		}
		else
		{
			_squashStretch = new Vector2(0.90f, 1.08f);
		}
	}

	private void UpdateCrouchCollision(bool crouch)
	{
		if (_collisionShape?.Shape is null)
		{
			return;
		}

		switch (_collisionShape.Shape)
		{
			case RectangleShape2D rect:
			{
				float targetHeight = crouch ? _baseRectSize.Y * CrouchHeightMultiplier : _baseRectSize.Y;
				float offsetY = (_baseRectSize.Y - targetHeight) * 0.5f;
				rect.Size = new Vector2(_baseRectSize.X, targetHeight);
				_collisionShape.Position = new Vector2(_baseCollisionPosition.X, _baseCollisionPosition.Y + offsetY);
				break;
			}
			case CapsuleShape2D capsule:
			{
				float minCapsuleHeight = _baseCapsuleRadius * 2.0f;
				float targetHeight = crouch
					? Mathf.Max(minCapsuleHeight, _baseCapsuleHeight * CrouchHeightMultiplier)
					: _baseCapsuleHeight;
				float offsetY = (_baseCapsuleHeight - targetHeight) * 0.5f;
				capsule.Height = targetHeight;
				_collisionShape.Position = new Vector2(_baseCollisionPosition.X, _baseCollisionPosition.Y + offsetY);
				break;
			}
			case CircleShape2D circle:
			{
				float targetRadius = crouch ? _baseCircleRadius * CrouchHeightMultiplier : _baseCircleRadius;
				float offsetY = _baseCircleRadius - targetRadius;
				circle.Radius = targetRadius;
				_collisionShape.Position = new Vector2(_baseCollisionPosition.X, _baseCollisionPosition.Y + offsetY);
				break;
			}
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
		_standUpQuery.CollisionMask = CollisionMask;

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
		CanvasItem? visualRoot = GetNodeOrNull<CanvasItem>(VisualRootPath);
		_visualNode = visualRoot is not null
			? FindPrimaryVisualNode(visualRoot) ?? visualRoot
			: FindPrimaryVisualNode(this);

		_visualTransformNode = visualRoot ?? _visualNode;
		if (_visualTransformNode is null)
		{
			return;
		}

		_baseVisualModulate = _visualTransformNode.Modulate;

		if (_visualTransformNode is Control control)
		{
			control.PivotOffset = new Vector2(control.Size.X * 0.5f, control.Size.Y);
			_baseVisualScale = new Vector2(Mathf.Abs(control.Scale.X), Mathf.Abs(control.Scale.Y));
			_baseVisualPosition = control.Position;
		}
		else if (_visualTransformNode is Node2D node2D)
		{
			_baseVisualScale = new Vector2(Mathf.Abs(node2D.Scale.X), Mathf.Abs(node2D.Scale.Y));
			_baseVisualPosition = node2D.Position;
			_visualBottomOffset = ComputeVisualBottomOffset(node2D);
		}

		_baseFlipH = _visualNode switch
		{
			Sprite2D sprite => sprite.FlipH,
			AnimatedSprite2D animatedSprite => animatedSprite.FlipH,
			TextureRect textureRect => textureRect.FlipH,
			_ => false
		};
	}

	private CanvasItem? FindPrimaryVisualNode(Node searchRoot)
	{
		return FindVisualByType<AnimatedSprite2D>(searchRoot)
			?? FindVisualByType<Sprite2D>(searchRoot)
			?? FindVisualByType<ColorRect>(searchRoot)
			?? FindVisualByType<TextureRect>(searchRoot)
			?? FindVisualByType<Polygon2D>(searchRoot)
			?? FindVisualByType<Control>(searchRoot)
			?? (CanvasItem?)FindFallbackNode2D(searchRoot);
	}

	private static T? FindVisualByType<T>(Node root) where T : CanvasItem
	{
		if (root is T rootMatch)
		{
			return rootMatch;
		}

		foreach (Node child in root.GetChildren())
		{
			if (child is T directMatch)
			{
				return directMatch;
			}

			T? nestedMatch = FindVisualByType<T>(child);
			if (nestedMatch is not null)
			{
				return nestedMatch;
			}
		}

		return null;
	}

	private Node2D? FindFallbackNode2D(Node root)
	{
		foreach (Node child in root.GetChildren())
		{
			if (child is Node2D node2D &&
				node2D is not CollisionShape2D &&
				node2D is not CollisionPolygon2D &&
				node2D is not Camera2D)
			{
				return node2D;
			}
		}

		return null;
	}

	private float ComputeVisualBottomOffset(Node2D transformNode)
	{
		CanvasItem? target = _visualNode;
		if (target is Sprite2D sprite && sprite.Texture is not null)
		{
			float frameHeight = sprite.RegionEnabled
				? sprite.RegionRect.Size.Y
				: sprite.Texture.GetSize().Y / Mathf.Max(1, sprite.Vframes);
			float factor = sprite.Centered ? 0.5f : 1.0f;
			float childScaleY = sprite == transformNode ? _baseVisualScale.Y : Mathf.Abs(sprite.Scale.Y) * _baseVisualScale.Y;
			float childOffsetY = sprite == transformNode ? 0f : sprite.Position.Y * _baseVisualScale.Y;
			return childOffsetY + (factor * frameHeight - sprite.Offset.Y) * childScaleY;
		}

		if (target is AnimatedSprite2D animatedSprite && animatedSprite.SpriteFrames is not null)
		{
			Texture2D? frameTex = animatedSprite.SpriteFrames.GetFrameTexture(animatedSprite.Animation, animatedSprite.Frame);
			if (frameTex is not null)
			{
				float factor = animatedSprite.Centered ? 0.5f : 1.0f;
				float childScaleY = animatedSprite == transformNode ? _baseVisualScale.Y : Mathf.Abs(animatedSprite.Scale.Y) * _baseVisualScale.Y;
				float childOffsetY = animatedSprite == transformNode ? 0f : animatedSprite.Position.Y * _baseVisualScale.Y;
				return childOffsetY + (factor * frameTex.GetSize().Y - animatedSprite.Offset.Y) * childScaleY;
			}
		}

		if (target is Control control && target != transformNode)
		{
			return (control.Position.Y + control.Size.Y * Mathf.Abs(control.Scale.Y)) * _baseVisualScale.Y;
		}

		return 0f;
	}

	private static bool IsSprintPressed()
	{
		if (InputMap.HasAction(ActionSprint))
		{
			return Input.IsActionPressed(ActionSprint);
		}

		return Input.IsKeyPressed(Key.Shift);
	}

	private void StartDash(bool asCrouchDash)
	{
		_isCrouchDashing = asCrouchDash;
		_dashTimer = asCrouchDash ? CrouchDashDuration : DashDuration;
		_dashCooldownTimer = DashCooldown;
		_ghostSpawnTimer = 0f;

		if (asCrouchDash)
		{
			SetCrouching(true);
			_squashStretch = new Vector2(1.42f, CrouchVisualScaleY * 0.88f);
		}
		else
		{
			_squashStretch = new Vector2(1.38f, 0.68f);
		}

		if (_visualTransformNode is not null)
		{
			_visualTransformNode.Modulate = DashTint;
		}

		ApplyVisualTransform();
	}

	private void EndDash(bool onFloor, bool wantsCrouch)
	{
		_isCrouchDashing = false;

		if (_visualTransformNode is not null)
		{
			_visualTransformNode.Modulate = _baseVisualModulate;
		}

		if (_isCrouching && (!onFloor || !wantsCrouch) && CanStandUp())
		{
			SetCrouching(false);
		}
	}

	private void SpawnDashAfterimage()
	{
		Node? parent = GetParent();
		if (parent is null || _visualNode is null)
		{
			return;
		}

		CanvasItem? ghost = CreateAfterimageNode(_visualNode);
		if (ghost is null)
		{
			return;
		}

		ghost.ZIndex = ZIndex;
		ghost.Modulate = new Color(DashTint.R, DashTint.G, DashTint.B, DashAfterimageAlpha);

		parent.AddChild(ghost);
		parent.MoveChild(ghost, GetIndex());
		SyncGhostGlobalTransform(_visualNode, ghost);

		Tween tween = ghost.CreateTween();
		tween.TweenProperty(ghost, ModulateAlphaPath, 0.0f, DashAfterimageFadeDuration);
		tween.TweenCallback(Callable.From(ghost.QueueFree));
	}

	private CanvasItem? CreateAfterimageNode(CanvasItem source)
	{
		switch (source)
		{
			case AnimatedSprite2D animatedSprite:
				return new AnimatedSprite2D
				{
					SpriteFrames = animatedSprite.SpriteFrames,
					Animation = animatedSprite.Animation,
					Frame = animatedSprite.Frame,
					FrameProgress = animatedSprite.FrameProgress,
					Centered = animatedSprite.Centered,
					Offset = animatedSprite.Offset,
					FlipH = animatedSprite.FlipH,
					FlipV = animatedSprite.FlipV
				};

			case Sprite2D sprite:
				return new Sprite2D
				{
					Texture = sprite.Texture,
					Centered = sprite.Centered,
					Offset = sprite.Offset,
					FlipH = sprite.FlipH,
					FlipV = sprite.FlipV,
					Hframes = sprite.Hframes,
					Vframes = sprite.Vframes,
					Frame = sprite.Frame,
					RegionEnabled = sprite.RegionEnabled,
					RegionRect = sprite.RegionRect
				};

			case ColorRect:
				return new ColorRect
				{
					Color = Colors.White
				};

			case TextureRect textureRect:
				return new TextureRect
				{
					Texture = textureRect.Texture,
					ExpandMode = textureRect.ExpandMode,
					StretchMode = textureRect.StretchMode,
					FlipH = textureRect.FlipH,
					FlipV = textureRect.FlipV
				};

			case Polygon2D polygon:
				return new Polygon2D
				{
					Polygon = polygon.Polygon,
					UV = polygon.UV,
					Texture = polygon.Texture,
					Offset = polygon.Offset,
					Color = Colors.White
				};

			case Node2D compositeRoot:
				return CreateCompositeAfterimage(compositeRoot);

			default:
				return null;
		}
	}

	private Node2D CreateCompositeAfterimage(Node2D compositeRoot)
	{
		Node2D container = new();
		foreach (Node child in compositeRoot.GetChildren())
		{
			if (child is not CanvasItem childVisual || !childVisual.Visible)
			{
				continue;
			}

			CanvasItem? childGhost = CreateAfterimageNode(childVisual);
			if (childGhost is null)
			{
				continue;
			}

			if (childVisual is Node2D src2D && childGhost is Node2D dst2D)
			{
				dst2D.Position = src2D.Position;
				dst2D.Rotation = src2D.Rotation;
				dst2D.Scale = src2D.Scale;
			}
			else if (childVisual is Control srcCtrl && childGhost is Control dstCtrl)
			{
				dstCtrl.Position = srcCtrl.Position;
				dstCtrl.Size = srcCtrl.Size;
				dstCtrl.PivotOffset = srcCtrl.PivotOffset;
				dstCtrl.Rotation = srcCtrl.Rotation;
				dstCtrl.Scale = srcCtrl.Scale;
			}

			container.AddChild(childGhost);
		}

		return container;
	}

	private static void SyncGhostGlobalTransform(CanvasItem source, CanvasItem ghost)
	{
		if (source is Node2D src2D && ghost is Node2D dst2D)
		{
			dst2D.GlobalPosition = src2D.GlobalPosition;
			dst2D.GlobalRotation = src2D.GlobalRotation;
			dst2D.GlobalScale = src2D.GlobalScale;
			return;
		}

		if (source is Control srcCtrl && ghost is Control dstCtrl)
		{
			float globalRotation = srcCtrl.GetGlobalTransform().Rotation;
			if (Mathf.IsZeroApprox(globalRotation))
			{
				Rect2 visualRect = srcCtrl.GetGlobalRect().Abs();
				dstCtrl.Size = visualRect.Size;
				dstCtrl.GlobalPosition = visualRect.Position;
			}
			else
			{
				Transform2D parentGlobal = dstCtrl.GetParent() is CanvasItem parentCanvas
					? parentCanvas.GetGlobalTransform()
					: Transform2D.Identity;
				dstCtrl.Size = srcCtrl.Size;
				dstCtrl.PivotOffset = srcCtrl.PivotOffset;
				dstCtrl.Scale = srcCtrl.Scale;
				dstCtrl.Rotation = globalRotation - parentGlobal.Rotation;
				dstCtrl.GlobalPosition = srcCtrl.GlobalPosition;
			}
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
		if (_visualTransformNode is null)
		{
			return;
		}

		bool flipFacing = _facingDirection < 0f;

		switch (_visualNode)
		{
			case Sprite2D sprite:
				sprite.FlipH = flipFacing ? !_baseFlipH : _baseFlipH;
				break;
			case AnimatedSprite2D animatedSprite:
				animatedSprite.FlipH = flipFacing ? !_baseFlipH : _baseFlipH;
				break;
			case TextureRect textureRect:
				textureRect.FlipH = flipFacing ? !_baseFlipH : _baseFlipH;
				break;
		}

		bool usesFlipH = _visualNode is Sprite2D or AnimatedSprite2D or TextureRect;
		float scaleXSign = usesFlipH ? 1.0f : _facingDirection;
		Vector2 finalScale = new(
			_baseVisualScale.X * _squashStretch.X * scaleXSign,
			_baseVisualScale.Y * _squashStretch.Y
		);

		if (_visualTransformNode is Control control)
		{
			control.Scale = finalScale;
		}
		else if (_visualTransformNode is Node2D node2D)
		{
			node2D.Scale = finalScale;
			node2D.Position = new Vector2(
				_baseVisualPosition.X,
				_baseVisualPosition.Y + _visualBottomOffset * (1.0f - _squashStretch.Y)
			);
		}
	}

	private void HandleDeath()
	{
		if (_isDead)
		{
			return;
		}

		_isDead = true;
		_dashTimer = 0f;
		_isCrouchDashing = false;
		ResetMovementModifiers();
		if (_visualTransformNode is not null)
		{
			_visualTransformNode.Modulate = _baseVisualModulate;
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
