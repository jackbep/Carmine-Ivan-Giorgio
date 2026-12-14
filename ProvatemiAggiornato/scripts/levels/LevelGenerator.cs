using System;
using CarmineGame.Autoload;
using CarmineGame.Components;
using Godot;

namespace CarmineGame.Levels;

/// <summary>
/// Builds a brand-new random side-scroller level every time it is asked to (at game start and whenever the
/// player reaches the exit portal). The layout comes from <see cref="LevelPlanner"/>; this node only turns the
/// plan into Godot nodes and takes care of camera, spawn, falling into the void and the level HUD.
/// Seeds come from <see cref="RunManager.RoomRng"/>, so the same run seed always yields the same sequence of levels.
/// </summary>
[GlobalClass]
public partial class LevelGenerator : Node2D
{
	private struct Checkpoint
	{
		public float Left;
		public float Right;
		public float Top;
		public Vector2 Respawn;
	}

	private static readonly (Color Background, Color Platform, Color Portal)[] Palettes =
	{
		(new Color("#1a0b12"), new Color("#8c2f4a"), new Color("#ff7a9c")), // Cremisi
		(new Color("#0b1a12"), new Color("#2f8c5a"), new Color("#7dffb0")), // Verde
		(new Color("#140b1f"), new Color("#6a3fa0"), new Color("#c59bff")), // Viola
		(new Color("#0b1620"), new Color("#3f86a8"), new Color("#8fe3ff")), // Glaciale
		(new Color("#1f0f08"), new Color("#b4592a"), new Color("#ffb36b")), // Rovente
		(new Color("#101218"), new Color("#6f7a96"), new Color("#d4dcff")), // Lunare
	};

	/// <summary>Player to place at the start of every level. If empty, the first CharacterBody2D sibling is used.</summary>
	[Export]
	public CharacterBody2D? Player { get; set; }

	/// <summary>Optional: receives <see cref="FallPenalty"/> damage when the player falls into the void.</summary>
	[Export]
	public VitalityComponent? Vitality { get; set; }

	[ExportGroup("Player physics (keep in sync with the player script)")]
	[Export]
	public float PlayerMoveSpeed { get; set; } = 300f;

	[Export]
	public float PlayerJumpSpeed { get; set; } = 400f;

	[ExportGroup("Time budget (the player's life is time)")]
	/// <summary>Estimated seconds to cross the FIRST level. Level length is sized from this, so it fits the time budget.</summary>
	[Export]
	public float TargetClearSeconds { get; set; } = 12f;

	/// <summary>Extra target seconds added for each further level (capped, see <see cref="MaxExtraTargetSeconds"/>).</summary>
	[Export]
	public float TargetSecondsPerLevel { get; set; } = 0.5f;

	[Export]
	public float MaxExtraTargetSeconds { get; set; } = 6f;

	[ExportGroup("Rules")]
	/// <summary>Vitality (= time) lost when falling into the void. The walk back to the checkpoint already costs time too.</summary>
	[Export]
	public float FallPenalty { get; set; } = 5f;

	/// <summary>Bonus vitality (= time) granted by each Chrono Orb pickup.</summary>
	[Export]
	public float OrbTimeBonus { get; set; } = 6f;

	/// <summary>Extra vitality (= time) awarded when clearing a level within <see cref="LevelPlan.EstimatedClearSeconds"/>.</summary>
	[Export]
	public float ParTimeBonus { get; set; } = 5f;

	/// <summary>Extra vitality (= time) awarded when clearing a level without falling into the void.</summary>
	[Export]
	public float CleanClearBonus { get; set; } = 3f;

	/// <summary>When the time bar hits zero, show the Game Over screen and allow restarting from level 1.</summary>
	[Export]
	public bool RestartOnTimeUp { get; set; } = true;

	[Export]
	public bool ShowHud { get; set; } = true;

	[ExportGroup("Debug")]
	/// <summary>0 = random levels from the run seed. Any other value forces a fixed, repeatable level sequence.</summary>
	[Export]
	public long DebugSeed { get; set; }

