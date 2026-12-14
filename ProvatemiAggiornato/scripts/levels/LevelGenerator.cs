using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Components;
using Godot;

namespace CarmineGame.Levels;

/// <summary>
/// Procedural side-scroller world builder. Turns a <see cref="LevelPlan"/> into a multi-layered,
/// biome-driven stage with environmental mutators, slide/crouch gates, pulse lasers, aerial boost
/// rings, dynamic look-ahead camera, particle feedback, and live pacing HUD.
/// </summary>
[GlobalClass]
public partial class LevelGenerator : Node2D
{
	private readonly record struct BiomeTheme(
		string Name,
		Color SkyTop,
		Color SkyBottom,
		Color FarSilhouette,
		Color MidSilhouette,
		Color Platform,
		Color Portal,
		Color Particle,
		int ArchitectureStyle);

	private enum MutatorKind
	{
		None,
		Tailwind,
		Headwind,
		ChronoSurge,
		LowClearanceProtocol,
		HeavyGravity
	}

	private readonly record struct LevelMutator(
		MutatorKind Kind,
		string Title,
		string Description,
		Color Accent);

	private struct Checkpoint
	{
		public float Left;
		public float Right;
		public float Top;
		public Vector2 Respawn;
	}

	private sealed class LaserHazard
	{
		public Vector2 Top;
		public Vector2 Bottom;
		public Area2D Area = null!;
		public Node2D Visual = null!;
		public float Phase;
		public float CycleDuration;
		public float OffRatio;
		public float WarnRatio;
		public float StateProgress;
		public int State; // 0 = off, 1 = warning, 2 = active
	}

	private sealed class BoostRing
	{
		public Vector2 Position;
		public float DirectionX;
		public Area2D Area = null!;
		public Node2D Visual = null!;
		public float Cooldown;
		public float PulsePhase;
	}

	private struct Xorshift64
	{
		private ulong _state;

		public Xorshift64(ulong seed)
		{
			_state = seed == 0UL ? 0x9E3779B97F4A7C15UL : seed;
		}

		public ulong NextULong()
		{
			ulong x = _state;
			x ^= x << 13;
			x ^= x >> 7;
			x ^= x << 17;
			_state = x;
			return x;
		}

		public float NextFloat() => ((NextULong() >> 40) / 16777216f);

		public float Range(float min, float max) => min + (max - min) * NextFloat();

		public int RangeInt(int minInclusive, int maxExclusive)
		{
			if (maxExclusive <= minInclusive)
			{
				return minInclusive;
			}

			return minInclusive + (int)(NextULong() % (ulong)(maxExclusive - minInclusive));
		}
	}

	private static readonly BiomeTheme[] Biomes =
	{
		new("Cittadella Cremisi", new Color("#14060c"), new Color("#2c0d19"), new Color("#3c1222"), new Color("#561930"), new Color("#9e3352"), new Color("#ff7da0"), new Color("#ff9cb8"), 0),
		new("Foresta Smeraldo", new Color("#06140d"), new Color("#0f2b1d"), new Color("#143b27"), new Color("#1d5237"), new Color("#329660"), new Color("#7dffb3"), new Color("#a6ffcb"), 1),
		new("Abisso Astrale", new Color("#0c0618"), new Color("#1c0f36"), new Color("#261547"), new Color("#361e63"), new Color("#7244ad"), new Color("#cca3ff"), new Color("#dfc4ff"), 2),
		new("Picchi Glaciali", new Color("#061019"), new Color("#10273b"), new Color("#173652"), new Color("#214c70"), new Color("#428eb3"), new Color("#94e5ff"), new Color("#c7f2ff"), 3),
		new("Fornace Solare", new Color("#190a04"), new Color("#361609"), new Color("#4a1f0d"), new Color("#662b12"), new Color("#bd5e2c"), new Color("#ffb870"), new Color("#ffd4a3"), 4),
		new("Osservatorio Lunare", new Color("#0a0c12"), new Color("#171c29"), new Color("#202738"), new Color("#2d364d"), new Color("#737f9c"), new Color("#dae2ff"), new Color("#edf1ff"), 2),
		new("Settore Sintetico", new Color("#051214"), new Color("#0b282d"), new Color("#10383f"), new Color("#174d57"), new Color("#26919e"), new Color("#66f7ff"), new Color("#b3fbff"), 0),
		new("Rovine d'Ambra", new Color("#161005"), new Color("#2e220b"), new Color("#403010"), new Color("#594317"), new Color("#a8802c"), new Color("#ffe07d"), new Color("#fff0b8"), 1),
	};

	private const uint WorldLayer = 1u;
	private const uint PlayerSensorMask = 1u | 2u;
	private const float StandingClearanceHeight = 58f;
	private const float CrouchGateClearance = 36f;

	/// <summary>Player to place at the start of every level. Auto-resolved if omitted.</summary>
	[Export]
	public CharacterBody2D? Player { get; set; }

	/// <summary>Optional: receives fall/hazard damage and vitality bonuses.</summary>
	[Export]
	public VitalityComponent? Vitality { get; set; }

	[ExportGroup("Player Physics Sync")]
	[Export]
	public bool AutoSyncPlayerPhysics { get; set; } = true;

	[Export]
	public float PlayerMoveSpeed { get; set; } = 300f;

	[Export]
	public float PlayerJumpSpeed { get; set; } = 480f;

	[ExportGroup("Time Budget & Rewards")]
	[Export]
	public float TargetClearSeconds { get; set; } = 13f;

	[Export]
	public float TargetSecondsPerLevel { get; set; } = 0.6f;

