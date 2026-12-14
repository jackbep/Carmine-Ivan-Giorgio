using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Components;
using Godot;

namespace CarmineGame.Levels;

/// <summary>
/// Generatore procedurale di livelli a 5 modalita':
/// 1) Percorso Doppio (SX -> DX) con bivi alti/bassi e checkpoint.
/// 2) Percorso Inverso (DX -> SX) con vento contrario.
/// 3) Death Run (senza checkpoint, caduta = morte istantanea).
/// 4) Torre Verticale (scalata stile Doodle Jump con wrap laterale e molle).
/// 5) Laser Chase (inseguimento con muro laser letale alle spalle).
/// </summary>
public partial class LevelGenerator : Node2D
{
	public enum StageMode
	{
		StandardMultiPath,
		ReverseRun,
		DeathRun,
		VerticalTower,
		LaserChase
	}

	private readonly record struct MinimalPalette(
		string Name,
		Color Background,
		Color GridLine,
		Color PlatformFill,
		Color PlatformBorder,
		Color Accent,
		Color Hazard,
		string BackgroundDir);

	private readonly record struct PortalSpec(
		StageMode Mode,
		string Title,
		string Subtitle,
		Color Color,
		Vector2 LocalSurfacePos);

	private struct Xorshift64
	{
		private ulong _state;

		public Xorshift64(ulong seed)
		{
			_state = seed != 0 ? seed : 0x9E3779B97F4A7C15UL;
		}

		public ulong NextU64()
		{
			ulong x = _state;
			x ^= x << 13;
			x ^= x >> 7;
			x ^= x << 17;
			return _state = x;
		}

		public float NextFloat() => (NextU64() >> 40) * (1f / (1 << 24));
		public float Range(float min, float max) => min + (max - min) * NextFloat();
		public int RangeInt(int minInclusive, int maxExclusive)
			=> minInclusive + (int)(NextU64() % (ulong)(maxExclusive - minInclusive));
	}

	private struct Checkpoint
	{
		public float Left;
		public float Right;
		public float Top;
		public Vector2 Respawn;
	}

	private sealed class MovingPlatformData
	{
		public AnimatableBody2D Body = null!;
		public Vector2 Origin;
		public Vector2 Offset;
		public float Omega;
		public float Phase;
	}

	private sealed class BlinkPlatformData
	{
		public StaticBody2D Body = null!;
		public CollisionShape2D Shape = null!;
		public float Cycle;
		public float OnRatio;
		public float Phase;
		public bool Solid = true;
		public bool Warning;
	}

	private sealed class CrumblePlatformData
	{
		public StaticBody2D Body = null!;
		public CollisionShape2D Shape = null!;
		public Area2D Sensor = null!;
		public Vector2 Origin;
		public int State; // 0 = integra, 1 = trema, 2 = crollata
		public float Timer;
		public bool PlayerInside;
	}

	private sealed class SpringPadData
	{
		public Area2D Area = null!;
		public float BounceSpeed;
		public float Compress;
		public float Cooldown;
		public bool PlayerInside;
	}

	private sealed class SurfacePlatformData
	{
		public Area2D Sensor = null!;
		public int SurfaceType; // 1 = ghiaccio, 2 = boost velocita', 3 = fango/lento
		public bool PlayerInside;
	}

	private sealed class CrouchGateData
	{
		public StaticBody2D Body = null!;
		public Area2D Sensor = null!;
		public Vector2 EffectLocalPos;
		public bool BonusClaimed;
	}

	private sealed class LaserHazard
	{
		public Area2D Area = null!;
		public float HalfHeight;
		public float Phase;
		public float CycleDuration;
		public float OffRatio;
		public float WarnRatio;
		public int State; // 0 = spento, 1 = preavviso, 2 = attivo
		public float StateProgress;
		public bool PlayerInside;
	}

	private sealed class TrackSawHazard
	{
		public Area2D Area = null!;
		public Vector2 Origin;
		public float HalfSpanX;
		public float Radius;
		public float Omega;
		public float Phase;
		public float SpinAngle;
		public bool PlayerInside;
	}

	private sealed class SpikeHazard
	{
		public Area2D Area = null!;
		public float Width;
		public float Phase;
		public float CycleDuration;
		public int State; // 0 = retratte, 1 = preavviso, 2 = fuoriuscite
		public float StateProgress;
		public bool PlayerInside;
	}

	private sealed class BoostRing
	{
		public Area2D Area = null!;
		public Vector2 LaunchVelocity;
		public float Cooldown;
		public float PulsePhase;
		public bool PlayerInside;
	}

	private sealed class PlatformSkin
	{
		public Texture2D? Body;
		public Texture2D? CapLeft;
		public Texture2D? CapRight;
		public Texture2D? Plank;
	}

	private readonly record struct TowerSlot(float Left, float Right, float Y);

	private static readonly MinimalPalette[] Palettes =
	{
		new("OBSIDIAN // CYAN", new Color("#090b0f"), new Color(1f, 1f, 1f, 0.032f), new Color("#141923"), new Color("#263042"), new Color("#38f2ff"), new Color("#ff3b5c"), "01_obsidian_cyan"),
		new("GRAPHITE // MINT", new Color("#0a0d0c"), new Color(1f, 1f, 1f, 0.032f), new Color("#131b18"), new Color("#23332d"), new Color("#4ef29b"), new Color("#ff4757"), "02_graphite_mint"),
		new("VOID // AMBER", new Color("#0d0b09"), new Color(1f, 1f, 1f, 0.032f), new Color("#1c1813"), new Color("#332b22"), new Color("#ffbe3b"), new Color("#ff3855"), "03_void_amber"),
		new("MONOLITH // VIOLET", new Color("#0c0a0f"), new Color(1f, 1f, 1f, 0.032f), new Color("#181421"), new Color("#2d253d"), new Color("#b88cff"), new Color("#ff3b5c"), "04_monolith_violet"),
	};

	private static readonly StageMode[] HubExitModes =
	{
		StageMode.StandardMultiPath,
		StageMode.ReverseRun,
		StageMode.DeathRun,
		StageMode.VerticalTower,
		StageMode.LaserChase
	};

	private static readonly StageMode[] TowerExitModes =
	{
		StageMode.StandardMultiPath,
		StageMode.ReverseRun,
		StageMode.DeathRun,
		StageMode.LaserChase
	};

	private static readonly Color PortalColorForward = new("#38f2ff");
	private static readonly Color PortalColorReverse = new("#b88cff");
	private static readonly Color PortalColorDeathRun = new("#ff3b5c");
	private static readonly Color PortalColorTower = new("#ffbe3b");
	private static readonly Color PortalColorChase = new("#ff8c38");
	private static readonly Color CrouchNeonActive = new("#4ef29b");
	private static readonly Color CrouchNeonSpent = new(0.32f, 0.36f, 0.44f, 0.55f);
	private static readonly Color WarningAmber = new("#ffbe3b");
	private static readonly Color CrumbleGhostColor = new(1f, 1f, 1f, 0.12f);
	private static readonly Color BlinkGhostColor = new(1f, 1f, 1f, 0.14f);
	private static readonly Color BlinkWarnColor = new(1f, 0.88f, 0.55f, 0.45f);
	private static readonly NodePath VitalityChildPath = new("VitalityComponent");
	private static readonly StringName SetupPatrolMethod = new("SetupPatrolBounds");

	private const uint WorldLayer = 1u;
	private const uint PlayerSensorMask = 1u | 2u;
	private const float PlatformThickness = 14f;
	private const float OneWayThickness = 7f;
	private const float CrouchGateClearance = 36f;
	private const int UnconstrainedCameraLimit = 10_000_000;
	private const string BackgroundRoot = "res://resources/sprites/backgrounds";
	private const string PlatformTextureRoot = "res://resources/sprites/platforms";

	private const float PlatformCapWidth = 10f;
	private const float PlatformAccentHeight = 2f;
	private const int PortalChoiceCount = 2;

	private const float TowerClearX = 44f;
	private const float TowerClearY = 64f;
	private const float TowerWallMargin = 18f;

	// --- Parametri configurabili dall'Inspector di Godot ---

	[ExportGroup("Riferimenti")]
	[Export] public CharacterBody2D? Player { get; set; }
	[Export] public VitalityComponent? Vitality { get; set; }
	[Export] public PackedScene? EnemyScene { get; set; }

	[ExportGroup("Spaziatura Piattaforme (Horizontal)")]
	[Export] public float MinHorizontalGap = 125f;
	[Export] public float MaxHorizontalGap = 245f;
	[Export] public float MaxStepUpHeight = 102f;
	[Export] public float MaxStepDownHeight = 150f;
	[Export(PropertyHint.Range, "0.0,1.0,0.05")] public float BranchRouteChance = 0.75f;
	[Export] public int StageSegments = 9;

	[ExportGroup("Torre Verticale (Doodle Jump)")]
	[Export] public float TowerWidth = 1450f;
	[Export] public float TowerHeight = 2600f;
	[Export] public float TowerMinGapY = 78f;
	[Export] public float TowerMaxGapY = 122f;
	[Export] public float TowerSpringJumpSpeed = 760f;

	[ExportGroup("Regole e Ricompense")]
	[Export] public float ExtraTimeDrainPerSecond = 2.8f;
	[Export] public float FallPenalty = 5f;
	[Export] public float OrbTimeBonus = 6f;
	[Export] public float CrouchGateBonus = 3f;
	[Export] public float ClearBonus = 5f;
	[Export] public float DeathRunClearBonus = 12f;
	[Export] public float HazardDamage = 5f;
	[Export] public bool RestartOnTimeUp = true;
	[Export] public bool ShowHud = true;

	[ExportGroup("Sfondo Parallax")]
	[Export(PropertyHint.Range, "0.0,1.0,0.01")] public float SkyScroll = 0.05f;
	[Export(PropertyHint.Range, "0.0,1.0,0.01")] public float FarScroll = 0.3f;
	[Export(PropertyHint.Range, "0.0,1.0,0.01")] public float NearScroll = 0.6f;
	[Export(PropertyHint.Range, "0.0,1.0,0.01")] public float TowerSkyScroll = 0.15f;

	[ExportGroup("Camera & Debug")]
	[Export] public float CameraLookAheadX = 36f;
	[Export] public long DebugSeed;
	[Export] public bool DebugHotkeys = true;

	// --- Stato interno del generatore ---

	private StageMode _currentMode = StageMode.StandardMultiPath;
	private StageMode _nextRequestedMode = StageMode.StandardMultiPath;
	private MinimalPalette _palette;

	private Node2D? _container;
	private Node2D? _backdropCanvas;
	private Texture2D? _bgSky;
	private Texture2D? _bgFar;
	private Texture2D? _bgNear;
	private Camera2D? _camera;

	private Label? _hudModeLabel;
	private Label? _hudTimerLabel;
	private Label? _hudRuleLabel;
	private Label? _toastLabel;
	private Label? _bannerTitleLabel;
	private Label? _bannerSubLabel;
	private CanvasLayer? _gameOverLayer;
	private Label? _gameOverStatsLabel;
	private Button? _retryButton;

	private readonly List<(LevelGoal Goal, Action Handler)> _portalBindings = new();
	private readonly List<(TimePickup Pickup, Action<float> Handler)> _pickupBindings = new();
	private readonly List<(Area2D Area, Area2D.BodyEnteredEventHandler Enter, Area2D.BodyExitedEventHandler? Exit)> _sensorBindings = new();

	private readonly List<MovingPlatformData> _movingPlatforms = new();
	private readonly List<BlinkPlatformData> _blinkPlatforms = new();
	private readonly List<CrumblePlatformData> _crumblePlatforms = new();
	private readonly List<SpringPadData> _springPads = new();
	private readonly List<SurfacePlatformData> _surfacePlatforms = new();
	private readonly List<LaserHazard> _lasers = new();
	private readonly List<TrackSawHazard> _saws = new();
	private readonly List<SpikeHazard> _spikes = new();
	private readonly List<BoostRing> _boostRings = new();
	private readonly Vector2[] _spikeTriangleBuffer = new Vector2[3];
	private Checkpoint[] _checkpoints = Array.Empty<Checkpoint>();