	/// <summary>F9 skips to a freshly generated level.</summary>
	[Export]
	public bool DebugHotkeys { get; set; } = true;

	private LevelPlan? _plan;
	private Node2D? _container;
	private LevelGoal? _goal;
	private Camera2D? _camera;
	private ColorRect? _background;
	private Label? _hudLabel;
	private Label? _toastLabel;
	private CanvasLayer? _gameOverLayer;
	private Label? _gameOverStatsLabel;
	private Button? _retryButton;
	private Checkpoint[] _checkpoints = Array.Empty<Checkpoint>();
	private Vector2 _respawn;
	private Vector2 _bodyOffset;
	private float _halfHeight = 29f;
	private float _killGlobalY;
	private float _baseGravity = 980f;
	private bool _gravityChanged;
	private int _levelNumber;
	private float _levelElapsed;
	private int _fallsThisLevel;
	private int _orbsCollectedThisRun;
	private float _toastTimer;
	private PlatformKind? _lastToastKind;
	private float _lastKindToastCooldown;
	private bool _isGameOver;
	private float _gameOverGraceTimer;

	/// <summary>Number of the level currently on screen (1-based, 0 before the first one).</summary>
	public int LevelNumber => _levelNumber;

	public override void _Ready()
	{
		_baseGravity = ProjectSettings.GetSetting("physics/2d/default_gravity", 980f).AsSingle();

		ResolveSiblings();
		ResolvePlayerShape();
		CreateBackdropAndHud();
		CreateGameOverOverlay();

		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnVitalityDepleted += HandleTimeUp;
		}