	[Export]
	public float MaxExtraTargetSeconds { get; set; } = 7f;

	[Export]
	public float FallPenalty { get; set; } = 5f;

	[Export]
	public float OrbTimeBonus { get; set; } = 6f;

	[Export]
	public float ParTimeBonus { get; set; } = 5f;

	[Export]
	public float CleanClearBonus { get; set; } = 3f;

	[ExportGroup("Procedural Variety & Hazards")]
	[Export]
	public bool EnableMutators { get; set; } = true;

	[Export]
	public bool EnableCrouchGates { get; set; } = true;

	[Export]
	public bool EnablePulseLasers { get; set; } = true;

	[Export]
	public bool EnableBoostRings { get; set; } = true;

	[Export]
	public float LaserDamage { get; set; } = 4f;

	[ExportGroup("Camera Juice")]
	[Export]
	public float CameraLookAheadX { get; set; } = 72f;

	[Export]
	public float CameraLookAheadSmooth { get; set; } = 5.5f;

	[ExportGroup("Rules & Debug")]
	[Export]
	public bool RestartOnTimeUp { get; set; } = true;

	[Export]
	public bool ShowHud { get; set; } = true;

	[Export]
	public long DebugSeed { get; set; }

	[Export]
	public bool DebugHotkeys { get; set; } = true;

	private LevelPlan? _plan;
	private BiomeTheme _currentBiome;
	private LevelMutator _currentMutator;

	private Node2D? _container;
	private LevelGoal? _goal;
	private Camera2D? _camera;

	// Procedural parallax backdrop
	private Node2D? _backdropCanvas;
	private CpuParticles2D? _ambientParticles;
	private Vector2[] _farColumns = Array.Empty<Vector2>();
	private Vector2[] _midColumns = Array.Empty<Vector2>();

	// HUD & Overlays
	private Label? _hudTitleLabel;
	private Label? _hudStatsLabel;
	private Label? _mutatorBadgeLabel;
	private Label? _toastLabel;
	private Control? _bannerContainer;
	private Label? _bannerTitleLabel;
	private Label? _bannerSubLabel;
	private CanvasLayer? _gameOverLayer;
	private Label? _gameOverStatsLabel;
	private Button? _retryButton;

	// Level runtime state
	private readonly List<LaserHazard> _lasers = new();
	private readonly List<BoostRing> _boostRings = new();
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
	private float _bannerTimer;
	private float _laserHitCooldown;
	private PlatformKind? _lastToastKind;
	private float _lastKindToastCooldown;
	private bool _isGameOver;
	private float _gameOverGraceTimer;

	// Camera juice state
	private Vector2 _cameraLookOffset;
	private float _cameraShakeTimer;
	private float _cameraShakeDuration;
	private float _cameraShakeIntensity;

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

		if (_laserHitCooldown > 0f)
		{
			_laserHitCooldown -= dt;
		}

		if (_toastTimer > 0f)
		{
			_toastTimer -= dt;
			if (_toastTimer <= 0f && _toastLabel is not null)
			{
				_toastLabel.Visible = false;
			}
		}

		if (_bannerTimer > 0f && _bannerContainer is not null)
		{
			_bannerTimer -= dt;
			if (_bannerTimer <= 0f)
			{
				_bannerContainer.Visible = false;
			}
			else if (_bannerTimer < 0.45f)
			{
				_bannerContainer.Modulate = new Color(1f, 1f, 1f, Mathf.Clamp(_bannerTimer / 0.45f, 0f, 1f));
			}
		}

		UpdateLiveTimerHud();
		UpdateCameraJuice(dt);
		_backdropCanvas?.QueueRedraw();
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
		if (Player is null || _plan is null || _isGameOver)
		{
			return;
		}

		float dt = (float)delta;

		ApplyMutatorForces(dt);
		UpdateLasers(dt);
		UpdateBoostRings(dt);

		if (Player.IsOnFloor())
		{
			UpdateCheckpoint();
		}