	private PlatformSkin _skin = new();
	private readonly List<TowerSlot> _towerSlots = new();

	private Vector2 _respawn;
	private Vector2 _bodyOffset;
	private float _halfHeight = 29f;
	private float _killGlobalY;
	private float _towerLeftGlobalX;
	private float _towerRightGlobalX;
	private float _towerHighestGlobalY;
	private Line2D? _towerAbyssLine;

	private int _levelNumber;
	private ulong _currentSeed;
	private float _levelElapsed;
	private int _lastDisplayedTenths = -1;
	private int _orbsCollectedThisRun;
	private float _toastTimer;
	private float _bannerTimer;
	private float _hazardCooldown;
	private bool _isGameOver;
	private float _gameOverGraceTimer;
	private bool _transitioningLevel;
	private bool _inGoalSafeZone;

	private Vector2 _cameraLookOffset;
	private Vector2 _lastBackdropCamPos = new(float.NaN, float.NaN);
	private float _cameraShakeTimer;
	private float _cameraShakeDuration;
	private float _cameraShakeIntensity;

	public int LevelNumber => _levelNumber;
	public StageMode CurrentMode => _currentMode;

	// --- Ciclo di vita del nodo ---

	public override void _Ready()
	{
		ResolveSiblings();
		ResolvePlayerShape();
		CreateMinimalBackdropAndHud();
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

		ClearLevel();

		if (_backdropCanvas is not null && IsInstanceValid(_backdropCanvas))
		{
			_backdropCanvas.Draw -= DrawMinimalBackdrop;
		}

		if (_retryButton is not null && IsInstanceValid(_retryButton))
		{
			_retryButton.Pressed -= OnRetryPressed;
		}

		if (_isGameOver && IsInsideTree())
		{
			GetTree().Paused = false;
		}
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

		if (!_inGoalSafeZone)
		{
			_levelElapsed += dt;
			if (!_transitioningLevel && ExtraTimeDrainPerSecond > 0f && Vitality is not null && IsInstanceValid(Vitality) && !Vitality.IsDecayPaused)
			{
				Vitality.ModifyVitality(-ExtraTimeDrainPerSecond * dt);
			}
		}

		if (_hazardCooldown > 0f)
		{
			_hazardCooldown -= dt;
		}

		if (_toastTimer > 0f)
		{
			_toastTimer -= dt;
			if (_toastTimer <= 0f && _toastLabel is not null && IsInstanceValid(_toastLabel))
			{
				_toastLabel.Visible = false;
			}
		}

		if (_bannerTimer > 0f && _bannerTitleLabel is not null && _bannerSubLabel is not null)
		{
			_bannerTimer -= dt;
			float alpha = _bannerTimer < 0.5f ? Mathf.Clamp(_bannerTimer / 0.5f, 0f, 1f) : 1f;
			Color fade = new(1f, 1f, 1f, alpha);
			_bannerTitleLabel.Modulate = fade;
			_bannerSubLabel.Modulate = fade;
			if (_bannerTimer <= 0f)
			{
				_bannerTitleLabel.Visible = false;
				_bannerSubLabel.Visible = false;
			}
		}

		UpdateTimerHudIfChanged();
		UpdateCameraJuice(dt);
		RefreshBackdropIfCameraMoved();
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

		if (DebugHotkeys && @event is InputEventKey { Pressed: true, Echo: false } dbg)
		{
			switch (dbg.PhysicalKeycode)
			{
				case Key.F8:
					_nextRequestedMode = StageMode.LaserChase;
					CallDeferred(MethodName.StartLevel);
					break;
				case Key.F9:
					_nextRequestedMode = StageMode.StandardMultiPath;
					CallDeferred(MethodName.StartLevel);
					break;
				case Key.F10:
					_nextRequestedMode = StageMode.DeathRun;
					CallDeferred(MethodName.StartLevel);
					break;
				case Key.F11:
					_nextRequestedMode = StageMode.VerticalTower;
					CallDeferred(MethodName.StartLevel);
					break;
				case Key.F12:
					_nextRequestedMode = StageMode.ReverseRun;
					CallDeferred(MethodName.StartLevel);
					break;
			}
		}
	}

	public override void _PhysicsProcess(double delta)
	{
		if (Player is null || !IsInstanceValid(Player) || _isGameOver || _transitioningLevel)
		{
			return;
		}

		float dt = (float)delta;

		UpdateMovingPlatforms(dt);
		UpdateBlinkPlatforms(dt);
		UpdateCrumblePlatforms(dt);
		UpdateSpringPads(dt);
		UpdateSurfaces();
		UpdateLasers(dt);
		UpdateTrackSaws(dt);
		UpdateSpikes(dt);
		UpdateBoostRings(dt);
		UpdateExtraHazards(dt);

		if (_currentMode == StageMode.VerticalTower)
		{
			HandleTowerWrapAndAbyss();
		}
		else if (_currentMode is StageMode.StandardMultiPath or StageMode.ReverseRun && Player.IsOnFloor())
		{
			UpdateCheckpoint();
		}

		if (Player.GlobalPosition.Y + _bodyOffset.Y > _killGlobalY)
		{
			HandleVoidFall();
		}
	}

	public void StartLevel()
	{
		_transitioningLevel = false;
		_levelNumber++;
		_currentMode = _nextRequestedMode;
		_currentSeed = NextSeed();

		var rng = new Xorshift64(_currentSeed ^ 0xD1B54A32D192ED03UL);
		_palette = _currentMode switch
		{
			StageMode.DeathRun or StageMode.LaserChase => new MinimalPalette(
				"CRIMSON // DEATH RUN",
				new Color("#0f080a"),
				new Color(1f, 0.25f, 0.35f, 0.04f),
				new Color("#1c0f13"),
				new Color("#3d1c25"),
				_currentMode == StageMode.LaserChase ? PortalColorChase : PortalColorDeathRun,
				PortalColorDeathRun,
				"05_crimson_deathrun"),
			StageMode.ReverseRun => new MinimalPalette(
				"INVERSE // VIOLET",
				new Color("#0c0a0f"),
				new Color(0.72f, 0.55f, 1f, 0.036f),
				new Color("#181421"),
				new Color("#2d253d"),
				PortalColorReverse,
				new Color("#ff3b5c"),
				"06_inverse_violet"),
			_ => Palettes[rng.RangeInt(0, Palettes.Length)]
		};

		_activeTwist = ResolveBiomeTwist();
		LoadBackdropTextures();
		LoadPlatformSkin();
		ClearLevel();

		_container = new Node2D { Name = "StageRoot" };
		AddChild(_container);

		_levelElapsed = 0f;
		_lastDisplayedTenths = -1;
		_lastBackdropCamPos = new Vector2(float.NaN, float.NaN);

		if (Vitality is not null && IsInstanceValid(Vitality))
		{
			Vitality.IsDecayPaused = false;
		}

		if (_currentMode == StageMode.VerticalTower)
		{
			BuildVerticalTowerStage(ref rng);
		}
		else
		{
			bool isReverse = _currentMode == StageMode.ReverseRun;
			bool isDeathRun = _currentMode is StageMode.DeathRun or StageMode.LaserChase;
			BuildHorizontalMultiPathStage(ref rng, isDeathRun, isReverse);
		}

		ApplyBiomePhysicsToPlayer();
		SetupExtraHazards(ref rng);
		ShowStageBanner();
		UpdateStaticHudLabels();
		UpdateTimerHudIfChanged();
		_backdropCanvas?.QueueRedraw();
	}

	private void StartLevelWithMode(StageMode mode)
	{
		if (_transitioningLevel || _isGameOver)
		{
			return;
		}

		_transitioningLevel = true;
		_nextRequestedMode = mode;
		EventBus.Instance?.EmitRoomCleared();

		float bonus = _currentMode switch
		{
			StageMode.LaserChase => DeathRunClearBonus + 2f,
			StageMode.DeathRun => DeathRunClearBonus,
			_ => ClearBonus
		};

		if (Vitality is not null && IsInstanceValid(Vitality))
		{
			Vitality.ModifyVitality(bonus);
			ShowToast($"+{bonus:0}s COMPLETATO!", _palette.Accent);
		}

		TriggerCameraShake(4.0f, 0.16f);
		CallDeferred(MethodName.StartLevel);
	}

	// ---- Costruzione Livelli Orizzontali (Standard, ReverseRun, DeathRun, LaserChase) -------------------------

	private void BuildHorizontalMultiPathStage(ref Xorshift64 rng, bool isDeathRun, bool isReverse)
	{
		var checkpoints = new List<Checkpoint>();
		float dir = isReverse ? -1f : 1f;

		const float startX = 0f;
		const float startY = 0f;
		const float startPlatformWidth = 460f;
		CreateStaticPlatform(startX, startY, startPlatformWidth, _palette.Accent, false);
		_respawn = ToGlobal(new Vector2(startX, startY - PlatformThickness * 0.5f));
		PlacePlayer(_respawn, dir);

		float cursorX = startX + dir * (startPlatformWidth * 0.5f);
		float mainY = startY;
		float minY = startY - 260f;
		float maxY = startY + 220f;

		int segments = isDeathRun ? StageSegments + 2 : StageSegments;
		float gapScale = isDeathRun ? 1.15f : 1.0f;

		for (int i = 0; i < segments; i++)
		{
			bool allowBranch = !isDeathRun && i >= 1 && i <= segments - 2 && rng.NextFloat() < BranchRouteChance;

			if (allowBranch)
			{
				int branchSteps = rng.RangeInt(2, 4);
				float upperX = cursorX;
				float lowerX = cursorX;
				float upperY = mainY - rng.Range(95f, 125f);
				float lowerY = mainY + rng.Range(75f, 110f);

				for (int s = 0; s < branchSteps; s++)
				{
					float gap = rng.Range(MinHorizontalGap * 1.15f, MaxHorizontalGap * 1.25f);
					float width = rng.Range(360f, 560f);
					upperY = Mathf.Clamp(upperY + rng.Range(-70f, 65f), minY - 140f, mainY - 45f);
					float platX = upperX + dir * (gap + width * 0.5f);

					if (gap > 215f)
					{
						SpawnBoostRing(new Vector2(upperX + dir * (gap * 0.5f), upperY - 36f), new Vector2(dir * 460f, -380f));
					}

					if (s == 1 && rng.NextFloat() < 0.40f)
					{
						CreateMovingPlatform(platX, upperY, width * 0.65f, new Vector2(55f, 0f), 2.4f, rng.Range(0f, Mathf.Tau));
					}
					else if (rng.NextFloat() < 0.25f)
					{
						CreateBlinkPlatform(platX, upperY, width * 0.65f, 2.2f, rng.Range(0f, 2f));
					}
					else
					{
						CreateStaticPlatform(platX, upperY, width, _palette.Accent, false);
						PopulatePlatformObstacles(platX, upperY, width, isDeathRun, false, dir, ref rng);
					}

					upperX = platX + dir * (width * 0.5f);
				}

				for (int s = 0; s < branchSteps; s++)
				{
					float gap = rng.Range(MinHorizontalGap, MaxHorizontalGap);
					float width = rng.Range(560f, 860f);
					lowerY = Mathf.Clamp(lowerY + rng.Range(-55f, 75f), mainY + 40f, maxY + 140f);
					float platX = lowerX + dir * (gap + width * 0.5f);

					int specialSurface = rng.NextFloat() < 0.32f ? rng.RangeInt(1, 4) : 0;
					Color topCol = specialSurface switch
					{
						1 => new Color("#7ce8ff"),
						2 => new Color("#4ef29b"),
						3 => new Color("#b86bff"),
						_ => _palette.Accent
					};

					CreateStaticPlatform(platX, lowerY, width, topCol, false, specialSurface);
					PopulatePlatformObstacles(platX, lowerY, width, isDeathRun, true, dir, ref rng);

					lowerX = platX + dir * (width * 0.5f);
				}

				float furtherEdge = isReverse ? Mathf.Min(upperX, lowerX) : Mathf.Max(upperX, lowerX);
				cursorX = furtherEdge + dir * rng.Range(130f, 185f);

				const float hubWidth = 480f;
				float hubX = cursorX + dir * (hubWidth * 0.5f);
				CreateStaticPlatform(hubX, mainY, hubWidth, _palette.Accent, false);
				AddCheckpointFromPlatform(checkpoints, hubX, mainY, hubWidth);
				cursorX = hubX + dir * (hubWidth * 0.5f);
			}
			else
			{
				float gap = rng.Range(MinHorizontalGap * gapScale, MaxHorizontalGap * gapScale);
				float width = rng.Range(520f, 840f);
				float deltaY = rng.Range(-MaxStepUpHeight, MaxStepDownHeight);
				mainY = Mathf.Clamp(mainY + deltaY, minY, maxY);
				float platX = cursorX + dir * (gap + width * 0.5f);

				if (gap > 215f)
				{
					SpawnBoostRing(new Vector2(cursorX + dir * (gap * 0.5f), mainY - 38f), new Vector2(dir * 460f, -380f));
				}

				float roll = rng.NextFloat();
				if (roll < 0.12f && i > 0)
				{
					CreateCrumblePlatform(platX, mainY, width * 0.6f);
				}
				else if (roll < 0.22f && i > 0)
				{
					CreateMovingPlatform(platX, mainY, width * 0.6f, new Vector2(0f, 52f), 2.3f, rng.Range(0f, Mathf.Tau));
				}
				else
				{
					CreateStaticPlatform(platX, mainY, width, _palette.Accent, false);
					if (!isDeathRun && i % 3 == 2 && width >= 240f)
					{
						AddCheckpointFromPlatform(checkpoints, platX, mainY, width);
						PopulatePlatformObstacles(platX + dir * (width * 0.22f), mainY, width * 0.48f, isDeathRun, false, dir, ref rng);
					}
					else
					{
						PopulatePlatformObstacles(platX, mainY, width, isDeathRun, false, dir, ref rng);
					}
				}

				cursorX = platX + dir * (width * 0.5f);
			}
		}

		BuildHorizontalExitPortalHub(cursorX, mainY, dir, ref rng);

		_checkpoints = isDeathRun ? Array.Empty<Checkpoint>() : checkpoints.ToArray();
		_killGlobalY = ToGlobal(new Vector2(0f, maxY + 300f)).Y;

		SetupCameraForHorizontalStage();
	}