		// Deferred: the scene root (TestVitality) calls RunManager.StartNewRun() in its own _Ready,
		// which runs AFTER the children's, and we want the freshly seeded RoomRng.
		CallDeferred(MethodName.StartLevel);
	}

	public override void _ExitTree()
	{
		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnVitalityDepleted -= HandleTimeUp;
		}

		if (_goal is not null && IsInstanceValid(_goal))
		{
			_goal.Reached -= OnGoalReached;
		}

		if (_retryButton is not null && IsInstanceValid(_retryButton))
		{
			_retryButton.Pressed -= OnRetryPressed;
		}

		if (_isGameOver && IsInsideTree())
		{
			GetTree().Paused = false;
		}

		RestoreGravity();
	}

	public override void _Process(double delta)
	{
		float dt = (float)delta;

		if (_isGameOver)
		{
			if (_gameOverGraceTimer > 0f)
			{
				_gameOverGraceTimer -= dt;
			}

			return;
		}

		_levelElapsed += dt;

		if (_lastKindToastCooldown > 0f)
		{
			_lastKindToastCooldown -= dt;
		}

		if (_toastTimer > 0f)
		{
			_toastTimer -= dt;
			if (_toastTimer <= 0f && _toastLabel is not null)
			{
				_toastLabel.Visible = false;
			}
		}
	}

	public override void _UnhandledKeyInput(InputEvent @event)
	{
		if (_isGameOver)
		{
			if (_gameOverGraceTimer <= 0f && @event is InputEventKey { Pressed: true, Echo: false } key
				&& key.PhysicalKeycode is Key.Enter or Key.KpEnter or Key.R or Key.Space)
			{
				GetViewport().SetInputAsHandled();
				OnRetryPressed();
			}

			return;
		}

		if (DebugHotkeys && @event is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F9 })
		{
			CallDeferred(MethodName.StartLevel);
		}
	}

	public override void _PhysicsProcess(double delta)
	{
		if (Player is null || _plan is null)
		{
			return;
		}

		if (Player.IsOnFloor())
		{
			UpdateCheckpoint();
		}

		if (Player.GlobalPosition.Y + _bodyOffset.Y > _killGlobalY)
		{
			HandleFall();
		}
	}

	/// <summary>Generates and builds the next level, replacing the current one.</summary>
	public void StartLevel()
	{
		_levelNumber++;
		ulong seed = NextSeed();
		var motion = new PlayerMotion(PlayerMoveSpeed, PlayerJumpSpeed, _baseGravity);
		float target = TargetClearSeconds + Mathf.Min((_levelNumber - 1) * TargetSecondsPerLevel, MaxExtraTargetSeconds);
		_plan = LevelPlanner.Generate(seed, _levelNumber, motion, target);
		BuildLevel(_plan);
	}

	// ---- Setup -----------------------------------------------------------------------------------------------

	private void ResolveSiblings()
	{
		Node? parent = GetParent();
		if (parent is null)
		{
			return;
		}

		foreach (Node child in parent.GetChildren())
		{
			if (Player is null && child is CharacterBody2D body)
			{
				Player = body;
			}
			else if (Vitality is null && child is VitalityComponent vitality)
			{
				Vitality = vitality;
			}
		}

		if (Player is null)
		{
			GD.PushWarning("LevelGenerator: no player found, levels will be built without spawning anyone.");
		}
	}

	private void ResolvePlayerShape()
	{
		if (Player is null)
		{
			return;
		}

		foreach (Node child in Player.GetChildren())
		{
			if (child is CollisionShape2D shape)
			{
				_bodyOffset = shape.Position;
				if (shape.Shape is RectangleShape2D rect)
				{
					_halfHeight = rect.Size.Y * 0.5f;
				}
				else if (shape.Shape is CapsuleShape2D capsule)
				{
					_halfHeight = capsule.Height * 0.5f;
				}

				break;
			}
		}
	}

	private void CreateBackdropAndHud()
	{
		var backLayer = new CanvasLayer { Layer = -10 };
		_background = new ColorRect
		{
			AnchorRight = 1f,
			AnchorBottom = 1f,
			MouseFilter = Control.MouseFilterEnum.Ignore,
			Color = Palettes[0].Background
		};
		backLayer.AddChild(_background);
		AddChild(backLayer);

		if (!ShowHud)
		{
			return;
		}

		var hudLayer = new CanvasLayer { Layer = 5 };
		_hudLabel = new Label
		{
			Position = new Vector2(8f, 32f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_hudLabel.AddThemeFontSizeOverride("font_size", 10);
		_hudLabel.AddThemeColorOverride("font_color", new Color(1f, 1f, 1f, 0.9f));
		_hudLabel.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.8f));
		_hudLabel.AddThemeConstantOverride("shadow_offset_x", 1);
		_hudLabel.AddThemeConstantOverride("shadow_offset_y", 1);
		hudLayer.AddChild(_hudLabel);

		_toastLabel = new Label
		{
			Position = new Vector2(8f, 64f),
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_toastLabel.AddThemeFontSizeOverride("font_size", 11);
		_toastLabel.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.9f));
		_toastLabel.AddThemeConstantOverride("shadow_offset_x", 1);
		_toastLabel.AddThemeConstantOverride("shadow_offset_y", 1);
		hudLayer.AddChild(_toastLabel);

		AddChild(hudLayer);
	}

	private void CreateGameOverOverlay()
	{
		_gameOverLayer = new CanvasLayer
		{
			Layer = 20,
			Visible = false,
			ProcessMode = ProcessModeEnum.Always
		};

		var backdrop = new ColorRect
		{
			AnchorRight = 1f,
			AnchorBottom = 1f,
			Color = new Color(0.05f, 0.02f, 0.04f, 0.84f)
		};
		_gameOverLayer.AddChild(backdrop);

		var center = new CenterContainer
		{
			AnchorRight = 1f,
			AnchorBottom = 1f
		};
		_gameOverLayer.AddChild(center);

		var panel = new PanelContainer();
		var panelStyle = new StyleBoxFlat
		{
			BgColor = new Color(0.11f, 0.06f, 0.09f, 0.96f),
			BorderColor = new Color(0.92f, 0.25f, 0.35f, 1f),
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 6,
			CornerRadiusTopRight = 6,
			CornerRadiusBottomLeft = 6,
			CornerRadiusBottomRight = 6,
			ContentMarginLeft = 24,
			ContentMarginTop = 18,
			ContentMarginRight = 24,
			ContentMarginBottom = 18
		};
		panel.AddThemeStyleboxOverride("panel", panelStyle);
		center.AddChild(panel);

		var vbox = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
		vbox.AddThemeConstantOverride("separation", 8);
		panel.AddChild(vbox);

		var title = new Label
		{
			Text = "GAME OVER",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		title.AddThemeFontSizeOverride("font_size", 24);
		title.AddThemeColorOverride("font_color", new Color(1f, 0.32f, 0.4f));
		vbox.AddChild(title);

		var subtitle = new Label
		{
			Text = "Il tempo e' scaduto!",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		subtitle.AddThemeFontSizeOverride("font_size", 12);
		subtitle.AddThemeColorOverride("font_color", new Color(0.95f, 0.85f, 0.88f));
		vbox.AddChild(subtitle);

		_gameOverStatsLabel = new Label
		{
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_gameOverStatsLabel.AddThemeFontSizeOverride("font_size", 10);
		_gameOverStatsLabel.AddThemeColorOverride("font_color", new Color(0.78f, 0.78f, 0.84f));
		vbox.AddChild(_gameOverStatsLabel);

		_retryButton = new Button
		{
			Text = "Ricomincia da capo",
			CustomMinimumSize = new Vector2(160f, 28f),
			SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter
		};
		_retryButton.AddThemeFontSizeOverride("font_size", 12);
		_retryButton.Pressed += OnRetryPressed;
		vbox.AddChild(_retryButton);

		var hint = new Label
		{
			Text = "Premi INVIO, SPAZIO o R per riprovare",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		hint.AddThemeFontSizeOverride("font_size", 9);
		hint.AddThemeColorOverride("font_color", new Color(0.6f, 0.6f, 0.68f));
		vbox.AddChild(hint);

		AddChild(_gameOverLayer);
	}

	private ulong NextSeed()
	{
		if (DebugSeed != 0)
		{
			return unchecked((ulong)DebugSeed + (ulong)(_levelNumber - 1));
		}

		RandomNumberGenerator? rng = RunManager.Instance?.RoomRng;
		if (rng is not null)
		{
			return ((ulong)rng.Randi() << 32) | rng.Randi();
		}

		return ((ulong)GD.Randi() << 32) | GD.Randi();
	}

	// ---- Level construction ----------------------------------------------------------------------------------

	private void BuildLevel(LevelPlan plan)
	{
		ClearLevel();

		(Color background, Color platformColor, Color portalColor) = Palettes[plan.PaletteIndex % Palettes.Length];
		if (_background is not null)
		{
			_background.Color = background;
		}

		_container = new Node2D { Name = "Level" };
		AddChild(_container);

		_levelElapsed = 0f;
		_fallsThisLevel = 0;

		foreach (PlatformSpec spec in plan.Platforms)
		{
			var platform = new LevelPlatform();
			platform.Setup(spec, platformColor, Vitality, OnPlayerLandedSpecial);
			_container.AddChild(platform);
			AddTrackGuide(spec);
		}

		SpawnTimePickups(plan);

		_goal = new LevelGoal();
		_goal.Setup(new Vector2(plan.GoalX, plan.GoalY - 30f), portalColor);
		_goal.Reached += OnGoalReached;
		_container.AddChild(_goal);

		BuildCheckpoints(plan);
		_killGlobalY = ToGlobal(new Vector2(0f, plan.KillY)).Y;
		ApplyGravity(plan.GravityScale);

		// VitalityComponent pauses the time decay when a room is cleared; the new level starts the clock again.
		if (Vitality is not null)
		{
			Vitality.IsDecayPaused = false;
		}

		_respawn = ToGlobal(new Vector2(plan.StartX, plan.StartY));
		PlacePlayer(_respawn);
		SetupCamera(plan);
		UpdateHud(plan);

		GD.Print(
			$"[LevelGenerator] Livello {plan.LevelNumber} '{plan.Name}' seed={plan.Seed} " +
			$"piattaforme={plan.Platforms.Count} speciali={plan.SpecialCount} tempo_stimato={plan.EstimatedClearSeconds:0.0}s gravita={plan.GravityScale:0.00}");
	}

	private void ClearLevel()
	{
		if (_goal is not null && IsInstanceValid(_goal))
		{
			_goal.Reached -= OnGoalReached;
		}

		_goal = null;

		if (_container is not null && IsInstanceValid(_container))
		{
			RemoveChild(_container);
			_container.QueueFree();
		}

		_container = null;
	}

	private void AddTrackGuide(PlatformSpec spec)
	{
		if (_container is null)
		{
			return;
		}

		Vector2[]? points = null;
		bool closed = false;
		switch (spec.Kind)
		{
			case PlatformKind.MovingHorizontal:
				points = new[]
				{
					new Vector2(spec.X - spec.Amplitude, spec.Y),
					new Vector2(spec.X + spec.Amplitude, spec.Y)
				};
				break;
			case PlatformKind.MovingVertical:
				points = new[]
				{
					new Vector2(spec.X, spec.Y - spec.Amplitude),
					new Vector2(spec.X, spec.Y + spec.Amplitude)
				};
				break;
			case PlatformKind.Orbit:
				const int segments = 32;
				points = new Vector2[segments];
				for (int i = 0; i < segments; i++)
				{
					float a = Mathf.Tau * i / segments;
					points[i] = new Vector2(spec.X + Mathf.Cos(a) * spec.Amplitude, spec.Y + Mathf.Sin(a) * spec.Amplitude);
				}

				closed = true;
				break;
		}

		if (points is null)
		{
			return;
		}

		_container.AddChild(new Line2D
		{
			Points = points,
			Closed = closed,
			Width = 2f,
			DefaultColor = new Color(1f, 1f, 1f, 0.15f),
			ZIndex = -1
		});
	}

	private void BuildCheckpoints(LevelPlan plan)
	{
		var list = new System.Collections.Generic.List<Checkpoint>();
		foreach (PlatformSpec p in plan.Platforms)
		{
			if (!p.MainPath || p.Kind != PlatformKind.Static)
			{
				continue;
			}

			Vector2 topLeft = ToGlobal(new Vector2(p.Swept.X, p.Swept.Y));
			Vector2 topRight = ToGlobal(new Vector2(p.Swept.Right, p.Swept.Y));
			list.Add(new Checkpoint
			{
				Left = topLeft.X,
				Right = topRight.X,
				Top = topLeft.Y,
				Respawn = ToGlobal(new Vector2(p.X, p.Swept.Y))
			});
		}

		_checkpoints = list.ToArray();
	}

	// ---- Player, camera, gravity -----------------------------------------------------------------------------

	private void PlacePlayer(Vector2 surfacePoint)
	{
		if (Player is null)
		{
			return;
		}

		Player.GlobalPosition = surfacePoint - _bodyOffset + new Vector2(0f, -_halfHeight - 1f);
		Player.Velocity = Vector2.Zero;
		if (Player is CharacterBody2d playerBody)
		{
			playerBody.ResetMovementModifiers();
		}
	}

	private void SetupCamera(LevelPlan plan)
	{
		if (Player is null)
		{
			return;
		}

		if (_camera is null || !IsInstanceValid(_camera))
		{
			foreach (Node child in Player.GetChildren())
			{
				if (child is Camera2D existing)
				{
					_camera = existing;
					break;
				}
			}

			if (_camera is null)
			{
				_camera = new Camera2D
				{
					Position = _bodyOffset,
					PositionSmoothingEnabled = true,
					PositionSmoothingSpeed = 8f,
					LimitSmoothed = true
				};
				Player.AddChild(_camera);
				_camera.MakeCurrent();
			}
		}

		Vector2 viewport = GetViewportRect().Size;
		float minX = plan.MinX;
		float maxX = Mathf.Max(plan.MaxX, plan.MinX + viewport.X);
		float minY = plan.MinY;
		float maxY = Mathf.Max(plan.MaxY, plan.MinY + viewport.Y);

		Vector2 topLeft = ToGlobal(new Vector2(minX, minY));
		Vector2 bottomRight = ToGlobal(new Vector2(maxX, maxY));
		_camera.LimitLeft = Mathf.FloorToInt(topLeft.X);
		_camera.LimitTop = Mathf.FloorToInt(topLeft.Y);
		_camera.LimitRight = Mathf.CeilToInt(bottomRight.X);
		_camera.LimitBottom = Mathf.CeilToInt(bottomRight.Y);
		_camera.ResetSmoothing();
	}

	private void ApplyGravity(float scale)
	{
		if (!IsInsideTree())
		{
			return;
		}

		PhysicsServer2D.AreaSetParam(
			GetWorld2D().Space, PhysicsServer2D.AreaParameter.Gravity, _baseGravity * scale);
		_gravityChanged = !Mathf.IsEqualApprox(scale, 1f);
	}

	private void RestoreGravity()
	{
		if (!_gravityChanged || !IsInsideTree())
		{
			return;
		}

		PhysicsServer2D.AreaSetParam(GetWorld2D().Space, PhysicsServer2D.AreaParameter.Gravity, _baseGravity);
		_gravityChanged = false;
	}

	// ---- Gameplay hooks --------------------------------------------------------------------------------------

	private void UpdateCheckpoint()
	{
		if (Player is null)
		{
			return;
		}

		float footX = Player.GlobalPosition.X + _bodyOffset.X;
		float footY = Player.GlobalPosition.Y + _bodyOffset.Y + _halfHeight;
		for (int i = 0; i < _checkpoints.Length; i++)
		{
			ref readonly Checkpoint c = ref _checkpoints[i];
			if (footX >= c.Left && footX <= c.Right && Mathf.Abs(footY - c.Top) < 6f)
			{
				_respawn = c.Respawn;
				return;
			}
		}
	}

	private void HandleFall()
	{
		_fallsThisLevel++;
		Vitality?.TakeDamage(FallPenalty, this);
		ShowToast($"Caduta! -{FallPenalty:0}s", new Color(1f, 0.35f, 0.35f));
		PlacePlayer(_respawn);
		_camera?.ResetSmoothing();
	}

	private void HandleTimeUp()
	{
		if (!RestartOnTimeUp || _isGameOver)
		{
			return;
		}

		// Deferred: the signal comes from inside the vitality update.
		CallDeferred(MethodName.ShowGameOver);
	}

	/// <summary>Freezes gameplay and displays the Game Over overlay so the player can restart from level 1.</summary>
	public void ShowGameOver()
	{
		if (_isGameOver)
		{
			return;
		}

		_isGameOver = true;
		_gameOverGraceTimer = 0.4f;
		if (Vitality is not null)
		{
			Vitality.IsDecayPaused = true;
		}

		if (IsInsideTree())
		{
			GetTree().Paused = true;
		}

		if (_gameOverStatsLabel is not null)
		{
			int cleared = Mathf.Max(0, _levelNumber - 1);
			ulong seed = RunManager.Instance?.MasterSeed ?? 0UL;
			_gameOverStatsLabel.Text =
				$"Livello raggiunto: {_levelNumber}   |   Completati: {cleared}\n" +
				$"Orbi raccolti: {_orbsCollectedThisRun}   |   Seed: {seed:X}";
		}

		if (_gameOverLayer is not null)
		{
			_gameOverLayer.Visible = true;
		}

		_retryButton?.GrabFocus();
	}

	private void OnRetryPressed()
	{
		if (IsInsideTree())
		{
			GetTree().Paused = false;
		}

		RestartRun();
	}

	/// <summary>Reloads the scene: <c>StartNewRun()</c> runs again and the first level of a new random run appears.</summary>
	public void RestartRun()
	{
		if (IsInsideTree())
		{
			GetTree().Paused = false;
		}

		RunManager.Instance?.StartNewRun();
		GetTree().ReloadCurrentScene();
	}

	private void OnGoalReached()
	{
		if (_isGameOver)
		{
			return;
		}

		EventBus.Instance?.EmitRoomCleared();

		float bonus = 0f;
		bool fastClear = _plan is not null && _levelElapsed <= _plan.EstimatedClearSeconds;
		bool cleanClear = _fallsThisLevel == 0;

		if (fastClear)
		{
			bonus += ParTimeBonus;
		}

		if (cleanClear)
		{
			bonus += CleanClearBonus;
		}

		if (bonus > 0f && Vitality is not null)
		{
			Vitality.ModifyVitality(bonus);
			string reason = fastClear && cleanClear
				? $"VELOCE + PULITO! +{bonus:0}s"
				: fastClear
					? $"VELOCE! +{bonus:0}s"
					: $"NESSUNA CADUTA! +{bonus:0}s";
			ShowToast(reason, new Color(0.45f, 1f, 0.65f));
		}

		// Never rebuild physics bodies from inside a physics callback.
		CallDeferred(MethodName.StartLevel);
	}

	private void SpawnTimePickups(LevelPlan plan)
	{
		if (_container is null)
		{
			return;
		}

		ulong state = plan.Seed ^ 0x9E3779B97F4A7C15UL;
		foreach (PlatformSpec p in plan.Platforms)
		{
			bool stationary = p.Kind is PlatformKind.Static or PlatformKind.OneWay or PlatformKind.Conveyor
				or PlatformKind.Slow or PlatformKind.SpeedBoost or PlatformKind.TimeDrain or PlatformKind.Ice;
			if (!stationary)
			{
				continue;
			}

			bool eligible = !p.MainPath || p.Kind is PlatformKind.TimeDrain or PlatformKind.Slow;
			if (!eligible)
			{
				continue;
			}

			state ^= state >> 12;
			state ^= state << 25;
			state ^= state >> 27;
			float roll = ((state * 0x2545F4914F6CDD1DUL) >> 40) / 16777216f;
			float chance = p.MainPath ? 0.55f : 0.65f;
			if (roll > chance)
			{
				continue;
			}

			var pickup = new TimePickup();
			pickup.Setup(new Vector2(p.X, p.Y - PlatformSpec.Height * 0.5f - 20f), OrbTimeBonus);
			pickup.Collected += OnPickupCollected;
			_container.AddChild(pickup);
		}
	}

	private void OnPickupCollected(float amount)
	{
		_orbsCollectedThisRun++;
		Vitality?.ModifyVitality(amount);
		ShowToast($"+{amount:0}s ORB!", new Color(1f, 0.88f, 0.25f));
	}

	private void OnPlayerLandedSpecial(PlatformKind kind)
	{
		if (_lastToastKind == kind && _lastKindToastCooldown > 0f)
		{
			return;
		}

		_lastToastKind = kind;
		_lastKindToastCooldown = 1.5f;

		switch (kind)
		{
			case PlatformKind.Slow:
				ShowToast("MELMA: Rallentato!", new Color(0.82f, 0.50f, 0.98f));
				break;
			case PlatformKind.SpeedBoost:
				ShowToast("TURBO: +Velocita'!", new Color(0.25f, 1f, 0.78f));
				break;
			case PlatformKind.TimeDrain:
				ShowToast("CORROSIVA: Tempo drenato!", new Color(1f, 0.35f, 0.30f));
				break;
			case PlatformKind.Ice:
				ShowToast("GHIACCIO: Scivoloso!", new Color(0.70f, 0.94f, 1f));
				break;
		}
	}

	private void ShowToast(string message, Color color)
	{
		if (_toastLabel is null || !IsInstanceValid(_toastLabel))
		{
			return;
		}

		_toastLabel.Text = message;
		_toastLabel.AddThemeColorOverride("font_color", color);
		_toastLabel.Visible = true;
		_toastTimer = 1.6f;
	}

	private void UpdateHud(LevelPlan plan)
	{
		if (_hudLabel is null)
		{
			return;
		}

		string gravity = plan.GravityScale < 0.99f ? "  |  Gravita' lunare" : string.Empty;
		_hudLabel.Text =
			$"Livello {plan.LevelNumber}  -  {plan.Name}{gravity}\n" +
			$"Tempo stimato ~{plan.EstimatedClearSeconds:0}s   speciali {plan.SpecialCount}/{plan.Platforms.Count}   seed {plan.Seed:X}";
	}
}