		if (Player.GlobalPosition.Y + _bodyOffset.Y > _killGlobalY)
		{
			HandleFall();
		}
	}

	/// <summary>Generates and builds the next procedural level, replacing the current one.</summary>
	public void StartLevel()
	{
		_levelNumber++;
		ulong seed = NextSeed();
		var rng = new Xorshift64(seed ^ 0xA5A5A5A55A5A5A5AUL);

		_currentBiome = Biomes[rng.RangeInt(0, Biomes.Length)];
		_currentMutator = PickMutator(_levelNumber, ref rng);

		float moveSpeed = PlayerMoveSpeed;
		float jumpSpeed = PlayerJumpSpeed;
		if (_currentMutator.Kind == MutatorKind.Tailwind)
		{
			moveSpeed *= 1.12f;
		}
		else if (_currentMutator.Kind == MutatorKind.Headwind)
		{
			moveSpeed *= 0.90f;
		}

		var motion = new PlayerMotion(moveSpeed, jumpSpeed, _baseGravity);
		float target = TargetClearSeconds + Mathf.Min((_levelNumber - 1) * TargetSecondsPerLevel, MaxExtraTargetSeconds);
		_plan = LevelPlanner.Generate(seed, _levelNumber, motion, target);
		BuildLevel(_plan, ref rng);
	}

	// ---- Setup & Resolution ----------------------------------------------------------------------------------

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
			return;
		}

		if (AutoSyncPlayerPhysics && Player is CharacterBody2d customPlayer)
		{
			PlayerMoveSpeed = customPlayer.WalkSpeed;
			PlayerJumpSpeed = Mathf.Abs(customPlayer.JumpVelocity);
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

	private MutatorKind PickMutatorKind(int level, ref Xorshift64 rng)
	{
		if (!EnableMutators || level <= 1)
		{
			return MutatorKind.None;
		}

		// Level 2+ introduces mutators with increasing likelihood
		if (rng.NextFloat() < 0.25f)
		{
			return MutatorKind.None;
		}

		int maxPool = level >= 3 ? 5 : 4;
		return (MutatorKind)rng.RangeInt(1, maxPool + 1);
	}

	private LevelMutator PickMutator(int level, ref Xorshift64 rng)
	{
		return PickMutatorKind(level, ref rng) switch
		{
			MutatorKind.Tailwind => new LevelMutator(
				MutatorKind.Tailwind,
				"VENTO IN POPPA",
				"Corrente favorevole in salto (+spinta orizzontale)",
				new Color(0.35f, 0.95f, 1.0f)),
			MutatorKind.Headwind => new LevelMutator(
				MutatorKind.Headwind,
				"CONTROVENTO",
				"Resistenza in aria: usa scivolate e dash bassi",
				new Color(1.0f, 0.72f, 0.32f)),
			MutatorKind.ChronoSurge => new LevelMutator(
				MutatorKind.ChronoSurge,
				"SOVRACCARICO CHRONO",
				"+50% Orbi temporali nella mappa",
				new Color(1.0f, 0.90f, 0.28f)),
			MutatorKind.LowClearanceProtocol => new LevelMutator(
				MutatorKind.LowClearanceProtocol,
				"PROTOCOLLO SCIVOLATA",
				"Barriere basse extra: accovacciati per passare!",
				new Color(0.95f, 0.42f, 0.85f)),
			MutatorKind.HeavyGravity => new LevelMutator(
				MutatorKind.HeavyGravity,
				"GRAVITA' DENSA",
				"Caduta rapida e salti piu' compatti",
				new Color(0.82f, 0.55f, 1.0f)),
			_ => new LevelMutator(
				MutatorKind.None,
				string.Empty,
				string.Empty,
				Colors.White)
		};
	}

	private void CreateBackdropAndHud()
	{
		var backLayer = new CanvasLayer { Layer = -10 };
		_backdropCanvas = new Node2D();
		_backdropCanvas.Draw += DrawProceduralBackdrop;
		backLayer.AddChild(_backdropCanvas);

		_ambientParticles = new CpuParticles2D
		{
			Amount = 48,
			Lifetime = 6.5f,
			Preprocess = 3.0f,
			EmissionShape = CpuParticles2D.EmissionShapeEnum.Rectangle,
			EmissionRectExtents = new Vector2(720f, 420f),
			Direction = new Vector2(-0.35f, -1.0f),
			Spread = 28f,
			Gravity = new Vector2(0f, -4f),
			InitialVelocityMin = 10f,
			InitialVelocityMax = 28f,
			ScaleAmountMin = 1.5f,
			ScaleAmountMax = 3.5f
		};
		backLayer.AddChild(_ambientParticles);
		AddChild(backLayer);

		if (!ShowHud)
		{
			return;
		}

		var hudLayer = new CanvasLayer { Layer = 5 };

		var topPanel = new PanelContainer
		{
			Position = new Vector2(10f, 34f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		var panelStyle = new StyleBoxFlat
		{
			BgColor = new Color(0.05f, 0.05f, 0.08f, 0.62f),
			BorderColor = new Color(1f, 1f, 1f, 0.14f),
			BorderWidthLeft = 1,
			BorderWidthTop = 1,
			BorderWidthRight = 1,
			BorderWidthBottom = 1,
			CornerRadiusTopLeft = 4,
			CornerRadiusTopRight = 4,
			CornerRadiusBottomLeft = 4,
			CornerRadiusBottomRight = 4,
			ContentMarginLeft = 8,
			ContentMarginTop = 5,
			ContentMarginRight = 10,
			ContentMarginBottom = 5
		};
		topPanel.AddThemeStyleboxOverride("panel", panelStyle);
		hudLayer.AddChild(topPanel);

		var hudVBox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
		hudVBox.AddThemeConstantOverride("separation", 2);
		topPanel.AddChild(hudVBox);

		_hudTitleLabel = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
		_hudTitleLabel.AddThemeFontSizeOverride("font_size", 11);
		_hudTitleLabel.AddThemeColorOverride("font_color", Colors.White);
		hudVBox.AddChild(_hudTitleLabel);

		_hudStatsLabel = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
		_hudStatsLabel.AddThemeFontSizeOverride("font_size", 9);
		_hudStatsLabel.AddThemeColorOverride("font_color", new Color(0.82f, 0.85f, 0.92f));
		hudVBox.AddChild(_hudStatsLabel);

		_mutatorBadgeLabel = new Label
		{
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_mutatorBadgeLabel.AddThemeFontSizeOverride("font_size", 9);
		hudVBox.AddChild(_mutatorBadgeLabel);

		_toastLabel = new Label
		{
			Position = new Vector2(12f, 96f),
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_toastLabel.AddThemeFontSizeOverride("font_size", 11);
		_toastLabel.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.9f));
		_toastLabel.AddThemeConstantOverride("shadow_offset_x", 1);
		_toastLabel.AddThemeConstantOverride("shadow_offset_y", 1);
		hudLayer.AddChild(_toastLabel);

		// Centered Level Intro Banner
		var bannerCenter = new CenterContainer
		{
			AnchorRight = 1f,
			OffsetTop = 54f,
			OffsetBottom = 114f,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		hudLayer.AddChild(bannerCenter);

		_bannerContainer = new PanelContainer
		{
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		var bannerStyle = new StyleBoxFlat
		{
			BgColor = new Color(0.04f, 0.04f, 0.07f, 0.78f),
			BorderColor = new Color(1f, 1f, 1f, 0.25f),
			BorderWidthTop = 1,
			BorderWidthBottom = 1,
			ContentMarginLeft = 22,
			ContentMarginTop = 6,
			ContentMarginRight = 22,
			ContentMarginBottom = 6
		};
		_bannerContainer.AddThemeStyleboxOverride("panel", bannerStyle);
		bannerCenter.AddChild(_bannerContainer);

		var bannerVBox = new VBoxContainer
		{
			Alignment = BoxContainer.AlignmentMode.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_bannerContainer.AddChild(bannerVBox);

		_bannerTitleLabel = new Label
		{
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_bannerTitleLabel.AddThemeFontSizeOverride("font_size", 15);
		bannerVBox.AddChild(_bannerTitleLabel);

		_bannerSubLabel = new Label
		{
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_bannerSubLabel.AddThemeFontSizeOverride("font_size", 10);
		_bannerSubLabel.AddThemeColorOverride("font_color", new Color(0.85f, 0.88f, 0.95f));
		bannerVBox.AddChild(_bannerSubLabel);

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

	// ---- Level Construction ----------------------------------------------------------------------------------

	private void BuildLevel(LevelPlan plan, ref Xorshift64 rng)
	{
		ClearLevel();

		GenerateParallaxArchitecture(ref rng);
		ConfigureAmbientParticles();

		_container = new Node2D { Name = "Level" };
		AddChild(_container);

		_levelElapsed = 0f;
		_fallsThisLevel = 0;

		foreach (PlatformSpec spec in plan.Platforms)
		{
			var platform = new LevelPlatform();
			platform.Setup(spec, _currentBiome.Platform, Vitality, OnPlayerLandedSpecial);
			_container.AddChild(platform);
			AddTrackGuide(spec);
		}

		SpawnCrouchGates(plan, ref rng);
		SpawnPulseLasers(plan, ref rng);
		SpawnBoostRings(plan, ref rng);
		SpawnTimePickups(plan, ref rng);

		_goal = new LevelGoal();
		_goal.Setup(new Vector2(plan.GoalX, plan.GoalY - 30f), _currentBiome.Portal);
		_goal.Reached += OnGoalReached;
		_container.AddChild(_goal);

		BuildCheckpoints(plan);
		_killGlobalY = ToGlobal(new Vector2(0f, plan.KillY)).Y;

		float gravityScale = plan.GravityScale;
		if (_currentMutator.Kind == MutatorKind.HeavyGravity)
		{
			gravityScale = Mathf.Max(gravityScale, 1.18f);
		}

		ApplyGravity(gravityScale);

		if (Vitality is not null)
		{
			Vitality.IsDecayPaused = false;
		}

		_respawn = ToGlobal(new Vector2(plan.StartX, plan.StartY));
		PlacePlayer(_respawn);
		SetupCamera(plan);
		UpdateHud(plan);
		ShowLevelBanner(plan);

		GD.Print(
			$"[LevelGenerator] Livello {plan.LevelNumber} '{_currentBiome.Name}' ({plan.Name}) " +
			$"mutatore={_currentMutator.Kind} seed={plan.Seed:X} piattaforme={plan.Platforms.Count} " +
			$"crouchGates={_container.GetNodeOrNull("CrouchGates")?.GetChildCount() ?? 0} lasers={_lasers.Count} rings={_boostRings.Count}");
	}

	private void ClearLevel()
	{
		_lasers.Clear();
		_boostRings.Clear();
		_cameraShakeTimer = 0f;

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

	// ---- Procedural World Elements (Crouch Gates, Lasers, Boost Rings) ---------------------------------------

	private void SpawnCrouchGates(LevelPlan plan, ref Xorshift64 rng)
	{
		if (!EnableCrouchGates || _container is null)
		{
			return;
		}

		float spawnChance = _currentMutator.Kind == MutatorKind.LowClearanceProtocol ? 0.75f : 0.38f;
		var gatesRoot = new Node2D { Name = "CrouchGates" };
		_container.AddChild(gatesRoot);

		foreach (PlatformSpec p in plan.Platforms)
		{
			if (p.Kind != PlatformKind.Static || p.Width < 175f)
			{
				continue;
			}

			// Keep spawn and goal platforms unobstructed
			if (Mathf.Abs(p.X - plan.StartX) < 160f || Mathf.Abs(p.X - plan.GoalX) < 160f)
			{
				continue;
			}

			if (rng.NextFloat() > spawnChance)
			{
				continue;
			}

			float surfaceY = p.Y - PlatformSpec.Height * 0.5f;
			float gateHeight = 44f;
			float gateWidth = 22f;
			float gateBottomY = surfaceY - CrouchGateClearance;
			float gateCenterY = gateBottomY - gateHeight * 0.5f;

			var body = new StaticBody2D
			{
				Position = new Vector2(p.X, gateCenterY),
				CollisionLayer = WorldLayer,
				CollisionMask = 0
			};

			body.AddChild(new CollisionShape2D
			{
				Shape = new RectangleShape2D { Size = new Vector2(gateWidth, gateHeight) }
			});

			Color frameColor = _currentBiome.Platform.Lightened(0.18f);
			Color stripeColor = _currentBiome.Portal;
			body.Draw += () =>
			{
				var rect = new Rect2(-gateWidth * 0.5f, -gateHeight * 0.5f, gateWidth, gateHeight);
				body.DrawRect(rect, frameColor);
				body.DrawRect(new Rect2(-gateWidth * 0.5f, gateHeight * 0.5f - 4f, gateWidth, 4f), stripeColor);
				// Small downward chevron cue indicating "slide/crouch under"
				body.DrawLine(new Vector2(-5f, -4f), new Vector2(0f, 2f), Colors.White, 1.5f);
				body.DrawLine(new Vector2(0f, 2f), new Vector2(5f, -4f), Colors.White, 1.5f);
			};

			gatesRoot.AddChild(body);
			body.QueueRedraw();

			// Reward sliding through with a Chrono Orb right after the gate
			if (rng.NextFloat() < 0.70f)
			{
				float exitDir = plan.GoalX >= p.X ? 1f : -1f;
				float orbX = Mathf.Clamp(p.X + exitDir * (gateWidth + 24f), p.Swept.X + 16f, p.Swept.Right - 16f);
				var rewardOrb = new TimePickup();
				rewardOrb.Setup(new Vector2(orbX, surfaceY - 16f), OrbTimeBonus * 0.75f);
				rewardOrb.Collected += OnPickupCollected;
				_container.AddChild(rewardOrb);
			}
		}
	}

	private void SpawnPulseLasers(LevelPlan plan, ref Xorshift64 rng)
	{
		if (!EnablePulseLasers || _container is null || _levelNumber < 2)
		{
			return;
		}

		float chance = Mathf.Clamp(0.18f + (_levelNumber - 2) * 0.04f, 0.18f, 0.42f);
		foreach (PlatformSpec p in plan.Platforms)
		{
			if (p.Kind is not (PlatformKind.Static or PlatformKind.Ice or PlatformKind.Conveyor))
			{
				continue;
			}

			if (p.Width < 130f || Mathf.Abs(p.X - plan.StartX) < 180f || Mathf.Abs(p.X - plan.GoalX) < 180f)
			{
				continue;
			}

			if (rng.NextFloat() > chance)
			{
				continue;
			}

			float surfaceY = p.Y - PlatformSpec.Height * 0.5f;
			float beamHeight = StandingClearanceHeight + 28f;
			Vector2 bottom = new(p.X, surfaceY);
			Vector2 top = new(p.X, surfaceY - beamHeight);

			var area = new Area2D
			{
				Position = new Vector2(p.X, surfaceY - beamHeight * 0.5f),
				CollisionLayer = 0,
				CollisionMask = PlayerSensorMask,
				Monitorable = false
			};
			area.AddChild(new CollisionShape2D
			{
				Shape = new RectangleShape2D { Size = new Vector2(8f, beamHeight) }
			});

			var laser = new LaserHazard
			{
				Top = top,
				Bottom = bottom,
				Area = area,
				Visual = area,
				Phase = rng.Range(0f, 2.5f),
				CycleDuration = Mathf.Max(1.9f, 2.7f - _levelNumber * 0.05f),
				OffRatio = 0.48f,
				WarnRatio = 0.24f
			};

			area.Draw += () => DrawLaserHazard(laser);
			_container.AddChild(area);
			_lasers.Add(laser);
		}
	}

	private void SpawnBoostRings(LevelPlan plan, ref Xorshift64 rng)
	{
		if (!EnableBoostRings || _container is null)
		{
			return;
		}

		PlatformSpec? prevMain = null;
		foreach (PlatformSpec p in plan.Platforms)
		{
			if (!p.MainPath)
			{
				continue;
			}

			if (prevMain is PlatformSpec prev)
			{
				float gap = p.Swept.X - prev.Swept.Right;
				if (gap >= 145f && rng.NextFloat() < 0.65f)
				{
					Vector2 mid = new(
						(prev.Swept.Right + p.Swept.X) * 0.5f,
						Mathf.Min(prev.Y, p.Y) - 42f);

					var area = new Area2D
					{
						Position = mid,
						CollisionLayer = 0,
						CollisionMask = PlayerSensorMask,
						Monitorable = false
					};
					area.AddChild(new CollisionShape2D
					{
						Shape = new CircleShape2D { Radius = 18f }
					});

					var ring = new BoostRing
					{
						Position = mid,
						DirectionX = p.X >= prev.X ? 1f : -1f,
						Area = area,
						Visual = area,
						PulsePhase = rng.Range(0f, Mathf.Tau)
					};

					area.Draw += () => DrawBoostRing(ring);
					_container.AddChild(area);
					_boostRings.Add(ring);
				}
			}

			prevMain = p;
		}
	}

	private void SpawnTimePickups(LevelPlan plan, ref Xorshift64 rng)
	{
		if (_container is null)
		{
			return;
		}

		float bonusMultiplier = _currentMutator.Kind == MutatorKind.ChronoSurge ? 1.35f : 1.0f;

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

			float chance = p.MainPath ? 0.55f : 0.65f;
			if (_currentMutator.Kind == MutatorKind.ChronoSurge)
			{
				chance = Mathf.Min(0.92f, chance * bonusMultiplier);
			}

			if (rng.NextFloat() > chance)
			{
				continue;
			}

			var pickup = new TimePickup();
			pickup.Setup(new Vector2(p.X, p.Y - PlatformSpec.Height * 0.5f - 20f), OrbTimeBonus);
			pickup.Collected += OnPickupCollected;
			_container.AddChild(pickup);
		}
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
			DefaultColor = new Color(1f, 1f, 1f, 0.16f),
			ZIndex = -1
		});
	}

	private void BuildCheckpoints(LevelPlan plan)
	{
		var list = new List<Checkpoint>();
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

	// ---- Runtime Updates (Mutators, Hazards, Camera) ---------------------------------------------------------

	private void ApplyMutatorForces(float dt)
	{
		if (Player is null || Player.IsOnFloor())
		{
			return;
		}

		if (_currentMutator.Kind == MutatorKind.Tailwind)
		{
			Player.Velocity = new Vector2(Player.Velocity.X + 75f * dt, Player.Velocity.Y);
		}
		else if (_currentMutator.Kind == MutatorKind.Headwind)
		{
			Player.Velocity = new Vector2(Player.Velocity.X - 65f * dt, Player.Velocity.Y);
		}
	}

	private void UpdateLasers(float dt)
	{
		if (_lasers.Count == 0)
		{
			return;
		}

		for (int i = 0; i < _lasers.Count; i++)
		{
			LaserHazard laser = _lasers[i];
			laser.Phase = (laser.Phase + dt) % laser.CycleDuration;
			float norm = laser.Phase / laser.CycleDuration;

			if (norm < laser.OffRatio)
			{
				laser.State = 0;
				laser.StateProgress = norm / laser.OffRatio;
			}
			else if (norm < laser.OffRatio + laser.WarnRatio)
			{
				laser.State = 1;
				laser.StateProgress = (norm - laser.OffRatio) / laser.WarnRatio;
			}
			else
			{
				laser.State = 2;
				laser.StateProgress = (norm - laser.OffRatio - laser.WarnRatio) / (1f - laser.OffRatio - laser.WarnRatio);

				if (Player is not null && _laserHitCooldown <= 0f && laser.Area.GetOverlappingBodies().Contains(Player))
				{
					_laserHitCooldown = 0.75f;
					Vitality?.TakeDamage(LaserDamage, this);
					ShowToast($"LASER! -{LaserDamage:0}s", new Color(1f, 0.28f, 0.35f));
					TriggerCameraShake(6.5f, 0.22f);
					SpawnBurst(Player.GlobalPosition, new Color(1f, 0.3f, 0.4f), 14);
				}
			}

			laser.Visual.QueueRedraw();
		}
	}

	private void UpdateBoostRings(float dt)
	{
		if (_boostRings.Count == 0)
		{
			return;
		}

		for (int i = 0; i < _boostRings.Count; i++)
		{
			BoostRing ring = _boostRings[i];
			ring.PulsePhase += dt * 4.5f;
			if (ring.Cooldown > 0f)
			{
				ring.Cooldown = Mathf.Max(0f, ring.Cooldown - dt);
			}
			else if (Player is not null && ring.Area.GetOverlappingBodies().Contains(Player))
			{
				ring.Cooldown = 1.4f;
				Player.Velocity = new Vector2(ring.DirectionX * 440f, -410f);
				Vitality?.ModifyVitality(2.0f);
				ShowToast("ANELLO AERO! +2s", new Color(0.4f, 0.96f, 1.0f));
				TriggerCameraShake(4.0f, 0.14f);
				SpawnBurst(ToGlobal(ring.Position), new Color(0.4f, 0.96f, 1.0f), 16);
			}

			ring.Visual.QueueRedraw();
		}
	}

	private void DrawLaserHazard(LaserHazard laser)
	{
		float halfH = (laser.Bottom.Y - laser.Top.Y) * 0.5f;
		// Emitter caps
		laser.Visual.DrawRect(new Rect2(-6f, -halfH, 12f, 4f), new Color(0.25f, 0.25f, 0.32f));
		laser.Visual.DrawRect(new Rect2(-6f, halfH - 4f, 12f, 4f), new Color(0.25f, 0.25f, 0.32f));

		if (laser.State == 1)
		{
			float alpha = 0.25f + 0.45f * Mathf.Abs(Mathf.Sin(laser.StateProgress * Mathf.Pi * 4f));
			laser.Visual.DrawLine(new Vector2(0f, -halfH + 4f), new Vector2(0f, halfH - 4f), new Color(1f, 0.3f, 0.35f, alpha), 1.5f);
		}
		else if (laser.State == 2)
		{
			laser.Visual.DrawRect(new Rect2(-5f, -halfH + 4f, 10f, (halfH - 4f) * 2f), new Color(1f, 0.15f, 0.25f, 0.32f));
			laser.Visual.DrawLine(new Vector2(0f, -halfH + 4f), new Vector2(0f, halfH - 4f), new Color(1f, 0.85f, 0.9f), 3f);
		}
	}

	private void DrawBoostRing(BoostRing ring)
	{
		bool ready = ring.Cooldown <= 0f;
		float radius = 15f + (ready ? Mathf.Sin(ring.PulsePhase) * 2f : -3f);
		Color ringColor = ready
			? new Color(0.35f, 0.95f, 1.0f, 0.90f)
			: new Color(0.35f, 0.95f, 1.0f, 0.22f);

		ring.Visual.DrawArc(Vector2.Zero, radius, 0f, Mathf.Tau, 24, ringColor, 2.5f);
		if (ready)
		{
			float dir = ring.DirectionX;
			ring.Visual.DrawLine(new Vector2(-4f * dir, -4f), new Vector2(3f * dir, 0f), Colors.White, 2f);
			ring.Visual.DrawLine(new Vector2(3f * dir, 0f), new Vector2(-4f * dir, 4f), Colors.White, 2f);
		}
	}

	// ---- Procedural Backdrop & Particles ---------------------------------------------------------------------

	private void GenerateParallaxArchitecture(ref Xorshift64 rng)
	{
		const int count = 36;
		_farColumns = new Vector2[count];
		_midColumns = new Vector2[count];

		for (int i = 0; i < count; i++)
		{
			_farColumns[i] = new Vector2(rng.Range(36f, 110f), rng.Range(90f, 260f));
			_midColumns[i] = new Vector2(rng.Range(24f, 80f), rng.Range(60f, 190f));
		}
	}

	private void ConfigureAmbientParticles()
	{
		if (_ambientParticles is null)
		{
			return;
		}

		Vector2 viewSize = GetViewportRect().Size;
		_ambientParticles.Position = viewSize * 0.5f;
		_ambientParticles.EmissionRectExtents = viewSize * 0.55f;
		_ambientParticles.Color = new Color(_currentBiome.Particle, 0.45f);

		if (_currentMutator.Kind == MutatorKind.Tailwind)
		{
			_ambientParticles.Direction = new Vector2(1.0f, -0.15f);
			_ambientParticles.InitialVelocityMin = 65f;
			_ambientParticles.InitialVelocityMax = 120f;
		}
		else if (_currentMutator.Kind == MutatorKind.Headwind)
		{
			_ambientParticles.Direction = new Vector2(-1.0f, -0.15f);
			_ambientParticles.InitialVelocityMin = 65f;
			_ambientParticles.InitialVelocityMax = 120f;
		}
		else
		{
			_ambientParticles.Direction = new Vector2(-0.25f, -1.0f);
			_ambientParticles.InitialVelocityMin = 10f;
			_ambientParticles.InitialVelocityMax = 26f;
		}
	}

	private void DrawProceduralBackdrop()
	{
		if (_backdropCanvas is null)
		{
			return;
		}

		Vector2 size = GetViewportRect().Size;
		const int bands = 14;
		float bandH = size.Y / bands;
		for (int i = 0; i < bands; i++)
		{
			float t = i / (float)(bands - 1);
			Color c = _currentBiome.SkyTop.Lerp(_currentBiome.SkyBottom, t);
			_backdropCanvas.DrawRect(new Rect2(0f, i * bandH, size.X, bandH + 1f), c);
		}

		Vector2 camPos = _camera is not null && IsInstanceValid(_camera)
			? _camera.GetScreenCenterPosition()
			: Vector2.Zero;

		// Distant celestial / reactor core
		Vector2 orbCenter = new(size.X * 0.76f - camPos.X * 0.03f, size.Y * 0.24f);
		_backdropCanvas.DrawCircle(orbCenter, 46f, new Color(_currentBiome.Portal, 0.09f));
		_backdropCanvas.DrawArc(orbCenter, 62f, 0f, Mathf.Tau, 40, new Color(_currentBiome.Portal, 0.14f), 1.5f);

		DrawParallaxLayer(_farColumns, camPos.X * 0.12f, size, _currentBiome.FarSilhouette, 130f);
		DrawParallaxLayer(_midColumns, camPos.X * 0.28f, size, _currentBiome.MidSilhouette, 95f);
	}

	private void DrawParallaxLayer(Vector2[] columns, float scrollX, Vector2 viewSize, Color color, float step)
	{
		if (_backdropCanvas is null || columns.Length == 0)
		{
			return;
		}

		float totalSpan = columns.Length * step;
		float wrappedScroll = Mathf.PosMod(scrollX, totalSpan);
		int visibleCount = Mathf.CeilToInt(viewSize.X / step) + 3;

		for (int i = -1; i < visibleCount; i++)
		{
			float worldSlot = Mathf.Floor(scrollX / step) + i;
			int idx = (int)Mathf.PosMod(worldSlot, columns.Length);
			Vector2 dim = columns[idx];
			float drawX = i * step - Mathf.PosMod(wrappedScroll, step);

			if (_currentBiome.ArchitectureStyle == 2)
			{
				// Floating astral monoliths
				float floatY = viewSize.Y * 0.45f + ((idx * 37) % 120) - 60f;
				_backdropCanvas.DrawRect(new Rect2(drawX, floatY, dim.X * 0.7f, dim.Y * 0.65f), color);
			}
			else
			{
				// Grounded silhouettes / spires
				_backdropCanvas.DrawRect(new Rect2(drawX, viewSize.Y - dim.Y, dim.X, dim.Y), color);
				if (_currentBiome.ArchitectureStyle == 0 && (idx & 1) == 0)
				{
					_backdropCanvas.DrawRect(
						new Rect2(drawX + dim.X * 0.25f, viewSize.Y - dim.Y + 12f, 4f, 14f),
						new Color(_currentBiome.Portal, 0.22f));
				}
			}
		}
	}

	private void SpawnBurst(Vector2 globalPos, Color color, int amount)
	{
		if (_container is null)
		{
			return;
		}

		var burst = new CpuParticles2D
		{
			GlobalPosition = globalPos,
			Amount = amount,
			Lifetime = 0.45f,
			OneShot = true,
			Explosiveness = 0.95f,
			Spread = 180f,
			Gravity = new Vector2(0f, 240f),
			InitialVelocityMin = 45f,
			InitialVelocityMax = 135f,
			ScaleAmountMin = 2f,
			ScaleAmountMax = 4f,
			Color = color,
			Emitting = true
		};

		_container.AddChild(burst);
		SceneTreeTimer timer = GetTree().CreateTimer(0.65);
		timer.Timeout += () =>
		{
			if (IsInstanceValid(burst))
			{
				burst.QueueFree();
			}
		};
	}

	// ---- Player, Camera, Gravity -----------------------------------------------------------------------------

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
					PositionSmoothingSpeed = 8.5f,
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
		_cameraLookOffset = Vector2.Zero;
		_camera.ResetSmoothing();
	}

	private void UpdateCameraJuice(float dt)
	{
		if (_camera is null || !IsInstanceValid(_camera) || Player is null)
		{
			return;
		}

		float targetLookX = Mathf.Abs(Player.Velocity.X) > 25f
			? Mathf.Sign(Player.Velocity.X) * CameraLookAheadX
			: 0f;
		float targetLookY = Player.Velocity.Y > 280f ? 32f : 0f;

		_cameraLookOffset = _cameraLookOffset.Lerp(
			new Vector2(targetLookX, targetLookY),
			Mathf.Clamp(dt * CameraLookAheadSmooth, 0f, 1f));

		Vector2 shakeOffset = Vector2.Zero;
		if (_cameraShakeTimer > 0f)
		{
			_cameraShakeTimer = Mathf.Max(0f, _cameraShakeTimer - dt);
			float ratio = _cameraShakeDuration > 0f ? (_cameraShakeTimer / _cameraShakeDuration) : 0f;
			float mag = _cameraShakeIntensity * ratio;
			shakeOffset = new Vector2(
				(float)GD.RandRange(-mag, mag),
				(float)GD.RandRange(-mag, mag));
		}

		_camera.Offset = _cameraLookOffset + shakeOffset;
	}

	private void TriggerCameraShake(float intensity, float duration)
	{
		_cameraShakeIntensity = Mathf.Max(_cameraShakeIntensity, intensity);
		_cameraShakeDuration = duration;
		_cameraShakeTimer = duration;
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

	// ---- Gameplay Hooks & HUD --------------------------------------------------------------------------------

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
				if (!_respawn.IsEqualApprox(c.Respawn))
				{
					_respawn = c.Respawn;
					SpawnBurst(c.Respawn + new Vector2(0f, -6f), _currentBiome.Portal, 8);
				}

				return;
			}
		}
	}

	private void HandleFall()
	{
		_fallsThisLevel++;
		Vitality?.TakeDamage(FallPenalty, this);
		ShowToast($"Caduta! -{FallPenalty:0}s", new Color(1f, 0.35f, 0.35f));
		TriggerCameraShake(7.5f, 0.25f);
		PlacePlayer(_respawn);
		_camera?.ResetSmoothing();
	}

	private void HandleTimeUp()
	{
		if (!RestartOnTimeUp || _isGameOver)
		{
			return;
		}

		CallDeferred(MethodName.ShowGameOver);
	}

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

		if (_goal is not null && IsInstanceValid(_goal))
		{
			SpawnBurst(_goal.GlobalPosition, _currentBiome.Portal, 24);
		}

		TriggerCameraShake(4.5f, 0.18f);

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

		CallDeferred(MethodName.StartLevel);
	}

	private void OnPickupCollected(float amount)
	{
		_orbsCollectedThisRun++;
		Vitality?.ModifyVitality(amount);
		ShowToast($"+{amount:0}s ORB!", new Color(1f, 0.88f, 0.25f));
		if (Player is not null)
		{
			SpawnBurst(Player.GlobalPosition, new Color(1f, 0.88f, 0.25f), 12);
		}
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

	private void ShowLevelBanner(LevelPlan plan)
	{
		if (_bannerContainer is null || _bannerTitleLabel is null || _bannerSubLabel is null)
		{
			return;
		}

		_bannerTitleLabel.Text = $"LIVELLO {plan.LevelNumber}  —  {_currentBiome.Name.ToUpperInvariant()}";
		_bannerTitleLabel.AddThemeColorOverride("font_color", _currentBiome.Portal);

		_bannerSubLabel.Text = _currentMutator.Kind != MutatorKind.None
			? $"[{_currentMutator.Title}] {_currentMutator.Description}"
			: $"{plan.Name}  •  Tempo Par: {plan.EstimatedClearSeconds:0}s";

		_bannerContainer.Modulate = Colors.White;
		_bannerContainer.Visible = true;
		_bannerTimer = 2.4f;
	}

	private void UpdateHud(LevelPlan plan)
	{
		if (_hudTitleLabel is not null)
		{
			_hudTitleLabel.Text = $"Lv.{plan.LevelNumber}  •  {_currentBiome.Name}";
			_hudTitleLabel.AddThemeColorOverride("font_color", _currentBiome.Portal);
		}

		if (_mutatorBadgeLabel is not null)
		{
			if (_currentMutator.Kind != MutatorKind.None)
			{
				_mutatorBadgeLabel.Text = $"⚡ {_currentMutator.Title}";
				_mutatorBadgeLabel.AddThemeColorOverride("font_color", _currentMutator.Accent);
				_mutatorBadgeLabel.Visible = true;
			}
			else
			{
				_mutatorBadgeLabel.Visible = false;
			}
		}

		UpdateLiveTimerHud();
	}

	private void UpdateLiveTimerHud()
	{
		if (_hudStatsLabel is null || _plan is null)
		{
			return;
		}

		bool underPar = _levelElapsed <= _plan.EstimatedClearSeconds;
		_hudStatsLabel.AddThemeColorOverride(
			"font_color",
			underPar ? new Color(0.68f, 0.96f, 0.78f) : new Color(0.95f, 0.76f, 0.58f));

		_hudStatsLabel.Text =
			$"Tempo {_levelElapsed:0.0}s / {_plan.EstimatedClearSeconds:0}s  |  Seed {_plan.Seed:X}";
	}
}