	private void BuildHorizontalExitPortalHub(float cursorX, float mainY, float dir, ref Xorshift64 rng)
	{
		const float portalPlatformWidth = 300f;
		const float portalPlatformGap = 65f;
		const float stepAdvance = portalPlatformWidth + portalPlatformGap;

		float approachGap = rng.Range(125f, 165f);
		float firstCenterX = cursorX + dir * (approachGap + portalPlatformWidth * 0.5f);

		Span<StageMode> modes = stackalloc StageMode[PortalChoiceCount];
		PickRandomPortalModes(HubExitModes, modes, ref rng);

		for (int p = 0; p < modes.Length; p++)
		{
			float px = firstCenterX + dir * (p * stepAdvance);
			float py = (p & 1) == 0 ? mainY : mainY - 62f;
			PortalSpec spec = BuildPortalSpec(modes[p], new Vector2(px, py - PlatformThickness * 0.5f));
			CreateStaticPlatform(px, py, portalPlatformWidth, spec.Color, false);
			SpawnPortalWithLabel(spec);
		}

		float lastCenterX = firstCenterX + dir * ((modes.Length - 1) * stepAdvance);
		float minX = Mathf.Min(firstCenterX, lastCenterX) - portalPlatformWidth * 0.5f - 24f;
		float maxX = Mathf.Max(firstCenterX, lastCenterX) + portalPlatformWidth * 0.5f + 24f;
		SpawnGoalSafeZone(new Rect2(minX, mainY - 240f, maxX - minX, 270f));
	}

	private static void PickRandomPortalModes(ReadOnlySpan<StageMode> candidates, Span<StageMode> picked, ref Xorshift64 rng)
	{
		Span<StageMode> pool = stackalloc StageMode[candidates.Length];
		candidates.CopyTo(pool);

		int count = Math.Min(picked.Length, pool.Length);
		for (int i = 0; i < count; i++)
		{
			int j = rng.RangeInt(i, pool.Length);
			(pool[i], pool[j]) = (pool[j], pool[i]);
			picked[i] = pool[i];
		}
	}

	private static PortalSpec BuildPortalSpec(StageMode mode, Vector2 localSurfacePos)
	{
		return mode switch
		{
			StageMode.StandardMultiPath => new PortalSpec(
				StageMode.StandardMultiPath,
				"PERCORSO DOPPIO",
				"SX -> DX • BIVI E CHECKPOINT",
				PortalColorForward,
				localSurfacePos),
			StageMode.ReverseRun => new PortalSpec(
				StageMode.ReverseRun,
				"PERCORSO INVERSO",
				"DX -> SX • VENTO CONTRARIO",
				PortalColorReverse,
				localSurfacePos),
			StageMode.DeathRun => new PortalSpec(
				StageMode.DeathRun,
				"DEATH RUN",
				"1 VITA • CADUTA = MORTE (+12s)",
				PortalColorDeathRun,
				localSurfacePos),
			StageMode.LaserChase => new PortalSpec(
				StageMode.LaserChase,
				"LASER CHASE",
				"FUGGI DAL MURO LASER (+14s)",
				PortalColorChase,
				localSurfacePos),
			_ => new PortalSpec(
				StageMode.VerticalTower,
				"TORRE VERTICALE",
				"SCALATA DOODLE JUMP",
				PortalColorTower,
				localSurfacePos)
		};
	}

	// ---- Costruzione Torre Verticale (Stile Doodle Jump) -----------------------------------------------------

	private void BuildVerticalTowerStage(ref Xorshift64 rng)
	{
		float halfW = TowerWidth * 0.5f;
		float wallLimit = halfW - TowerWallMargin;
		_towerLeftGlobalX = ToGlobal(new Vector2(-halfW, 0f)).X;
		_towerRightGlobalX = ToGlobal(new Vector2(halfW, 0f)).X;
		_towerSlots.Clear();

		CreateStaticPlatform(0f, 0f, TowerWidth, _palette.Accent, false);
		RegisterTowerSlot(-halfW, halfW, 0f);
		_respawn = ToGlobal(new Vector2(0f, -PlatformThickness * 0.5f));
		_towerHighestGlobalY = _respawn.Y;
		PlacePlayer(_respawn, 1f);

		float currentY = 0f;
		float targetTopY = -TowerHeight;
		float prevX = 0f;
		int stepIndex = 0;

		while (currentY > targetTopY + 110f)
		{
			float gapY = rng.Range(TowerMinGapY, TowerMaxGapY);
			if (currentY - gapY <= targetTopY + 105f)
			{
				gapY = Mathf.Max(68f, currentY - (targetTopY + 88f));
			}

			currentY -= gapY;
			stepIndex++;

			bool isNearSummit = currentY <= targetTopY + 110f;
			float width = isNearSummit ? rng.Range(320f, 420f) : rng.Range(270f, 410f);
			float roll = isNearSummit ? 1.0f : rng.NextFloat();

			bool isMoving = roll < 0.20f;
			float travel = isMoving ? rng.Range(55f, 95f) : 0f;
			float reachHalf = width * 0.5f + travel;

			float minAllowedX = -wallLimit + reachHalf;
			float maxAllowedX = wallLimit - reachHalf;
			float minReachX = Mathf.Max(minAllowedX, prevX - 240f);
			float maxReachX = Mathf.Min(maxAllowedX, prevX + 240f);
			if (minReachX > maxReachX)
			{
				minReachX = maxReachX = Mathf.Clamp(prevX, minAllowedX, maxAllowedX);
			}

			float x = rng.Range(minReachX, maxReachX);
			for (int attempt = 0; attempt < 8 && !IsTowerSlotFree(x - reachHalf, x + reachHalf, currentY); attempt++)
			{
				x = rng.Range(minReachX, maxReachX);
			}

			prevX = x;
			float mainLeft = x - reachHalf;
			float mainRight = x + reachHalf;
			RegisterTowerSlot(mainLeft, mainRight, currentY);

			if (isMoving)
			{
				CreateMovingPlatform(x, currentY, width, new Vector2(travel, 0f), 2.3f, rng.Range(0f, Mathf.Tau));
			}
			else if (roll < 0.28f)
			{
				CreateCrumblePlatform(x, currentY, width);
			}
			else
			{
				CreateStaticPlatform(x, currentY, width, _palette.Accent, true);

				if (!isNearSummit && rng.NextFloat() < 0.24f)
				{
					SpawnSpringPad(x, currentY - OneWayThickness * 0.5f, TowerSpringJumpSpeed);
				}
				else
				{
					TrySpawnTowerHazard(x, currentY, width, ref rng);
					if (rng.NextFloat() < 0.34f)
					{
						SpawnOrb(new Vector2(x + rng.Range(-width * 0.25f, width * 0.25f), currentY - OneWayThickness * 0.5f - 18f));
					}
				}
			}

			bool needSafetyAlt = roll < 0.30f || (stepIndex % 2 == 0 && rng.NextFloat() < 0.78f);
			if (needSafetyAlt)
			{
				TryPlaceTowerAlternative(ref rng, x, mainLeft, mainRight, currentY, wallLimit);
			}
		}

		float summitY = targetTopY;
		CreateStaticPlatform(0f, summitY, TowerWidth, _palette.Accent, true);
		float portalSurfaceY = summitY - PlatformThickness * 0.5f;

		Span<StageMode> exits = stackalloc StageMode[PortalChoiceCount];
		PickRandomPortalModes(TowerExitModes, exits, ref rng);
		const float portalSpacing = 300f;
		for (int p = 0; p < exits.Length; p++)
		{
			float px = (p - (exits.Length - 1) * 0.5f) * portalSpacing;
			SpawnPortalWithLabel(BuildPortalSpec(exits[p], new Vector2(px, portalSurfaceY)));
		}

		SpawnGoalSafeZone(new Rect2(-halfW, summitY - 220f, TowerWidth, 214f));
		DrawTowerGuides(halfW, summitY);

		_checkpoints = Array.Empty<Checkpoint>();
		_killGlobalY = ToGlobal(new Vector2(0f, 260f)).Y;

		SetupCameraForTower(halfW);
	}

	private void TryPlaceTowerAlternative(ref Xorshift64 rng, float mainX, float mainLeft, float mainRight, float currentY, float wallLimit)
	{
		float altWidth = rng.Range(220f, 320f);
		float altHalf = altWidth * 0.5f;

		float leftMin = -wallLimit + altHalf;
		float leftMax = mainLeft - TowerClearX - altHalf;
		float rightMin = mainRight + TowerClearX + altHalf;
		float rightMax = wallLimit - altHalf;
		bool leftOk = leftMax >= leftMin;
		bool rightOk = rightMax >= rightMin;
		if (!leftOk && !rightOk)
		{
			return;
		}

		bool useLeft = leftOk && (!rightOk || mainX > 0f);
		float altX = useLeft ? rng.Range(leftMin, leftMax) : rng.Range(rightMin, rightMax);

		float altY = currentY + rng.Range(-10f, 10f);
		if (!IsTowerSlotFree(altX - altHalf, altX + altHalf, altY))
		{
			altY = currentY;
			if (!IsTowerSlotFree(altX - altHalf, altX + altHalf, altY))
			{
				return;
			}
		}

		RegisterTowerSlot(altX - altHalf, altX + altHalf, altY);
		CreateStaticPlatform(altX, altY, altWidth, _palette.Accent.Lightened(0.15f), true);
		TrySpawnTowerHazard(altX, altY, altWidth, ref rng);
		if (rng.NextFloat() < 0.45f)
		{
			SpawnOrb(new Vector2(altX, altY - OneWayThickness * 0.5f - 18f));
		}
	}

	private void RegisterTowerSlot(float left, float right, float y)
	{
		_towerSlots.Add(new TowerSlot(left, right, y));
	}

	private bool IsTowerSlotFree(float left, float right, float y)
	{
		for (int i = 0; i < _towerSlots.Count; i++)
		{
			TowerSlot s = _towerSlots[i];
			if (Mathf.Abs(s.Y - y) < TowerClearY && left < s.Right + TowerClearX && right > s.Left - TowerClearX)
			{
				return false;
			}
		}

		return true;
	}

	private void DrawTowerGuides(float halfW, float summitY)
	{
		if (_container is null)
		{
			return;
		}

		Color wallColor = new(_palette.Accent.R, _palette.Accent.G, _palette.Accent.B, 0.45f);
		_container.AddChild(new Line2D
		{
			Points = new[] { new Vector2(-halfW, 140f), new Vector2(-halfW, summitY - 220f) },
			Width = 2f,
			DefaultColor = wallColor
		});
		_container.AddChild(new Line2D
		{
			Points = new[] { new Vector2(halfW, 140f), new Vector2(halfW, summitY - 220f) },
			Width = 2f,
			DefaultColor = wallColor
		});

		_towerAbyssLine = new Line2D
		{
			Points = new[] { new Vector2(-halfW, 240f), new Vector2(halfW, 240f) },
			Width = 2f,
			DefaultColor = new Color(_palette.Hazard, 0.75f)
		};
		_container.AddChild(_towerAbyssLine);
	}

	private void HandleTowerWrapAndAbyss()
	{
		if (Player is null)
		{
			return;
		}

		float bodyCenterX = Player.GlobalPosition.X + _bodyOffset.X;
		float span = _towerRightGlobalX - _towerLeftGlobalX;
		if (span > 0f)
		{
			if (bodyCenterX < _towerLeftGlobalX)
			{
				float overflow = _towerLeftGlobalX - bodyCenterX;
				float wrappedCenterX = _towerRightGlobalX - Mathf.Min(overflow, span * 0.25f) - 2f;
				Player.GlobalPosition = new Vector2(wrappedCenterX - _bodyOffset.X, Player.GlobalPosition.Y);
			}
			else if (bodyCenterX > _towerRightGlobalX)
			{
				float overflow = bodyCenterX - _towerRightGlobalX;
				float wrappedCenterX = _towerLeftGlobalX + Mathf.Min(overflow, span * 0.25f) + 2f;
				Player.GlobalPosition = new Vector2(wrappedCenterX - _bodyOffset.X, Player.GlobalPosition.Y);
			}
		}

		if (Player.IsOnFloor() && Player.GlobalPosition.Y < _towerHighestGlobalY)
		{
			Node? floorCollider = Player.GetLastSlideCollision()?.GetCollider() as Node;
			if (floorCollider is StaticBody2D)
			{
				_towerHighestGlobalY = Player.GlobalPosition.Y;
				float safeX = Mathf.Clamp(bodyCenterX, _towerLeftGlobalX + 28f, _towerRightGlobalX - 28f);
				_respawn = new Vector2(safeX, Player.GlobalPosition.Y + _bodyOffset.Y + _halfHeight);
			}

			float newKillY = Player.GlobalPosition.Y + 460f;
			if (newKillY < _killGlobalY)
			{
				_killGlobalY = newKillY;
			}
		}

		if (_towerAbyssLine is not null && IsInstanceValid(_towerAbyssLine))
		{
			float localY = ToLocal(new Vector2(0f, _killGlobalY)).Y;
			_towerAbyssLine.Position = new Vector2(0f, localY - 240f);
		}
	}

	// ---- Factory di Piattaforme, Ostacoli e Oggetti Interattivi ----------------------------------------------

	private void CreateStaticPlatform(
		float x,
		float y,
		float width,
		Color accentColor,
		bool oneWay,
		int surfaceType = 0)
	{
		if (_container is null)
		{
			return;
		}

		float thickness = oneWay ? OneWayThickness : PlatformThickness;
		var body = new StaticBody2D
		{
			Position = new Vector2(x, y),
			CollisionLayer = WorldLayer,
			CollisionMask = 0
		};

		var shape = new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(width, thickness) },
			OneWayCollision = oneWay,
			OneWayCollisionMargin = 6f
		};
		body.AddChild(shape);

		PlatformSkin skin = _skin;
		Color fill = _palette.PlatformFill;
		Color border = _palette.PlatformBorder;
		body.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
		body.Draw += () => DrawPlatformSkin(body, skin, width, thickness, oneWay, accentColor, fill, border, Colors.White);

		_container.AddChild(body);
		body.QueueRedraw();

		if (surfaceType > 0)
		{
			var sensor = new Area2D
			{
				Position = new Vector2(x, y - thickness * 0.5f - 4f),
				CollisionLayer = 0,
				CollisionMask = PlayerSensorMask,
				Monitorable = false
			};
			sensor.AddChild(new CollisionShape2D
			{
				Shape = new RectangleShape2D { Size = new Vector2(width - 6f, 10f) }
			});
			_container.AddChild(sensor);

			var surface = new SurfacePlatformData { Sensor = sensor, SurfaceType = surfaceType };
			_surfacePlatforms.Add(surface);
			BindSensor(
				sensor,
				bodyNode => { if (ReferenceEquals(bodyNode, Player)) surface.PlayerInside = true; },
				bodyNode => { if (ReferenceEquals(bodyNode, Player)) surface.PlayerInside = false; });
		}
	}

	private void CreateMovingPlatform(
		float x,
		float y,
		float width,
		Vector2 travelOffset,
		float period,
		float phase)
	{
		if (_container is null)
		{
			return;
		}

		_container.AddChild(new Line2D
		{
			Points = new[] { new Vector2(x, y) - travelOffset, new Vector2(x, y) + travelOffset },
			Width = 1f,
			DefaultColor = new Color(1f, 1f, 1f, 0.14f),
			ZIndex = -1
		});

		var body = new AnimatableBody2D
		{
			Position = new Vector2(x, y),
			CollisionLayer = WorldLayer,
			CollisionMask = 0,
			SyncToPhysics = true
		};

		body.AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(width, PlatformThickness) }
		});

		PlatformSkin skin = _skin;
		Color fill = _palette.PlatformFill;
		Color border = _palette.PlatformBorder;
		Color accent = _palette.Accent;
		body.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
		body.Draw += () =>
		{
			DrawPlatformSkin(body, skin, width, PlatformThickness, false, accent, fill, border, Colors.White);
			body.DrawCircle(Vector2.Zero, 2.5f, accent);
		};

		_container.AddChild(body);
		body.QueueRedraw();

		_movingPlatforms.Add(new MovingPlatformData
		{
			Body = body,
			Origin = new Vector2(x, y),
			Offset = travelOffset,
			Omega = Mathf.Tau / Mathf.Max(0.5f, period),
			Phase = phase
		});
	}

	private void CreateBlinkPlatform(float x, float y, float width, float cycle, float phase)
	{
		if (_container is null)
		{
			return;
		}

		var body = new StaticBody2D
		{
			Position = new Vector2(x, y),
			CollisionLayer = WorldLayer,
			CollisionMask = 0
		};

		var shape = new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(width, PlatformThickness) }
		};
		body.AddChild(shape);

		var blink = new BlinkPlatformData
		{
			Body = body,
			Shape = shape,
			Cycle = cycle,
			OnRatio = 0.58f,
			Phase = phase
		};

		PlatformSkin skin = _skin;
		Color accent = _palette.Accent;
		Color fill = _palette.PlatformFill;
		body.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
		body.Draw += () =>
		{
			float hw = Mathf.Round(width * 0.5f);
			float hh = PlatformThickness * 0.5f;
			Color outline = blink.Warning ? WarningAmber : accent;
			DrawPlatformSkin(body, skin, width, PlatformThickness, false, outline, new Color(fill, 0.7f), accent, new Color(1f, 1f, 1f, 0.8f));
			body.DrawRect(new Rect2(-hw, -hh, hw * 2f, PlatformThickness), outline, false, 1.5f);
		};

		_container.AddChild(body);
		body.QueueRedraw();
		_blinkPlatforms.Add(blink);
	}

	private void CreateCrumblePlatform(float x, float y, float width)
	{
		if (_container is null)
		{
			return;
		}

		var body = new StaticBody2D
		{
			Position = new Vector2(x, y),
			CollisionLayer = WorldLayer,
			CollisionMask = 0
		};

		var shape = new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(width, PlatformThickness) }
		};
		body.AddChild(shape);

		var sensor = new Area2D
		{
			Position = new Vector2(0f, -PlatformThickness * 0.5f - 4f),
			CollisionLayer = 0,
			CollisionMask = PlayerSensorMask,
			Monitorable = false
		};
		sensor.AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(width - 4f, 10f) }
		});
		body.AddChild(sensor);

		PlatformSkin skin = _skin;
		Color fill = _palette.PlatformFill;
		Color border = _palette.PlatformBorder;
		Color crackColor = WarningAmber.Darkened(0.45f);
		body.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
		body.Draw += () =>
		{
			float hw = Mathf.Round(width * 0.5f);
			float hh = PlatformThickness * 0.5f;
			DrawPlatformSkin(body, skin, width, PlatformThickness, false, WarningAmber, fill, border, new Color(1f, 0.82f, 0.58f));
			body.DrawRect(new Rect2(-hw, -hh, hw * 2f, PlatformThickness), new Color(WarningAmber, 0.14f));
			body.DrawLine(new Vector2(-12f, -hh + 2f), new Vector2(-4f, 0f), crackColor, 1.2f);
			body.DrawLine(new Vector2(-4f, 0f), new Vector2(-9f, hh), crackColor, 1.2f);
			body.DrawLine(new Vector2(14f, -hh + 2f), new Vector2(9f, 2f), crackColor, 1.2f);
		};

		_container.AddChild(body);
		body.QueueRedraw();

		var crumble = new CrumblePlatformData
		{
			Body = body,
			Shape = shape,
			Sensor = sensor,
			Origin = new Vector2(x, y)
		};
		_crumblePlatforms.Add(crumble);

		BindSensor(
			sensor,
			bodyNode => { if (ReferenceEquals(bodyNode, Player)) crumble.PlayerInside = true; },
			bodyNode => { if (ReferenceEquals(bodyNode, Player)) crumble.PlayerInside = false; });
	}

	private void PopulatePlatformObstacles(
		float platX,
		float platY,
		float width,
		bool isDeathRun,
		bool isLowerRoute,
		float dir,
		ref Xorshift64 rng)
	{
		int slots = width >= 620f ? 3 : (width >= 380f ? 2 : 1);
		float usableWidth = width - 48f;
		float slotWidth = usableWidth / slots;
		float leftStart = platX - usableWidth * 0.5f;

		for (int s = 0; s < slots; s++)
		{
			if (slots > 1 && rng.NextFloat() < (isDeathRun ? 0.08f : 0.18f))
			{
				continue;
			}

			float slotCenterX = leftStart + slotWidth * (s + 0.5f);
			SpawnSingleSlotObstacle(slotCenterX, platY, slotWidth, isDeathRun, isLowerRoute, dir, ref rng);
		}
	}

	private void SpawnSingleSlotObstacle(
		float slotX,
		float platY,
		float slotWidth,
		bool isDeathRun,
		bool isLowerRoute,
		float dir,
		ref Xorshift64 rng)
	{
		float surfaceY = platY - PlatformThickness * 0.5f;

		if (TrySpawnExtraObstacle(slotX, platY, slotWidth, isDeathRun, isLowerRoute, dir, ref rng))
		{
			return;
		}

		float roll = rng.NextFloat();

		if (slotWidth >= 150f && (roll < 0.28f || (isLowerRoute && roll < 0.42f)))
		{
			SpawnCrouchGate(slotX, surfaceY);
			SpawnOrb(new Vector2(slotX + dir * 34f, surfaceY - 16f));
			return;
		}

		if (slotWidth >= 165f && roll < (isDeathRun ? 0.62f : 0.48f))
		{
			SpawnTrackSaw(slotX, surfaceY - 13f, slotWidth * 0.36f, 12f, isDeathRun ? 3.2f : 2.3f, rng.Range(0f, Mathf.Tau));
			return;
		}

		if (roll < (isDeathRun ? 0.82f : 0.68f))
		{
			SpawnPulseLaser(slotX, surfaceY, 84f, rng.Range(0f, 2f), isDeathRun ? 1.85f : 2.4f);
			return;
		}

		if (slotWidth >= 140f && roll < 0.88f)
		{
			SpawnRetractableSpikes(slotX, surfaceY, Mathf.Min(96f, slotWidth * 0.48f), rng.Range(0f, 2f));
			return;
		}

		if (EnemyScene is not null && slotWidth >= 160f && rng.NextFloat() < 0.70f)
		{
			SpawnEnemyOnPlatform(slotX, surfaceY, slotWidth);
		}
		else if (rng.NextFloat() < 0.50f)
		{
			SpawnOrb(new Vector2(slotX, surfaceY - 18f));
		}
	}

	private void SpawnCrouchGate(float x, float surfaceY)
	{
		if (_container is null)
		{
			return;
		}

		const float gateW = 22f;
		const float gateH = 44f;
		float centerY = surfaceY - CrouchGateClearance - gateH * 0.5f;

		var body = new StaticBody2D
		{
			Position = new Vector2(x, centerY),
			CollisionLayer = WorldLayer,
			CollisionMask = 0
		};
		body.AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(gateW, gateH) }
		});

		var sensor = new Area2D
		{
			Position = new Vector2(0f, gateH * 0.5f + CrouchGateClearance * 0.5f),
			CollisionLayer = 0,
			CollisionMask = PlayerSensorMask,
			Monitorable = false
		};
		sensor.AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(gateW - 2f, CrouchGateClearance - 4f) }
		});
		body.AddChild(sensor);

		var gate = new CrouchGateData
		{
			Body = body,
			Sensor = sensor,
			EffectLocalPos = new Vector2(x, surfaceY - CrouchGateClearance * 0.5f)
		};

		Color fill = _palette.PlatformFill;
		Color border = _palette.PlatformBorder;
		body.Draw += () =>
		{
			Color neon = gate.BonusClaimed ? CrouchNeonSpent : CrouchNeonActive;
			body.DrawRect(new Rect2(-gateW * 0.5f, -gateH * 0.5f, gateW, gateH), fill);
			body.DrawRect(new Rect2(-gateW * 0.5f, -gateH * 0.5f, gateW, gateH), border, false, 1f);
			body.DrawRect(new Rect2(-gateW * 0.5f, gateH * 0.5f - 3.5f, gateW, 3.5f), neon);
			body.DrawLine(new Vector2(-4f, -4f), new Vector2(0f, 1f), neon, 1.5f);
			body.DrawLine(new Vector2(0f, 1f), new Vector2(4f, -4f), neon, 1.5f);
		};

		_container.AddChild(body);
		body.QueueRedraw();

		BindSensor(sensor, bodyNode => OnCrouchGateEntered(gate, bodyNode));
	}

	private void OnCrouchGateEntered(CrouchGateData gate, Node2D bodyNode)
	{
		if (gate.BonusClaimed || !ReferenceEquals(bodyNode, Player))
		{
			return;
		}

		if (Player is CharacterBody2d playerBody && !playerBody.IsCrouching)
		{
			return;
		}

		gate.BonusClaimed = true;
		if (IsInstanceValid(gate.Sensor))
		{
			gate.Sensor.SetDeferred(Area2D.PropertyName.Monitoring, false);
		}

		if (IsInstanceValid(gate.Body))
		{
			gate.Body.QueueRedraw();
		}

		Vitality?.ModifyVitality(CrouchGateBonus);
		ShowToast($"+{CrouchGateBonus:0}% SCIVOLATA", CrouchNeonActive);
		SpawnCrouchSlideFeedback(gate.EffectLocalPos);
	}

	private void SpawnCrouchSlideFeedback(Vector2 localPos)
	{
		if (_container is null || !IsInstanceValid(_container))
		{
			return;
		}

		var particles = new CpuParticles2D
		{
			Position = localPos,
			Emitting = true,
			OneShot = true,
			Explosiveness = 1.0f,
			Amount = 14,
			Lifetime = 0.45f,
			Spread = 180f,
			InitialVelocityMin = 45f,
			InitialVelocityMax = 115f,
			Gravity = new Vector2(0f, 180f),
			ScaleAmountMin = 2.5f,
			ScaleAmountMax = 4.5f,
			Color = CrouchNeonActive
		};
		_container.AddChild(particles);
		particles.Finished += particles.QueueFree;

		var popLabel = new Label
		{
			Text = $"+{CrouchGateBonus:0}% SCIVOLATA",
			Position = localPos + new Vector2(-60f, -24f),
			CustomMinimumSize = new Vector2(120f, 16f),
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore,
			ZIndex = 10
		};
		popLabel.AddThemeFontSizeOverride("font_size", 11);
		popLabel.AddThemeColorOverride("font_color", CrouchNeonActive);
		_container.AddChild(popLabel);

		Tween tween = popLabel.CreateTween();
		tween.SetParallel(true);
		tween.TweenProperty(popLabel, "position:y", popLabel.Position.Y - 26f, 0.65f);
		tween.TweenProperty(popLabel, "modulate:a", 0.0f, 0.65f);
		tween.SetParallel(false);
		tween.TweenCallback(Callable.From(popLabel.QueueFree));
	}

	private void SpawnPulseLaser(float x, float surfaceY, float height, float phase, float cycle)
	{
		if (_container is null)
		{
			return;
		}

		var area = new Area2D
		{
			Position = new Vector2(x, surfaceY - height * 0.5f),
			CollisionLayer = 0,
			CollisionMask = PlayerSensorMask,
			Monitorable = false
		};
		area.AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(7f, height) }
		});

		var laser = new LaserHazard
		{
			Area = area,
			HalfHeight = height * 0.5f,
			Phase = phase,
			CycleDuration = cycle,
			OffRatio = 0.45f,
			WarnRatio = 0.25f
		};

		area.Draw += () =>
		{
			float hh = laser.HalfHeight;
			Color capColor = laser.State == 1 ? WarningAmber : (laser.State == 2 ? _palette.Hazard : _palette.PlatformBorder);
			area.DrawRect(new Rect2(-5f, -hh, 10f, 3f), capColor);
			area.DrawRect(new Rect2(-5f, hh - 3f, 10f, 3f), capColor);

			if (laser.State == 0)
			{
				Color faintGuide = new(_palette.Hazard, 0.16f);
				for (float y = -hh + 6f; y < hh - 6f; y += 10f)
				{
					area.DrawLine(new Vector2(0f, y), new Vector2(0f, Mathf.Min(y + 4f, hh - 4f)), faintGuide, 1f);
				}
			}
			else if (laser.State == 1)
			{
				float a = 0.35f + 0.55f * Mathf.Abs(Mathf.Sin(laser.StateProgress * Mathf.Pi * 5f));
				area.DrawLine(new Vector2(0f, -hh + 3f), new Vector2(0f, hh - 3f), new Color(WarningAmber, a), 2f);
			}
			else
			{
				area.DrawRect(new Rect2(-4f, -hh + 3f, 8f, (hh - 3f) * 2f), new Color(_palette.Hazard, 0.32f));
				area.DrawLine(new Vector2(0f, -hh + 3f), new Vector2(0f, hh - 3f), Colors.White, 2.5f);
			}
		};

		_container.AddChild(area);
		_lasers.Add(laser);
		BindSensor(
			area,
			bodyNode => { if (ReferenceEquals(bodyNode, Player)) laser.PlayerInside = true; },
			bodyNode => { if (ReferenceEquals(bodyNode, Player)) laser.PlayerInside = false; });
	}

	private void SpawnTrackSaw(float x, float y, float halfSpanX, float radius, float omega, float phase)
	{
		if (_container is null)
		{
			return;
		}

		_container.AddChild(new Line2D
		{
			Points = new[] { new Vector2(x - halfSpanX, y), new Vector2(x + halfSpanX, y) },
			Width = 1f,
			DefaultColor = new Color(1f, 1f, 1f, 0.16f),
			ZIndex = -1
		});

		var area = new Area2D
		{
			Position = new Vector2(x, y),
			CollisionLayer = 0,
			CollisionMask = PlayerSensorMask,
			Monitorable = false
		};
		area.AddChild(new CollisionShape2D
		{
			Shape = new CircleShape2D { Radius = radius * 0.85f }
		});

		var saw = new TrackSawHazard
		{
			Area = area,
			Origin = new Vector2(x, y),
			HalfSpanX = halfSpanX,
			Radius = radius,
			Omega = omega,
			Phase = phase
		};

		area.Draw += () =>
		{
			area.DrawCircle(Vector2.Zero, saw.Radius * 0.72f, _palette.PlatformFill);
			area.DrawArc(Vector2.Zero, saw.Radius * 0.72f, 0f, Mathf.Tau, 16, _palette.Hazard, 2f);
			for (int i = 0; i < 6; i++)
			{
				float a = saw.SpinAngle + i * (Mathf.Tau / 6f);
				Vector2 p1 = Vector2.FromAngle(a) * (saw.Radius * 0.65f);
				Vector2 p2 = Vector2.FromAngle(a) * saw.Radius;
				area.DrawLine(p1, p2, _palette.Hazard, 1.5f);
			}
		};

		_container.AddChild(area);
		_saws.Add(saw);
		BindSensor(
			area,
			bodyNode => { if (ReferenceEquals(bodyNode, Player)) saw.PlayerInside = true; },
			bodyNode => { if (ReferenceEquals(bodyNode, Player)) saw.PlayerInside = false; });
	}

	private void SpawnRetractableSpikes(float x, float surfaceY, float width, float phase)
	{
		if (_container is null)
		{
			return;
		}

		var area = new Area2D
		{
			Position = new Vector2(x, surfaceY - 6f),
			CollisionLayer = 0,
			CollisionMask = PlayerSensorMask,
			Monitorable = false
		};
		area.AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(width - 6f, 10f) }
		});

		var spike = new SpikeHazard
		{
			Area = area,
			Width = width,
			Phase = phase,
			CycleDuration = 2.6f
		};

		area.Draw += () =>
		{
			float hw = spike.Width * 0.5f;
			area.DrawLine(new Vector2(-hw, 6f), new Vector2(hw, 6f), _palette.PlatformBorder, 2f);

			if (spike.State == 1)
			{
				float pulse = 0.45f + 0.55f * Mathf.Abs(Mathf.Sin(spike.StateProgress * Mathf.Pi * 4f));
				Color warn = new(WarningAmber, pulse);
				area.DrawLine(new Vector2(-hw, 4f), new Vector2(hw, 4f), warn, 2f);
				for (float sx = -hw + 6f; sx <= hw - 6f; sx += 12f)
				{
					_spikeTriangleBuffer[0] = new Vector2(sx - 3f, 6f);
					_spikeTriangleBuffer[1] = new Vector2(sx, 2f);
					_spikeTriangleBuffer[2] = new Vector2(sx + 3f, 6f);
					area.DrawColoredPolygon(_spikeTriangleBuffer, warn);
				}
			}
			else if (spike.State == 2)
			{
				for (float sx = -hw + 6f; sx <= hw - 6f; sx += 12f)
				{
					_spikeTriangleBuffer[0] = new Vector2(sx - 5f, 6f);
					_spikeTriangleBuffer[1] = new Vector2(sx, -6f);
					_spikeTriangleBuffer[2] = new Vector2(sx + 5f, 6f);
					area.DrawColoredPolygon(_spikeTriangleBuffer, _palette.Hazard);
				}
			}
		};

		_container.AddChild(area);
		_spikes.Add(spike);
		BindSensor(
			area,
			bodyNode => { if (ReferenceEquals(bodyNode, Player)) spike.PlayerInside = true; },
			bodyNode => { if (ReferenceEquals(bodyNode, Player)) spike.PlayerInside = false; });
	}

	private void SpawnSpringPad(float x, float surfaceY, float bounceSpeed)
	{
		if (_container is null)
		{
			return;
		}

		var area = new Area2D
		{
			Position = new Vector2(x, surfaceY - 4f),
			CollisionLayer = 0,
			CollisionMask = PlayerSensorMask,
			Monitorable = false
		};
		area.AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(36f, 10f) }
		});

		var pad = new SpringPadData
		{
			Area = area,
			BounceSpeed = bounceSpeed
		};

		Color padCol = new("#4ef29b");
		area.Draw += () =>
		{
			float h = 5f * (1f - pad.Compress * 0.6f);
			area.DrawRect(new Rect2(-18f, 4f - h, 36f, h), padCol);
		};

		_container.AddChild(area);
		_springPads.Add(pad);
		BindSensor(
			area,
			bodyNode => { if (ReferenceEquals(bodyNode, Player)) pad.PlayerInside = true; },
			bodyNode => { if (ReferenceEquals(bodyNode, Player)) pad.PlayerInside = false; });
	}

	private void SpawnBoostRing(Vector2 localPos, Vector2 launchVelocity)
	{
		if (_container is null)
		{
			return;
		}

		var area = new Area2D
		{
			Position = localPos,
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
			Area = area,
			LaunchVelocity = launchVelocity
		};

		Vector2 dir = launchVelocity.Normalized();
		Vector2 perp = new(-dir.Y, dir.X);
		area.Draw += () =>
		{
			bool ready = ring.Cooldown <= 0f;
			float r = 14f + (ready ? Mathf.Sin(ring.PulsePhase) * 2f : -3f);
			Color col = ready ? _palette.Accent : new Color(_palette.Accent, 0.2f);
			area.DrawArc(Vector2.Zero, r, 0f, Mathf.Tau, 24, col, 2f);

			Vector2 tip = dir * 6f;
			Vector2 back = -dir * 3f;
			area.DrawLine(back + perp * 5f, tip, col, 2f);
			area.DrawLine(back - perp * 5f, tip, col, 2f);
		};

		_container.AddChild(area);
		_boostRings.Add(ring);
		BindSensor(
			area,
			bodyNode => { if (ReferenceEquals(bodyNode, Player)) ring.PlayerInside = true; },
			bodyNode => { if (ReferenceEquals(bodyNode, Player)) ring.PlayerInside = false; });
	}

	private void SpawnOrb(Vector2 localPos)
	{
		if (_container is null)
		{
			return;
		}

		var pickup = new TimePickup();
		pickup.Setup(localPos, OrbTimeBonus);
		pickup.Collected += OnPickupCollected;
		_container.AddChild(pickup);
		_pickupBindings.Add((pickup, OnPickupCollected));
	}

	private void SpawnEnemyOnPlatform(float platX, float surfaceY, float width)
	{
		if (_container is null || EnemyScene is null)
		{
			return;
		}

		if (EnemyScene.Instantiate() is not Node2D enemy)
		{
			return;
		}

		enemy.Position = new Vector2(platX, surfaceY - 18f);
		_container.AddChild(enemy);

		if (enemy.HasMethod(SetupPatrolMethod))
		{
			float minX = ToGlobal(new Vector2(platX - width * 0.5f + 16f, 0f)).X;
			float maxX = ToGlobal(new Vector2(platX + width * 0.5f - 16f, 0f)).X;
			enemy.Call(SetupPatrolMethod, minX, maxX);
		}
	}

	private void SpawnPortalWithLabel(PortalSpec spec)
	{
		if (_container is null)
		{
			return;
		}

		var goal = new LevelGoal();
		goal.Setup(spec.LocalSurfacePos + new Vector2(0f, -30f), spec.Color);
		StageMode targetMode = spec.Mode;
		Action handler = () => StartLevelWithMode(targetMode);
		goal.Reached += handler;
		_container.AddChild(goal);
		_portalBindings.Add((goal, handler));

		var title = new Label
		{
			Text = spec.Title,
			Position = spec.LocalSurfacePos + new Vector2(-110f, -112f),
			CustomMinimumSize = new Vector2(220f, 16f),
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		title.AddThemeFontSizeOverride("font_size", 11);
		title.AddThemeColorOverride("font_color", spec.Color);
		_container.AddChild(title);

		var sub = new Label
		{
			Text = spec.Subtitle,
			Position = spec.LocalSurfacePos + new Vector2(-110f, -97f),
			CustomMinimumSize = new Vector2(220f, 14f),
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		sub.AddThemeFontSizeOverride("font_size", 8);
		sub.AddThemeColorOverride("font_color", new Color(0.85f, 0.88f, 0.95f, 0.8f));
		_container.AddChild(sub);
	}

	private void SpawnGoalSafeZone(Rect2 localRect)
	{
		if (_container is null)
		{
			return;
		}

		var zone = new Area2D
		{
			Position = localRect.GetCenter(),
			CollisionLayer = 0,
			CollisionMask = PlayerSensorMask,
			Monitorable = false
		};
		zone.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = localRect.Size } });
		_container.AddChild(zone);

		BindSensor(
			zone,
			body =>
			{
				if (body is not CharacterBody2D)
				{
					return;
				}

				if (!_inGoalSafeZone)
				{
					_inGoalSafeZone = true;
					if (Vitality is not null && IsInstanceValid(Vitality))
					{
						Vitality.IsDecayPaused = true;
					}

					ShowToast("ZONA PORTALI • TIMER IN PAUSA", _palette.Accent);
				}
			},
			body =>
			{
				if (body is not CharacterBody2D || _transitioningLevel)
				{
					return;
				}

				if (_inGoalSafeZone)
				{
					_inGoalSafeZone = false;
					if (Vitality is not null && IsInstanceValid(Vitality))
					{
						Vitality.IsDecayPaused = false;
					}
				}
			});
	}

	private void BindSensor(Area2D area, Area2D.BodyEnteredEventHandler onEnter, Area2D.BodyExitedEventHandler? onExit = null)
	{
		area.BodyEntered += onEnter;
		if (onExit is not null)
		{
			area.BodyExited += onExit;
		}

		_sensorBindings.Add((area, onEnter, onExit));
	}

	private void AddCheckpointFromPlatform(List<Checkpoint> list, float x, float y, float width)
	{
		float topY = y - PlatformThickness * 0.5f;
		Vector2 left = ToGlobal(new Vector2(x - width * 0.5f, topY));
		Vector2 right = ToGlobal(new Vector2(x + width * 0.5f, topY));
		list.Add(new Checkpoint
		{
			Left = left.X,
			Right = right.X,
			Top = left.Y,
			Respawn = ToGlobal(new Vector2(x, topY))
		});
	}

	// ---- Aggiornamenti in Tempo Reale (Senza Allocazioni in Heap) -------------------------------------------

	private void UpdateMovingPlatforms(float dt)
	{
		for (int i = 0; i < _movingPlatforms.Count; i++)
		{
			MovingPlatformData m = _movingPlatforms[i];
			m.Phase += m.Omega * dt;
			m.Body.Position = m.Origin + m.Offset * Mathf.Sin(m.Phase);
		}
	}

	private void UpdateBlinkPlatforms(float dt)
	{
		for (int i = 0; i < _blinkPlatforms.Count; i++)
		{
			BlinkPlatformData b = _blinkPlatforms[i];
			b.Phase = (b.Phase + dt) % b.Cycle;
			float norm = b.Phase / b.Cycle;
			bool solid = norm < b.OnRatio;
			bool warning = solid && norm >= b.OnRatio - 0.18f;

			if (b.Solid != solid || b.Warning != warning)
			{
				b.Solid = solid;
				b.Warning = warning;
				b.Shape.Disabled = !solid;
				b.Body.QueueRedraw();
			}

			if (!solid)
			{
				b.Body.Modulate = BlinkGhostColor;
			}
			else if (warning)
			{
				bool flickerDim = ((int)(b.Phase * 16f) & 1) == 0;
				b.Body.Modulate = flickerDim ? BlinkWarnColor : Colors.White;
			}
			else
			{
				b.Body.Modulate = Colors.White;
			}
		}
	}

	private void UpdateCrumblePlatforms(float dt)
	{
		for (int i = 0; i < _crumblePlatforms.Count; i++)
		{
			CrumblePlatformData c = _crumblePlatforms[i];
			if (c.State == 0)
			{
				if (c.PlayerInside && Player is not null && Player.IsOnFloor())
				{
					c.State = 1;
					c.Timer = 0.45f;
				}
			}
			else if (c.State == 1)
			{
				c.Timer -= dt;
				c.Body.Position = c.Origin + new Vector2(Mathf.Sin(c.Timer * 95f) * 2f, 0f);
				if (c.Timer <= 0f)
				{
					c.State = 2;
					c.Timer = 2.2f;
					c.Body.Position = c.Origin;
					c.Shape.Disabled = true;
					c.Body.Modulate = CrumbleGhostColor;
				}
			}
			else
			{
				c.Timer -= dt;
				if (c.Timer <= 0f)
				{
					c.State = 0;
					c.Shape.Disabled = false;
					c.Body.Modulate = Colors.White;
				}
			}
		}
	}

	private void UpdateSpringPads(float dt)
	{
		if (Player is null)
		{
			return;
		}

		for (int i = 0; i < _springPads.Count; i++)
		{
			SpringPadData pad = _springPads[i];
			if (pad.Cooldown > 0f)
			{
				pad.Cooldown = Mathf.Max(0f, pad.Cooldown - dt);
			}

			if (pad.Compress > 0f)
			{
				pad.Compress = Mathf.Max(0f, pad.Compress - dt * 6f);
				pad.Area.QueueRedraw();
			}

			if (pad.PlayerInside && pad.Cooldown <= 0f && Player.Velocity.Y >= -10f)
			{
				pad.Cooldown = 0.25f;
				pad.Compress = 1f;
				Player.Velocity = new Vector2(Player.Velocity.X, -pad.BounceSpeed);
				pad.Area.QueueRedraw();
			}
		}
	}

	private void UpdateSurfaces()
	{
		if (Player is not CharacterBody2d playerBody || !playerBody.IsOnFloor())
		{
			return;
		}

		for (int i = 0; i < _surfacePlatforms.Count; i++)
		{
			SurfacePlatformData surf = _surfacePlatforms[i];
			if (!surf.PlayerInside)
			{
				continue;
			}

			switch (surf.SurfaceType)
			{
				case 1:
					playerBody.ApplySurfaceModifier(1.1f, 0.22f);
					break;
				case 2:
					playerBody.ApplySpeedBoost(1.35f, 0.9f);
					break;
				case 3:
					playerBody.ApplySurfaceModifier(0.62f, 1.0f);
					break;
			}
		}
	}

	private void UpdateLasers(float dt)
	{
		for (int i = 0; i < _lasers.Count; i++)
		{
			LaserHazard laser = _lasers[i];
			laser.Phase = (laser.Phase + dt) % laser.CycleDuration;
			float norm = laser.Phase / laser.CycleDuration;

			if (norm < laser.OffRatio)
			{
				if (laser.State != 0)
				{
					laser.State = 0;
					laser.Area.QueueRedraw();
				}
			}
			else if (norm < laser.OffRatio + laser.WarnRatio)
			{
				laser.State = 1;
				laser.StateProgress = (norm - laser.OffRatio) / laser.WarnRatio;
				laser.Area.QueueRedraw();
			}
			else
			{
				laser.State = 2;
				laser.Area.QueueRedraw();
				if (laser.PlayerInside)
				{
					ApplyHazardHit("LASER!");
				}
			}
		}
	}

	private void UpdateTrackSaws(float dt)
	{
		for (int i = 0; i < _saws.Count; i++)
		{
			TrackSawHazard saw = _saws[i];
			saw.Phase += saw.Omega * dt;
			saw.SpinAngle += 9f * dt;
			saw.Area.Position = saw.Origin + new Vector2(Mathf.Sin(saw.Phase) * saw.HalfSpanX, 0f);
			saw.Area.QueueRedraw();

			if (saw.PlayerInside)
			{
				ApplyHazardHit("LAMA!");
			}
		}
	}

	private void UpdateSpikes(float dt)
	{
		for (int i = 0; i < _spikes.Count; i++)
		{
			SpikeHazard spike = _spikes[i];
			spike.Phase = (spike.Phase + dt) % spike.CycleDuration;
			float norm = spike.Phase / spike.CycleDuration;

			int prevState = spike.State;
			if (norm < 0.52f)
			{
				spike.State = 0;
				if (prevState != 0)
				{
					spike.Area.QueueRedraw();
				}
			}
			else if (norm < 0.72f)
			{
				spike.State = 1;
				spike.StateProgress = (norm - 0.52f) / 0.20f;
				spike.Area.QueueRedraw();
			}
			else
			{
				spike.State = 2;
				if (prevState != 2)
				{
					spike.Area.QueueRedraw();
				}

				if (spike.PlayerInside)
				{
					ApplyHazardHit("PUNTE!");
				}
			}
		}
	}

	private void UpdateBoostRings(float dt)
	{
		for (int i = 0; i < _boostRings.Count; i++)
		{
			BoostRing ring = _boostRings[i];
			ring.PulsePhase += dt * 4.5f;
			if (ring.Cooldown > 0f)
			{
				ring.Cooldown = Mathf.Max(0f, ring.Cooldown - dt);
			}
			else if (ring.PlayerInside && Player is not null)
			{
				ring.Cooldown = 1.2f;
				Player.Velocity = ring.LaunchVelocity;
				Vitality?.ModifyVitality(2f);
				ShowToast("ANELLO +2s", _palette.Accent);
			}

			ring.Area.QueueRedraw();
		}
	}

	private void ApplyHazardHit(string label)
	{
		if (_hazardCooldown > 0f || Player is CharacterBody2d { IsInvulnerable: true })
		{
			return;
		}

		_hazardCooldown = 0.75f;
		Vitality?.TakeDamage(HazardDamage, this);
		ShowToast($"{label} -{HazardDamage:0}s", _palette.Hazard);
		TriggerCameraShake(6f, 0.2f);
	}

	// ---- Sfondo Parallasse, Camera e HUD ---------------------------------------------------------------------

	private void CreateMinimalBackdropAndHud()
	{
		var backLayer = new CanvasLayer { Layer = -10 };
		_backdropCanvas = new Node2D { TextureFilter = CanvasItem.TextureFilterEnum.Nearest };
		_backdropCanvas.Draw += DrawMinimalBackdrop;
		backLayer.AddChild(_backdropCanvas);
		AddChild(backLayer);

		if (!ShowHud)
		{
			return;
		}

		var hudLayer = new CanvasLayer { Layer = 5 };

		_hudModeLabel = new Label
		{
			Position = new Vector2(12f, 38f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_hudModeLabel.AddThemeFontSizeOverride("font_size", 12);
		hudLayer.AddChild(_hudModeLabel);

		_hudTimerLabel = new Label
		{
			Position = new Vector2(12f, 56f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_hudTimerLabel.AddThemeFontSizeOverride("font_size", 10);
		_hudTimerLabel.AddThemeColorOverride("font_color", new Color(0.75f, 0.78f, 0.85f));
		hudLayer.AddChild(_hudTimerLabel);

		_hudRuleLabel = new Label
		{
			Position = new Vector2(12f, 72f),
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_hudRuleLabel.AddThemeFontSizeOverride("font_size", 10);
		hudLayer.AddChild(_hudRuleLabel);

		_toastLabel = new Label
		{
			Position = new Vector2(12f, 92f),
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_toastLabel.AddThemeFontSizeOverride("font_size", 12);
		hudLayer.AddChild(_toastLabel);

		_bannerTitleLabel = new Label
		{
			AnchorRight = 1f,
			OffsetTop = 58f,
			HorizontalAlignment = HorizontalAlignment.Center,
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_bannerTitleLabel.AddThemeFontSizeOverride("font_size", 18);
		hudLayer.AddChild(_bannerTitleLabel);

		_bannerSubLabel = new Label
		{
			AnchorRight = 1f,
			OffsetTop = 82f,
			HorizontalAlignment = HorizontalAlignment.Center,
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_bannerSubLabel.AddThemeFontSizeOverride("font_size", 11);
		_bannerSubLabel.AddThemeColorOverride("font_color", new Color(0.82f, 0.85f, 0.92f));
		hudLayer.AddChild(_bannerSubLabel);

		AddChild(hudLayer);
	}

	private void RefreshBackdropIfCameraMoved()
	{
		if (_backdropCanvas is null)
		{
			return;
		}

		Vector2 camPos = _camera is not null && IsInstanceValid(_camera)
			? _camera.GetScreenCenterPosition()
			: Vector2.Zero;
		if (!camPos.IsEqualApprox(_lastBackdropCamPos))
		{
			_lastBackdropCamPos = camPos;
			_backdropCanvas.QueueRedraw();
		}
	}

	private void LoadBackdropTextures()
	{
		string dir = $"{BackgroundRoot}/{_palette.BackgroundDir}";
		_bgSky = LoadBackdropTexture(dir, "sky");
		_bgFar = LoadBackdropTexture(dir, "far");
		_bgNear = LoadBackdropTexture(dir, "near");
	}

	private static Texture2D? LoadBackdropTexture(string dir, string name)
	{
		string path = $"{dir}/{name}.png";
		return ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;
	}

	private void LoadPlatformSkin()
	{
		string dir = $"{PlatformTextureRoot}/{_palette.BackgroundDir}";
		_skin = new PlatformSkin
		{
			Body = LoadBackdropTexture(dir, "body"),
			CapLeft = LoadBackdropTexture(dir, "cap_l"),
			CapRight = LoadBackdropTexture(dir, "cap_r"),
			Plank = LoadBackdropTexture(dir, "plank")
		};
	}

	private static void DrawPlatformSkin(
		CanvasItem canvas,
		PlatformSkin skin,
		float width,
		float thickness,
		bool oneWay,
		Color accent,
		Color fallbackFill,
		Color fallbackBorder,
		Color tint)
	{
		float hw = Mathf.Round(width * 0.5f);
		float w = hw * 2f;
		float hh = thickness * 0.5f;

		if (oneWay)
		{
			if (skin.Plank is not null)
			{
				canvas.DrawTextureRect(skin.Plank, new Rect2(-hw, -hh, w, thickness), true, tint);
			}
			else
			{
				canvas.DrawRect(new Rect2(-hw, -hh, w, thickness), fallbackFill);
			}
		}
		else if (skin.Body is not null && skin.CapLeft is not null && skin.CapRight is not null && w > PlatformCapWidth * 2f)
		{
			canvas.DrawTextureRect(skin.Body, new Rect2(-hw + PlatformCapWidth, -hh, w - PlatformCapWidth * 2f, thickness), true, tint);
			canvas.DrawTextureRect(skin.CapLeft, new Rect2(-hw, -hh, PlatformCapWidth, thickness), false, tint);
			canvas.DrawTextureRect(skin.CapRight, new Rect2(hw - PlatformCapWidth, -hh, PlatformCapWidth, thickness), false, tint);
		}
		else
		{
			canvas.DrawRect(new Rect2(-hw, -hh, w, thickness), fallbackFill);
			canvas.DrawRect(new Rect2(-hw, -hh, w, thickness), fallbackBorder, false, 1f);
		}

		canvas.DrawRect(new Rect2(-hw, -hh, w, PlatformAccentHeight), accent);
	}

	private void DrawMinimalBackdrop()
	{
		if (_backdropCanvas is null)
		{
			return;
		}

		Vector2 size = GetViewportRect().Size;
		_backdropCanvas.DrawRect(new Rect2(Vector2.Zero, size), _palette.Background);

		Vector2 camPos = _camera is not null && IsInstanceValid(_camera)
			? _camera.GetScreenCenterPosition()
			: Vector2.Zero;

		if (_bgSky is null)
		{
			DrawFallbackGrid(size, camPos);
			return;
		}

		float zoom = _camera is not null && IsInstanceValid(_camera) ? _camera.Zoom.X : 1f;

		if (_currentMode == StageMode.VerticalTower)
		{
			DrawBackdropLayer(_bgSky, size, 0f, -camPos.Y * TowerSkyScroll * zoom, true, true);
			return;
		}

		DrawBackdropLayer(_bgSky, size, -camPos.X * SkyScroll * zoom, 0f, true, false);

		if (_bgFar is not null)
		{
			DrawBackdropLayer(_bgFar, size, -camPos.X * FarScroll * zoom, 0f, false, false);
		}

		if (_bgNear is not null)
		{
			DrawBackdropLayer(_bgNear, size, -camPos.X * NearScroll * zoom, 0f, false, false);
		}
	}

	private void DrawBackdropLayer(Texture2D tex, Vector2 size, float offsetX, float offsetY, bool mirrorRepeat, bool repeatY)
	{
		if (_backdropCanvas is null)
		{
			return;
		}

		float scale = size.Y / tex.GetHeight();
		float tileW = tex.GetWidth() * scale;
		float tileH = tex.GetHeight() * scale;

		float originX = Mathf.Round(offsetX);
		float originY = Mathf.Round(offsetY);

		int firstX = Mathf.FloorToInt(-originX / tileW);
		int firstY = repeatY ? Mathf.FloorToInt(-originY / tileH) : 0;

		for (int ix = firstX; originX + ix * tileW < size.X; ix++)
		{
			bool flipX = mirrorRepeat && (ix & 1) != 0;
			float x = originX + ix * tileW;

			for (int iy = firstY; originY + iy * tileH < size.Y; iy++)
			{
				bool flipY = repeatY && (iy & 1) != 0;
				float y = originY + iy * tileH;

				_backdropCanvas.DrawSetTransform(
					new Vector2(flipX ? x + tileW : x, flipY ? y + tileH : y),
					0f,
					new Vector2(flipX ? -scale : scale, flipY ? -scale : scale));
				_backdropCanvas.DrawTexture(tex, Vector2.Zero);

				if (!repeatY)
				{
					break;
				}
			}
		}

		_backdropCanvas.DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
	}

	private void DrawFallbackGrid(Vector2 size, Vector2 camPos)
	{
		if (_backdropCanvas is null)
		{
			return;
		}

		const float cell = 96f;
		float offsetX = -Mathf.PosMod(camPos.X * 0.25f, cell);
		float offsetY = -Mathf.PosMod(camPos.Y * 0.25f, cell);

		for (float x = offsetX; x < size.X; x += cell)
		{
			_backdropCanvas.DrawLine(new Vector2(x, 0f), new Vector2(x, size.Y), _palette.GridLine, 1f);
		}

		for (float y = offsetY; y < size.Y; y += cell)
		{
			_backdropCanvas.DrawLine(new Vector2(0f, y), new Vector2(size.X, y), _palette.GridLine, 1f);
		}
	}

	private void EnsurePlayerCamera()
	{
		if (Player is null)
		{
			return;
		}

		if (Player is CharacterBody2d playerBody)
		{
			_camera = playerBody.EnsureCamera();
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
					AnchorMode = Camera2D.AnchorModeEnum.DragCenter,
					DragHorizontalEnabled = false,
					DragVerticalEnabled = false,
					PositionSmoothingEnabled = true,
					PositionSmoothingSpeed = 8.5f,
					LimitSmoothed = false
				};
				Player.AddChild(_camera);
			}
		}

		_camera.MakeCurrent();
	}

	private void SetupCameraForHorizontalStage()
	{
		EnsurePlayerCamera();
		if (_camera is null || !IsInstanceValid(_camera))
		{
			return;
		}

		_camera.LimitLeft = -UnconstrainedCameraLimit;
		_camera.LimitTop = -UnconstrainedCameraLimit;
		_camera.LimitRight = UnconstrainedCameraLimit;
		_camera.LimitBottom = UnconstrainedCameraLimit;
		_camera.Offset = Vector2.Zero;
		_cameraLookOffset = Vector2.Zero;
		_camera.ResetSmoothing();
	}

	private void SetupCameraForTower(float halfTowerWidth)
	{
		EnsurePlayerCamera();
		if (_camera is null || !IsInstanceValid(_camera))
		{
			return;
		}

		Vector2 viewport = GetViewportRect().Size;
		float halfSpanX = Mathf.Max(halfTowerWidth + 120f, viewport.X * 0.5f);
		Vector2 leftGlobal = ToGlobal(new Vector2(-halfSpanX, 0f));
		Vector2 rightGlobal = ToGlobal(new Vector2(halfSpanX, 0f));

		_camera.LimitLeft = Mathf.FloorToInt(leftGlobal.X);
		_camera.LimitRight = Mathf.CeilToInt(rightGlobal.X);
		_camera.LimitTop = -UnconstrainedCameraLimit;
		_camera.LimitBottom = UnconstrainedCameraLimit;
		_camera.Offset = Vector2.Zero;
		_cameraLookOffset = Vector2.Zero;
		_camera.ResetSmoothing();
	}

	private void UpdateCameraJuice(float dt)
	{
		if (_camera is null || !IsInstanceValid(_camera) || Player is null || !IsInstanceValid(Player))
		{
			return;
		}

		float targetLookX = _currentMode != StageMode.VerticalTower && Mathf.Abs(Player.Velocity.X) > 25f
			? Mathf.Sign(Player.Velocity.X) * CameraLookAheadX
			: 0f;
		float targetLookY = _currentMode == StageMode.VerticalTower
			? -16f
			: (Player.Velocity.Y > 340f ? 14f : 0f);

		_cameraLookOffset = _cameraLookOffset.Lerp(
			new Vector2(targetLookX, targetLookY),
			Mathf.Clamp(dt * 4.5f, 0f, 1f));

		Vector2 shake = Vector2.Zero;
		if (_cameraShakeTimer > 0f)
		{
			_cameraShakeTimer = Mathf.Max(0f, _cameraShakeTimer - dt);
			float ratio = _cameraShakeDuration > 0f ? (_cameraShakeTimer / _cameraShakeDuration) : 0f;
			float mag = _cameraShakeIntensity * ratio;
			shake = new Vector2((float)GD.RandRange(-mag, mag), (float)GD.RandRange(-mag, mag));
		}

		_camera.Offset = _cameraLookOffset + shake;
	}

	private void TriggerCameraShake(float intensity, float duration)
	{
		_cameraShakeIntensity = Mathf.Max(_cameraShakeIntensity, intensity);
		_cameraShakeDuration = duration;
		_cameraShakeTimer = duration;
	}

	// ---- Utility, Checkpoint e Gestione Sconfitta ------------------------------------------------------------

	private void ResolveSiblings()
	{
		Node? parent = GetParent();
		if (parent is not null)
		{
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
		}

		if (Vitality is null && Player is not null)
		{
			Vitality = Player.GetNodeOrNull<VitalityComponent>(VitalityChildPath);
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

	private void PlacePlayer(Vector2 surfacePoint, float facingDir)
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
			playerBody.SetFacingDirection(facingDir);
		}
	}

	private void UpdateCheckpoint()
	{
		if (Player is null || _checkpoints.Length == 0)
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

	private void HandleVoidFall()
	{
		if (_currentMode is StageMode.DeathRun or StageMode.LaserChase)
		{
			ShowToast(_currentMode == StageMode.LaserChase ? "LASER CHASE FALLITA!" : "DEATH RUN FALLITA!", _palette.Hazard);
			TriggerCameraShake(9f, 0.3f);
			if (Vitality is not null && IsInstanceValid(Vitality) && Vitality.CurrentVitality > 0f)
			{
				Vitality.ModifyVitality(-9999f);
			}
			else
			{
				CallDeferred(MethodName.ShowGameOver);
			}

			return;
		}

		Vitality?.TakeDamage(FallPenalty, this);
		ShowToast($"Caduta! -{FallPenalty:0}s", _palette.Hazard);
		TriggerCameraShake(7f, 0.22f);
		float dir = _currentMode == StageMode.ReverseRun ? -1f : 1f;
		PlacePlayer(_respawn, dir);
		_camera?.ResetSmoothing();
	}

	private void OnPickupCollected(float amount)
	{
		_orbsCollectedThisRun++;
		Vitality?.ModifyVitality(amount);
		if (Player is CharacterBody2d playerBody)
		{
			playerBody.AddOrbEnergy();
		}

		ShowToast($"+{amount:0}s ORB  |  +CARICA DASH", WarningAmber);
	}

	private void ClearLevel()
	{
		_inGoalSafeZone = false;
		for (int i = 0; i < _portalBindings.Count; i++)
		{
			(LevelGoal goal, Action handler) = _portalBindings[i];
			if (IsInstanceValid(goal))
			{
				goal.Reached -= handler;
			}
		}

		for (int i = 0; i < _pickupBindings.Count; i++)
		{
			(TimePickup pickup, Action<float> handler) = _pickupBindings[i];
			if (IsInstanceValid(pickup))
			{
				pickup.Collected -= handler;
			}
		}

		for (int i = 0; i < _sensorBindings.Count; i++)
		{
			(Area2D area, Area2D.BodyEnteredEventHandler enter, Area2D.BodyExitedEventHandler? exit) = _sensorBindings[i];
			if (IsInstanceValid(area))
			{
				area.BodyEntered -= enter;
				if (exit is not null)
				{
					area.BodyExited -= exit;
				}
			}
		}

		_portalBindings.Clear();
		_pickupBindings.Clear();
		_sensorBindings.Clear();
		_movingPlatforms.Clear();
		_blinkPlatforms.Clear();
		_crumblePlatforms.Clear();
		_springPads.Clear();
		_surfacePlatforms.Clear();
		_lasers.Clear();
		_saws.Clear();
		_spikes.Clear();
		_boostRings.Clear();
		_towerSlots.Clear();
		_towerAbyssLine = null;
		ClearExtraHazards();

		if (_container is not null && IsInstanceValid(_container))
		{
			RemoveChild(_container);
			_container.QueueFree();
		}

		_container = null;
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

	private void ShowStageBanner()
	{
		if (_bannerTitleLabel is null || _bannerSubLabel is null)
		{
			return;
		}

		(string title, string sub) = _currentMode switch
		{
			StageMode.ReverseRun => ($"LV.{_levelNumber:00}  •  PERCORSO INVERSO", "PROCEDI VERSO SINISTRA (DX -> SX) • VENTO CONTRARIO"),
			StageMode.DeathRun => ($"LV.{_levelNumber:00}  •  DEATH RUN", "NESSUN CHECKPOINT — SE CADI MUORI (+12s ALLA FINE)"),
			StageMode.LaserChase => ($"LV.{_levelNumber:00}  •  LASER CHASE", "NON FERMARTI! UN MURO LASER TI INSEGUE (+14s ALLA FINE)"),
			StageMode.VerticalTower => ($"LV.{_levelNumber:00}  •  TORRE VERTICALE", "SALI IN CIMA • BORDI LATERALI COLLEGATI"),
			_ => ($"LV.{_levelNumber:00}  •  {_palette.Name}", GetBiomeTwistLabel())
		};

		_bannerTitleLabel.Text = title;
		_bannerTitleLabel.AddThemeColorOverride("font_color", _palette.Accent);
		_bannerTitleLabel.Modulate = Colors.White;
		_bannerTitleLabel.Visible = true;

		_bannerSubLabel.Text = sub;
		_bannerSubLabel.Modulate = Colors.White;
		_bannerSubLabel.Visible = true;

		_bannerTimer = 2.4f;
	}

	private void UpdateStaticHudLabels()
	{
		if (_hudModeLabel is not null)
		{
			string modeName = _currentMode switch
			{
				StageMode.ReverseRun => "PERCORSO INVERSO (DX -> SX)",
				StageMode.DeathRun => "DEATH RUN",
				StageMode.LaserChase => "LASER CHASE",
				StageMode.VerticalTower => "TORRE VERTICALE",
				_ => "PERCORSO DOPPIO (SX -> DX)"
			};
			_hudModeLabel.Text = $"LV.{_levelNumber:00}  •  {modeName}";
			_hudModeLabel.AddThemeColorOverride("font_color", _palette.Accent);
		}

		if (_hudRuleLabel is not null)
		{
			if (_currentMode == StageMode.DeathRun)
			{
				_hudRuleLabel.Text = "CADUTA = MORTE ISTANTANEA";
				_hudRuleLabel.AddThemeColorOverride("font_color", _palette.Hazard);
				_hudRuleLabel.Visible = true;
			}
			else
			{
				string twistText = GetBiomeTwistLabel();
				_hudRuleLabel.Text = string.IsNullOrEmpty(twistText)
					? "ESC: IMPOSTAZIONI VIDEO"
					: $"{twistText}  |  ESC: VIDEO";
				_hudRuleLabel.AddThemeColorOverride("font_color", _palette.Accent);
				_hudRuleLabel.Visible = true;
			}
		}
	}

	private void UpdateTimerHudIfChanged()
	{
		if (_hudTimerLabel is null)
		{
			return;
		}

		int tenths = (int)(_levelElapsed * 10f);
		if (tenths != _lastDisplayedTenths)
		{
			_lastDisplayedTenths = tenths;
			_hudTimerLabel.Text = $"{_levelElapsed:0.0}s   |   SEED {_currentSeed:X}";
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
		_toastTimer = 1.5f;
	}

	private void HandleTimeUp()
	{
		if (!RestartOnTimeUp || _isGameOver)
		{
			return;
		}

		CallDeferred(MethodName.ShowGameOver);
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
			Color = new Color(0.04f, 0.04f, 0.06f, 0.88f)
		};
		_gameOverLayer.AddChild(backdrop);

		var center = new CenterContainer
		{
			AnchorRight = 1f,
			AnchorBottom = 1f
		};
		_gameOverLayer.AddChild(center);

		var vbox = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
		vbox.AddThemeConstantOverride("separation", 10);
		center.AddChild(vbox);

		var title = new Label
		{
			Text = "FINE CORSA",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		title.AddThemeFontSizeOverride("font_size", 26);
		title.AddThemeColorOverride("font_color", PortalColorDeathRun);
		vbox.AddChild(title);

		_gameOverStatsLabel = new Label
		{
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_gameOverStatsLabel.AddThemeFontSizeOverride("font_size", 11);
		_gameOverStatsLabel.AddThemeColorOverride("font_color", new Color(0.82f, 0.85f, 0.92f));
		vbox.AddChild(_gameOverStatsLabel);

		_retryButton = new Button
		{
			Text = "Ricomincia",
			CustomMinimumSize = new Vector2(150f, 30f),
			SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter
		};
		_retryButton.Pressed += OnRetryPressed;
		vbox.AddChild(_retryButton);

		AddChild(_gameOverLayer);
	}

	public void ShowGameOver()
	{
		if (_isGameOver)
		{
			return;
		}

		_isGameOver = true;
		_gameOverGraceTimer = 0.4f;
		if (Vitality is not null && IsInstanceValid(Vitality))
		{
			Vitality.IsDecayPaused = true;
		}

		if (IsInsideTree())
		{
			GetTree().Paused = true;
		}

		if (_gameOverStatsLabel is not null)
		{
			_gameOverStatsLabel.Text = $"Livello {_levelNumber}  •  Orbi {_orbsCollectedThisRun}";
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

		RunManager.Instance?.StartNewRun();
		GetTree().ReloadCurrentScene();
	}
}