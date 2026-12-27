using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Components;
using Godot;

namespace CarmineGame.Levels;

/// <summary>
/// Generatore procedurale di livelli a 6 modalita':
/// 1) Percorso Doppio (SX -> DX) con bivi alti/bassi e checkpoint.
/// 2) Percorso Inverso (DX -> SX) con vento contrario.
/// 3) Death Run (senza checkpoint, caduta = morte istantanea, tempo veloce).
/// 4) Torre Verticale (scalata stile Doodle Jump con wrap laterale e molle).
/// 5) Void Chase (inseguimento con muro di corruzione letale alle spalle).
/// 6) Corsa Continua (tratti lunghi pieni, lacune ampie con rampe e trappole diradate).
/// </summary>
public partial class LevelGenerator : Node2D
{
	public enum StageMode
	{
		StandardMultiPath,
		ReverseRun,
		DeathRun,
		VerticalTower,
		LaserChase,
		ContinuousRun,
		BossArena,
		CombatArena,
		Sanctuary,
		TreasureRoom,
		MerchantRoom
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

	private readonly record struct TowerSlot(float Left, float Right, float Y);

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
		public Node2D? Beacon;
		public bool Activated;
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
		public bool ApplyHorizontalBoost;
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
		public bool PreserveMomentum;
	}

	private sealed class PlatformSkin
	{
		public Texture2D? Body;
		public Texture2D? CapLeft;
		public Texture2D? CapRight;
		public Texture2D? Plank;
	}

	private static readonly MinimalPalette[] Palettes =
	{
		new("OSSIDO CREMISI", new Color("#0f080a"), new Color(1f, 0.25f, 0.35f, 0.04f), new Color("#1c0f13"), new Color("#3d1c25"), new Color("#ff3b5c"), new Color("#ff5e7e"), "05_crimson_deathrun"),
		new("FORESTA VETTORIALE", new Color("#080d0b"), new Color(0.31f, 0.95f, 0.61f, 0.036f), new Color("#111d18"), new Color("#213b30"), new Color("#4ef29b"), new Color("#ff4757"), "02_graphite_mint"),
		new("ABISSO ASTRALE", new Color("#090810"), new Color(0.72f, 0.55f, 1f, 0.038f), new Color("#141122"), new Color("#2a2244"), new Color("#b88cff"), new Color("#ff3b5c"), "04_monolith_violet"),
		new("GHIACCIO MONOLITICO", new Color("#070c12"), new Color(0.45f, 0.92f, 1f, 0.038f), new Color("#101b27"), new Color("#223a52"), new Color("#7ce8ff"), new Color("#ff4757"), "01_obsidian_cyan"),
		new("FORNACE D'AMBRA", new Color("#0e0a07"), new Color(1f, 0.75f, 0.23f, 0.038f), new Color("#1e1610"), new Color("#3a2b1c"), new Color("#ffbe3b"), new Color("#ff3855"), "03_void_amber"),
		new("SETTORE SINTETICO", new Color("#090b0f"), new Color(0.22f, 0.95f, 1f, 0.038f), new Color("#141923"), new Color("#263042"), new Color("#38f2ff"), new Color("#ff3b5c"), "06_inverse_violet")
	};

	private static readonly StageMode[] HubExitModes =
	{
		StageMode.StandardMultiPath,
		StageMode.ReverseRun,
		StageMode.DeathRun,
		StageMode.VerticalTower,
		StageMode.LaserChase,
		StageMode.ContinuousRun,
		StageMode.CombatArena,
		StageMode.TreasureRoom,
		StageMode.MerchantRoom,
		StageMode.Sanctuary
	};

	private static readonly StageMode[] TowerExitModes =
	{
		StageMode.StandardMultiPath,
		StageMode.ReverseRun,
		StageMode.DeathRun,
		StageMode.LaserChase,
		StageMode.ContinuousRun,
		StageMode.CombatArena,
		StageMode.TreasureRoom,
		StageMode.MerchantRoom,
		StageMode.Sanctuary
	};

	private static readonly Dictionary<StageMode, float> ModeWeights = new()
	{
		{ StageMode.StandardMultiPath, 1.0f },
		{ StageMode.ReverseRun, 0.9f },
		{ StageMode.DeathRun, 0.85f },
		{ StageMode.VerticalTower, 0.95f },
		{ StageMode.LaserChase, 0.85f },
		{ StageMode.ContinuousRun, 0.95f },
		{ StageMode.CombatArena, 1.0f },
		{ StageMode.TreasureRoom, 0.55f },
		{ StageMode.MerchantRoom, 0.45f },
		{ StageMode.Sanctuary, 0.35f }
	};

	private static readonly Color PortalColorForward = new("#38f2ff");
	private static readonly Color PortalColorReverse = new("#b88cff");
	private static readonly Color PortalColorDeathRun = new("#ff3b5c");
	private static readonly Color PortalColorTower = new("#ffbe3b");
	private static readonly Color PortalColorChase = new("#ff8c38");
	private static readonly Color PortalColorContinuous = new("#4ef29b");
	private static readonly Color CrouchNeonActive = new("#4ef29b");
	private static readonly Color CrouchNeonSpent = new(0.32f, 0.36f, 0.44f, 0.55f);
	private static readonly Color WarningAmber = new("#ffbe3b");
	private static readonly Color CrumbleGhostColor = new(1f, 1f, 1f, 0.12f);
	private static readonly Color BlinkGhostColor = new(1f, 1f, 1f, 0.14f);
	private static readonly Color BlinkWarnColor = new(1f, 0.88f, 0.55f, 0.45f);
	private static readonly Color VoidBlack = new(0.012f, 0.012f, 0.018f, 1.0f);
	private static readonly Color VoidRimDark = new(0.08f, 0.08f, 0.11f, 0.92f);
	private static readonly Color VoidAuraSmoke = new(0.01f, 0.01f, 0.015f, 0.52f);
	private static readonly NodePath VitalityChildPath = new("VitalityComponent");
	private static readonly StringName SetupPatrolMethod = new("SetupPatrolBounds");

	private const uint WorldLayer = 1u;
	private const uint PlayerSensorMask = 1u | 2u;
	private const float PlatformThickness = 14f;
	private const float OneWayThickness = 7f;
	private const float CrouchGateClearance = 36f;
	private const float ContinuousCrouchGateClearance = 46f;
	private const int UnconstrainedCameraLimit = 10_000_000;
	private const string BackgroundRoot = "res://resources/sprites/backgrounds";
		private const string PlatformTextureRoot = "res://resources/sprites/platforms";

			private const float PlatformCapWidth = 10f;
			private const float PlatformAccentHeight = 2f;
			private const int PortalChoiceCount = 2;

			private const float TowerClearX = 44f;
			private const float TowerClearY = 64f;
			private const float TowerWallMargin = 18f;

			[ExportGroup("Riferimenti")]
			[Export] public CharacterBody2D? Player { get; set; }
			[Export] public VitalityComponent? Vitality { get; set; }
			[Export] public PackedScene? EnemyScene { get; set; }

			[ExportGroup("Spaziatura Piattaforme (Horizontal)")]
			[Export] public float MinHorizontalGap = 165f;
			[Export] public float MaxHorizontalGap = 295f;
			[Export] public float MaxStepUpHeight = 102f;
			[Export] public float MaxStepDownHeight = 150f;
			[Export(PropertyHint.Range, "0.0,1.0,0.05")] public float BranchRouteChance = 0.78f;
			[Export] public int StageSegments = 12;

			[ExportGroup("Torre Verticale (Doodle Jump)")]
			[Export] public float TowerWidth = 1450f;
			[Export] public float TowerHeight = 2600f;
			[Export] public float TowerMinGapY = 86f;
			[Export] public float TowerMaxGapY = 132f;
			[Export] public float TowerSpringJumpSpeed = 760f;

			[ExportGroup("Regole e Ricompense")]
			[Export] public float ExtraTimeDrainPerSecond = 1.1f;
			[Export] public float DeathRunTimeDrainPerSecond = 2.8f;
			[Export] public float FallPenalty = 6f;
			[Export] public float OrbTimeBonus = 4f;
			[Export] public float CrouchGateBonus = 1.5f;
			[Export] public float ClearBonus = 2.5f;
			[Export] public float DeathRunClearBonus = 6f;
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
			private Button? _copySeedButton;
			private Button? _menuReturnButton;
			private Label? _gameOverSynergiesLabel;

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
			private readonly Vector2[] _corruptedQuadBuffer = new Vector2[4];
			private Checkpoint[] _checkpoints = Array.Empty<Checkpoint>();

			private PlatformSkin _skin = new();
			private readonly List<TowerSlot> _towerSlots = new();

			private Node2D? _corruptedBoundaryVisual;
			private bool _hasCorruptedEndBoundary;
			private Vector2 _corruptedEndBoundaryLocalPos;
			private bool _corruptedEndIsCeiling;
			private bool _corruptedEndReverseLeft;

			private Node2D? _corruptedChaseWall;
			private Node2D? _corruptedChaseVisual;
			private float _corruptedChaseX;
			private float _corruptedChaseSpeed;
			private Node2D? _portalRoomRoot;
			private Node2D? _portalRoomPlatformVisual;
			private bool _inPortalRoom;
			private float _corruptionAnimTime;
			private float _portalRoomKillY;
			private Vector2 _portalRoomSafeSpawnLocal;

			private Vector2 _respawn;
			private Vector2 _bodyOffset;
			private float _halfHeight = 29f;
			private float _halfWidth = 14f;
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

			// ---- Ciclo di Vita Godot -------------------------------------------------------------------------------

			public override void _Ready()
			{
				ResetModeWeights();
				ResolveSiblings();
				ResolvePlayerShape();
				CreateMinimalBackdropAndHud();
				InitializeRoguelikeSystems();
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
					try { EventBus.Instance.OnVitalityDepleted -= HandleTimeUp; } catch { /* ignore */ }
				}

				CleanupRoguelikeSystems();
				ClearLevel();

				if (_backdropCanvas is not null && IsInstanceValid(_backdropCanvas))
				{
					_backdropCanvas.Draw -= DrawMinimalBackdrop;
				}

				if (_retryButton is not null && IsInstanceValid(_retryButton))
				{
					try { _retryButton.Pressed -= OnRetryPressed; } catch { /* ignore */ }
				}

				if (_copySeedButton is not null && IsInstanceValid(_copySeedButton))
				{
					try { _copySeedButton.Pressed -= OnCopySeedPressed; } catch { /* ignore */ }
				}

				if (_menuReturnButton is not null && IsInstanceValid(_menuReturnButton))
				{
					try { _menuReturnButton.Pressed -= OnReturnToMenuPressed; } catch { /* ignore */ }
				}

				if (_isGameOver && IsInsideTree())
				{
					GetTree().Paused = false;
				}
			}

			public override void _Process(double delta)
			{
				float dt = (float)delta;
				float worldDt = dt * (RunManager.Instance?.WorldTimeScale ?? 1.0f);

				if (_isGameOver)
				{
					if (_gameOverGraceTimer > 0f)
					{
						_gameOverGraceTimer -= dt;
					}

					return;
				}

				_corruptionAnimTime += dt;
				_backdropCanvas?.QueueRedraw();
				if (_corruptedBoundaryVisual is not null && IsInstanceValid(_corruptedBoundaryVisual))
				{
					_corruptedBoundaryVisual.QueueRedraw();
				}

				if (_corruptedChaseVisual is not null && IsInstanceValid(_corruptedChaseVisual))
				{
					_corruptedChaseVisual.QueueRedraw();
				}

				if (_portalRoomPlatformVisual is not null && IsInstanceValid(_portalRoomPlatformVisual))
				{
					_portalRoomPlatformVisual.QueueRedraw();
				}

				if (!_inGoalSafeZone)
				{
					_levelElapsed += dt;
					float activeDrain = _currentMode == StageMode.DeathRun
					? DeathRunTimeDrainPerSecond
					: ExtraTimeDrainPerSecond;

					if (!_transitioningLevel && activeDrain > 0f && Vitality is not null && IsInstanceValid(Vitality) && !Vitality.IsDecayPaused)
					{
						Vitality.ModifyVitality(-activeDrain * dt);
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
				UpdateNoHitHudBadge();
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
						case Key.F5:
							_nextRequestedMode = StageMode.BossArena;
							CallDeferred(MethodName.StartLevel);
							break;
						case Key.F6:
							_nextRequestedMode = StageMode.TreasureRoom;
							CallDeferred(MethodName.StartLevel);
							break;
						case Key.F7:
							_nextRequestedMode = StageMode.ContinuousRun;
							CallDeferred(MethodName.StartLevel);
							break;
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
				float worldDt = dt * (RunManager.Instance?.WorldTimeScale ?? 1.0f);

				if (_inPortalRoom)
				{
					if (Player.GlobalPosition.Y + _bodyOffset.Y > _portalRoomKillY && _portalRoomRoot is not null && IsInstanceValid(_portalRoomRoot))
					{
						Vector2 safeStart = _portalRoomRoot.GlobalPosition + _portalRoomSafeSpawnLocal;
						PlacePlayer(safeStart, 1f);
					}

					return;
				}

				UpdateMovingPlatforms(worldDt);
				UpdateBlinkPlatforms(worldDt);
				UpdateCrumblePlatforms(worldDt);
				UpdateSpringPads(dt);
				UpdateSurfaces();
				UpdateLasers(worldDt);
				UpdateTrackSaws(worldDt);
				UpdateSpikes(worldDt);
				UpdateBoostRings(dt);
				UpdateCorruptedChaseWall(worldDt);
				UpdateCombatArena(dt);
				UpdateExtraHazards(worldDt);

				if (CheckCorruptedEndBoundaryTrigger())
				{
					return;
				}

				if (_currentMode == StageMode.VerticalTower)
				{
					HandleTowerWrapAndAbyss();
					if (Player.IsOnFloor())
					{
						UpdateCheckpoint();
					}
				}
				else if (_currentMode is StageMode.StandardMultiPath or StageMode.ReverseRun or StageMode.ContinuousRun && Player.IsOnFloor())
				{
					UpdateCheckpoint();
				}

				if (Player.GlobalPosition.Y + _bodyOffset.Y > _killGlobalY)
				{
					HandleVoidFall();
				}
			}

			// ---- Avvio e Transizione Livello -----------------------------------------------------------------------

			public void StartLevel()
			{
				_transitioningLevel = false;
				_inPortalRoom = false;
				_bossActive = false;
				_combatArenaActive = false;
				_chestsSpawnedThisLevel = 0;
				if (_bossHudRoot is not null)
				{
					_bossHudRoot.Visible = false;
				}

				_levelNumber++;
				_currentMode = (_levelNumber > 1 && _levelNumber % 3 == 0)
					? StageMode.BossArena
					: _nextRequestedMode;
				_currentSeed = NextSeed();

				var rng = new Xorshift64(_currentSeed ^ 0xD1B54A32D192ED03UL);
				_palette = _currentMode switch
				{
					StageMode.DeathRun or StageMode.LaserChase or StageMode.BossArena => new MinimalPalette(
						_currentMode == StageMode.BossArena ? "VOID // ARCONTE" : "CRIMSON // DEATH RUN",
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
																												 StageMode.ContinuousRun => new MinimalPalette(
																													 "CONTINUUM // RIDGE",
																		   new Color("#0a0d0c"),
																																							   new Color(0.31f, 0.95f, 0.61f, 0.036f),
																																							   new Color("#131b18"),
																																							   new Color("#23332d"),
																																							   PortalColorContinuous,
																		   new Color("#ff4757"),
																																							   "02_graphite_mint"),
																																							   _ => Palettes[rng.RangeInt(0, Palettes.Length)]
				};

				_activeTwist = _currentMode == StageMode.BossArena ? BiomeTwist.None : ResolveBiomeTwist();
				LoadBackdropTextures();
				LoadPlatformSkin();
				ClearLevel();

				_container = new Node2D { Name = "StageRoot" };
				AddChild(_container);
				if (Player is CharacterBody2d pb)
				{
					pb.SetProjectileContainer(_container);
				}

				_levelElapsed = 0f;
				_lastDisplayedTenths = -1;
				_lastBackdropCamPos = new Vector2(float.NaN, float.NaN);

				if (Vitality is not null && IsInstanceValid(Vitality))
				{
					Vitality.IsDecayPaused = false;
				}

				switch (_currentMode)
				{
					case StageMode.BossArena:
						BuildBossArenaStage(ref rng);
						break;
					case StageMode.CombatArena:
						BuildCombatArenaStage(ref rng);
						break;
					case StageMode.Sanctuary:
						BuildSanctuaryStage(ref rng);
						break;
					case StageMode.TreasureRoom:
						BuildTreasureRoomStage(ref rng);
						break;
					case StageMode.MerchantRoom:
						BuildMerchantRoomStage(ref rng);
						break;
					case StageMode.VerticalTower:
						BuildVerticalTowerStage(ref rng);
						break;
					case StageMode.ContinuousRun:
						BuildContinuousFloorStage(ref rng);
						break;
					default:
						bool isReverse = _currentMode == StageMode.ReverseRun;
						bool isDeathRun = _currentMode is StageMode.DeathRun or StageMode.LaserChase;
						BuildHorizontalMultiPathStage(ref rng, isDeathRun, isReverse);
						break;
				}

				SpawnBiomeAmbientParticles();

				ApplyBiomePhysicsToPlayer();
				SetupExtraHazards(ref rng);

				if (_currentMode == StageMode.LaserChase)
				{
					SpawnCorruptedChaseWall();
				}

				ShowStageBanner();
				UpdateStaticHudLabels();
				UpdateTimerHudIfChanged();
				_backdropCanvas?.QueueRedraw();
				UpdateAdaptiveMusicForStage();
				OpenStarterDraftIfNeeded();
			}

			private void UpdateAdaptiveMusicForStage()
			{
				MusicContext ctx = _currentMode switch
				{
					StageMode.BossArena => MusicContext.BossFight,
					StageMode.CombatArena => MusicContext.Combat,
					StageMode.DeathRun or StageMode.LaserChase => MusicContext.DeathRun,
					StageMode.VerticalTower => MusicContext.VerticalTower,
					StageMode.ReverseRun => MusicContext.ReverseRun,
					StageMode.Sanctuary or StageMode.TreasureRoom or StageMode.MerchantRoom => MusicContext.Calm,
					_ => MusicContext.Exploration
				};
				float vitRatio = Vitality is not null && IsInstanceValid(Vitality)
					? Vitality.CurrentVitality / Mathf.Max(1f, RunManager.Instance?.MaxVitality ?? 100f)
					: 1.0f;
				SoundManager.Instance?.SetMusicContext(ctx, vitRatio);
			}

			private void StartLevelWithMode(StageMode mode)
			{
				if (_transitioningLevel || _isGameOver)
				{
					return;
				}

				SoundManager.Instance?.PlayPortal();
				AdjustModeWeightsOnSelection(mode, 0.65f, 0.18f);

				_transitioningLevel = true;
				_nextRequestedMode = mode;
				EventBus.Instance?.EmitRoomCleared();

				float bonus = _currentMode switch
				{
					StageMode.LaserChase => DeathRunClearBonus + 2f,
					StageMode.DeathRun => DeathRunClearBonus,
					StageMode.CombatArena => ClearBonus + 4f,
					StageMode.ContinuousRun => ClearBonus + 2f,
					StageMode.Sanctuary => 0f,
					_ => ClearBonus
				};

				if (bonus > 0f && Vitality is not null && IsInstanceValid(Vitality))
				{
					Vitality.ModifyVitality(bonus);
					ShowToast($"+{bonus:0}s COMPLETATO!", _palette.Accent);
				}

				TriggerCameraShake(4.0f, 0.16f);
				CallDeferred(MethodName.StartLevel);
			}

			// ---- Modalita' 6: Corsa Continua -----------------------------------------------------------------------

			private void BuildContinuousFloorStage(ref Xorshift64 rng)
			{
				var checkpoints = new List<Checkpoint>();
				const float dir = 1f;

				const float startX = 0f;
				const float startY = 0f;
				const float startFloorWidth = 680f;
				CreateContinuousFloorSegment(startX, startY, startFloorWidth, _palette.Accent, 0);
				_respawn = ToGlobal(new Vector2(startX, startY - PlatformThickness * 0.5f));
				PlacePlayer(_respawn, dir);

				PopulateContinuousObstacles(startX + dir * 200f, startY, 240f, dir, ref rng);

				float cursorX = startX + dir * (startFloorWidth * 0.5f);
				float currentY = startY;
				float minY = startY - 380f;
				float maxY = startY + 320f;

				const int tracts = 12;

				for (int i = 0; i < tracts; i++)
				{
					bool isLongDetachedTract = i > 0 && rng.NextFloat() < 0.38f;
					bool hasGap = isLongDetachedTract || i == 0 || rng.NextFloat() < 0.72f;

					float gap = 0f;
					float deltaY = 0f;

					if (hasGap)
					{
						float heightRoll = rng.NextFloat();
						if (heightRoll < 0.44f)
						{
							deltaY = -rng.Range(45f, 125f);
						}
						else if (heightRoll < 0.86f)
						{
							deltaY = rng.Range(48f, 145f);
						}
						else
						{
							deltaY = rng.Range(-22f, 22f);
						}
					}
					else
					{
						deltaY = rng.NextFloat() < 0.30f ? rng.Range(24f, 44f) : 0f;
					}

					float nextY = Mathf.Clamp(currentY + deltaY, minY, maxY);
					float actualDeltaY = nextY - currentY;

					if (hasGap && Mathf.Abs(actualDeltaY) < 18f && (Mathf.IsEqualApprox(nextY, minY) || Mathf.IsEqualApprox(nextY, maxY)))
					{
						deltaY = Mathf.IsEqualApprox(nextY, minY) ? rng.Range(65f, 125f) : -rng.Range(65f, 125f);
						nextY = Mathf.Clamp(currentY + deltaY, minY, maxY);
						actualDeltaY = nextY - currentY;
					}

					if (hasGap)
					{
						if (isLongDetachedTract)
						{
							gap = rng.Range(320f, 460f);
							float padX = cursorX - dir * 28f;
							float launchSpeed = Mathf.Clamp(720f + Mathf.Max(0f, -actualDeltaY) * 1.2f, 730f, 860f);
							SpawnSpringPad(padX, currentY - PlatformThickness * 0.5f, launchSpeed, wideAndBoosted: true);
							float arcPeakY = Mathf.Min(currentY, nextY) - 110f;
							SpawnOrbArc(padX + dir * (gap * 0.52f), arcPeakY, dir);
						}
						else if (actualDeltaY < -44f)
						{
							gap = rng.Range(235f, 325f);
							float padX = cursorX - dir * 28f;
							float launchSpeed = Mathf.Clamp(690f + Mathf.Abs(actualDeltaY) * 1.15f, 720f, 840f);
							SpawnSpringPad(padX, currentY - PlatformThickness * 0.5f, launchSpeed, wideAndBoosted: true);
							SpawnOrbArc(padX + dir * (gap * 0.55f), nextY - 58f, dir);
						}
						else if (actualDeltaY < -18f)
						{
							gap = rng.Range(210f, 285f);
							SpawnOrbArc(cursorX + dir * (gap * 0.5f), nextY - 46f, dir);
						}
						else if (actualDeltaY > 40f)
						{
							gap = rng.Range(255f, 395f);
							SpawnOrbArc(cursorX + dir * (gap * 0.45f), Mathf.Lerp(currentY, nextY, 0.35f) - 42f, dir);
						}
						else
						{
							gap = rng.Range(225f, 365f);
							if (gap >= 300f)
							{
								if (rng.NextFloat() < 0.65f)
								{
									float padX = cursorX - dir * 28f;
									SpawnSpringPad(padX, currentY - PlatformThickness * 0.5f, 725f, wideAndBoosted: true);
									SpawnOrbArc(padX + dir * (gap * 0.52f), currentY - 125f, dir);
								}
								else
								{
									SpawnBoostRing(
										new Vector2(cursorX + dir * (gap * 0.5f), currentY - 46f),
												   new Vector2(dir * 540f, -400f),
												   preserveMomentum: true);
								}
							}
							else
							{
								SpawnOrb(new Vector2(cursorX + dir * (gap * 0.5f), currentY - 54f));
							}
						}
					}

					currentY = nextY;
					float floorWidth = isLongDetachedTract
					? rng.Range(1150f, 1650f)
					: rng.Range(520f, 860f);
					float floorCenterX = cursorX + dir * (gap + floorWidth * 0.5f);

					int specialSurface = rng.NextFloat() < 0.22f ? rng.RangeInt(1, 4) : 0;
					Color topCol = specialSurface switch
					{
						1 => new Color("#7ce8ff"),
						2 => new Color("#4ef29b"),
						3 => new Color("#b86bff"),
						_ => _palette.Accent
					};

					CreateContinuousFloorSegment(floorCenterX, currentY, floorWidth, topCol, specialSurface);

					if (i % 4 == 3)
					{
						float safeZoneWidth = 190f;
						float safeX = floorCenterX - dir * (floorWidth * 0.5f - safeZoneWidth * 0.5f);
						AddCheckpointFromPlatform(checkpoints, safeX, currentY, safeZoneWidth);

						float obstacleSpan = floorWidth - safeZoneWidth - 60f;
						float obstacleCenterX = floorCenterX + dir * (safeZoneWidth * 0.5f);
						PopulateContinuousObstacles(obstacleCenterX, currentY, obstacleSpan, dir, ref rng);
					}
					else
					{
						PopulateContinuousObstacles(floorCenterX, currentY, floorWidth, dir, ref rng);
					}

					cursorX = floorCenterX + dir * (floorWidth * 0.5f);
				}

				const float runwayWidth = 520f;
				float runwayCenterX = cursorX + dir * (runwayWidth * 0.5f);
				CreateContinuousFloorSegment(runwayCenterX, currentY, runwayWidth, _palette.Accent, 0);

				float boundaryX = runwayCenterX + dir * (runwayWidth * 0.5f + 35f);
				SpawnCorruptedEndBoundary(new Vector2(boundaryX, currentY - 120f), horizontalCeiling: false, reverseLeft: false);

				_checkpoints = checkpoints.ToArray();
				_killGlobalY = ToGlobal(new Vector2(0f, maxY + 340f)).Y;

				SetupCameraForHorizontalStage();
			}

			private void CreateContinuousFloorSegment(float x, float y, float width, Color accentColor, int surfaceType)
			{
				CreateStaticPlatform(x, y, width, accentColor, false, surfaceType);
				if (_container is null)
				{
					return;
				}

				const float underfillDepth = 520f;
				var underfill = new Node2D
				{
					Position = new Vector2(x, y + PlatformThickness * 0.5f),
					ZIndex = -2
				};

				Color fillCol = _palette.PlatformFill.Darkened(0.28f);
				Color sideBorder = new(_palette.PlatformBorder, 0.55f);
				underfill.Draw += () =>
				{
					float hw = Mathf.Round(width * 0.5f);
					underfill.DrawRect(new Rect2(-hw, 0f, hw * 2f, underfillDepth), fillCol);
					underfill.DrawLine(new Vector2(-hw, 0f), new Vector2(-hw, underfillDepth), sideBorder, 1f);
					underfill.DrawLine(new Vector2(hw, 0f), new Vector2(hw, underfillDepth), sideBorder, 1f);
				};

				_container.AddChild(underfill);
				underfill.QueueRedraw();
			}

			private void SpawnOrbArc(float peakX, float peakY, float dir)
			{
				SpawnOrb(new Vector2(peakX - dir * 48f, peakY + 24f));
				SpawnOrb(new Vector2(peakX, peakY));
				SpawnOrb(new Vector2(peakX + dir * 48f, peakY + 24f));
			}

			private void PopulateContinuousObstacles(
				float platX,
				float platY,
				float width,
				float dir,
				ref Xorshift64 rng)
			{
				float usableWidth = width - 110f;
				if (usableWidth < 150f)
				{
					return;
				}

				int slots = Mathf.Max(1, Mathf.FloorToInt(usableWidth / 300f));
				float slotWidth = usableWidth / slots;
				float leftStart = platX - usableWidth * 0.5f;
				int lastKind = -1;

				for (int s = 0; s < slots; s++)
				{
					if (rng.NextFloat() < 0.28f)
					{
						lastKind = -1;
						continue;
					}

					float slotCenterX = leftStart + slotWidth * (s + 0.5f);
					lastKind = SpawnContinuousSlotObstacle(slotCenterX, platY, slotWidth, dir, lastKind, ref rng);
				}
			}

			private int SpawnContinuousSlotObstacle(
				float slotX,
				float platY,
				float slotWidth,
				float dir,
				int lastKind,
				ref Xorshift64 rng)
			{
				float surfaceY = platY - PlatformThickness * 0.5f;

				if (rng.NextFloat() < 0.35f && TrySpawnExtraObstacle(slotX, platY, slotWidth, false, false, dir, ref rng))
				{
					return 9;
				}

				float roll = rng.NextFloat();

				if (lastKind != 1 && slotWidth >= 145f && roll < 0.24f)
				{
					SpawnCrouchGate(slotX, surfaceY, wideClearance: true);
					SpawnOrb(new Vector2(slotX + dir * 38f, surfaceY - 18f));
					return 1;
				}

				if (lastKind != 2 && slotWidth >= 175f && roll < 0.45f)
				{
					SpawnTrackSaw(slotX, surfaceY - 18f, Mathf.Min(105f, slotWidth * 0.28f), 17f, 2.2f, rng.Range(0f, Mathf.Tau));
					return 2;
				}

				if (lastKind != 3 && roll < 0.66f)
				{
					SpawnPulseLaser(slotX, surfaceY, 108f, rng.Range(0f, 2f), 2.5f);
					return 3;
				}

				if (lastKind != 4 && slotWidth >= 145f && roll < 0.86f)
				{
					SpawnRetractableSpikes(slotX, surfaceY, Mathf.Min(100f, slotWidth * 0.38f), rng.Range(0f, 2f), largeSpikes: true);
					return 4;
				}

				if (slotWidth >= 175f)
				{
					SpawnEnemyOnPlatform(slotX, surfaceY, slotWidth);
					return 5;
				}

				SpawnPulseLaser(slotX, surfaceY, 108f, rng.Range(0f, 2f), 2.5f);
				return 3;
			}

			// ---- Modalita' 1, 2, 3, 5: Percorsi Orizzontali --------------------------------------------------------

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
				float charSpeedScale = CarmineGame.Resources.CharacterArchetype.Get(RunManager.Instance?.ActiveCharacter ?? CarmineGame.Resources.CharacterId.Vector).MoveSpeedScale;
				float safeSpeedFactor = Mathf.Clamp(charSpeedScale, 0.80f, 1.05f);
				float gapScale = (isDeathRun ? 1.24f : 1.15f) * safeSpeedFactor;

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
							float gap = rng.Range(MinHorizontalGap * 1.22f, MaxHorizontalGap * 1.28f);
							float width = rng.Range(350f, 540f);
							upperY = Mathf.Clamp(upperY + rng.Range(-70f, 65f), minY - 140f, mainY - 45f);
							float platX = upperX + dir * (gap + width * 0.5f);

							if (gap > 235f)
							{
								SpawnBoostRing(new Vector2(upperX + dir * (gap * 0.5f), upperY - 36f), new Vector2(dir * 490f, -395f));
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
								bool oneWayUpper = s > 0 && rng.NextFloat() < 0.45f;
								CreateStaticPlatform(platX, upperY, width, _palette.Accent, oneWayUpper);
								PopulatePlatformObstacles(platX, upperY, width, isDeathRun, false, dir, ref rng);
							}

							upperX = platX + dir * (width * 0.5f);
						}

						for (int s = 0; s < branchSteps; s++)
						{
							float gap = rng.Range(MinHorizontalGap * 1.15f, MaxHorizontalGap * 1.20f);
							float width = rng.Range(540f, 820f);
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
							if (s == 0 && rng.NextFloat() < 0.65f)
							{
								SpawnShardCluster(new Vector2(platX, lowerY - PlatformThickness * 0.5f - 18f), 3);
							}
							else if (s == branchSteps - 1)
							{
								TrySpawnRelicChest(platX, lowerY - PlatformThickness * 0.5f, ref rng);
							}

							lowerX = platX + dir * (width * 0.5f);
						}

						float furtherEdge = isReverse ? Mathf.Min(upperX, lowerX) : Mathf.Max(upperX, lowerX);
						cursorX = furtherEdge + dir * rng.Range(165f, 225f);

						const float hubWidth = 460f;
						float hubX = cursorX + dir * (hubWidth * 0.5f);
						CreateStaticPlatform(hubX, mainY, hubWidth, _palette.Accent, false);
						AddCheckpointFromPlatform(checkpoints, hubX, mainY, hubWidth);
						cursorX = hubX + dir * (hubWidth * 0.5f);
					}
					else
					{
						float gap = rng.Range(MinHorizontalGap * gapScale, MaxHorizontalGap * gapScale);
						float width = rng.Range(500f, 800f);
						float deltaY = rng.Range(-MaxStepUpHeight, MaxStepDownHeight);
						mainY = Mathf.Clamp(mainY + deltaY, minY, maxY);
						float platX = cursorX + dir * (gap + width * 0.5f);

						if (gap > 235f)
						{
							SpawnBoostRing(new Vector2(cursorX + dir * (gap * 0.5f), mainY - 38f), new Vector2(dir * 490f, -395f));
						}

						float roll = rng.NextFloat();
						if (i > 0 && i % 4 == 1 && !isDeathRun && rng.NextFloat() < 0.65f)
						{
							cursorX = BuildTerracedStepsSetPiece(cursorX, ref mainY, dir, ref rng);
							continue;
						}
						else if (i > 0 && i % 4 == 2 && rng.NextFloat() < 0.62f)
						{
							cursorX = BuildWallJumpShaftSetPiece(cursorX, ref mainY, dir, isDeathRun, ref rng);
							continue;
						}
						else if (i > 0 && i % 4 == 3 && rng.NextFloat() < 0.58f)
						{
							cursorX = BuildTunnelOrBridgeSetPiece(cursorX, ref mainY, dir, isDeathRun, ref rng);
							continue;
						}
						else if (roll < 0.12f && i > 0)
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

				const float runwayWidth = 420f;
				float runwayGap = rng.Range(145f, 185f);
				float runwayCenterX = cursorX + dir * (runwayGap + runwayWidth * 0.5f);
				CreateStaticPlatform(runwayCenterX, mainY, runwayWidth, _palette.Accent, false);

				float boundaryX = runwayCenterX + dir * (runwayWidth * 0.5f + 35f);
				SpawnCorruptedEndBoundary(new Vector2(boundaryX, mainY - 120f), horizontalCeiling: false, reverseLeft: isReverse);

				SpawnSecretAlcoveAndSwitch(runwayCenterX - dir * 120f, mainY, dir, ref rng);

				_checkpoints = isDeathRun ? Array.Empty<Checkpoint>() : checkpoints.ToArray();
				_killGlobalY = ToGlobal(new Vector2(0f, maxY + 300f)).Y;

				SetupCameraForHorizontalStage();
			}

			// ---- Modalita' 4: Torre Verticale ----------------------------------------------------------------------

			private void BuildVerticalTowerStage(ref Xorshift64 rng)
			{
				var checkpoints = new List<Checkpoint>();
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
				float nextCheckpointY = -750f;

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

					bool isCheckpointStep = !isNearSummit && currentY <= nextCheckpointY;
					if (isCheckpointStep)
					{
						nextCheckpointY -= 750f;
						roll = 1.0f;
					}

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
						CreateStaticPlatform(x, currentY, width, _palette.Accent, !isCheckpointStep);
						if (isCheckpointStep)
						{
							AddCheckpointFromPlatform(checkpoints, x, currentY, width);
						}

						if (!isNearSummit && !isCheckpointStep && rng.NextFloat() < 0.24f)
						{
							SpawnSpringPad(x, currentY - OneWayThickness * 0.5f, TowerSpringJumpSpeed);
						}
						else if (!isCheckpointStep)
						{
							TrySpawnTowerHazard(x, currentY, width, ref rng);
							if (rng.NextFloat() < 0.16f)
							{
								SpawnOrb(new Vector2(x + rng.Range(-width * 0.25f, width * 0.25f), currentY - OneWayThickness * 0.5f - 18f));
							}
						}

						if (!isNearSummit && stepIndex % 4 == 2 && width >= 280f)
						{
							float pillarSide = x > 0f ? -1f : 1f;
							float pillarX = Mathf.Clamp(x + pillarSide * 195f, -wallLimit + 24f, wallLimit - 24f);
							CreateArenaWall(pillarX, currentY - 36f, 22f, 130f);
						}
					}

					bool needSafetyAlt = roll < 0.30f || (stepIndex % 2 == 0 && rng.NextFloat() < 0.78f);
					if (needSafetyAlt)
					{
						TryPlaceTowerAlternative(ref rng, x, mainLeft, mainRight, currentY, wallLimit);
					}
				}

				float summitY = targetTopY;
				SpawnCorruptedEndBoundary(new Vector2(0f, summitY - 40f), horizontalCeiling: true, reverseLeft: false);
				DrawTowerGuides(halfW, summitY);

				_checkpoints = checkpoints.ToArray();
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

			private void RegisterTowerSlot(float left, float right, float y) => _towerSlots.Add(new TowerSlot(left, right, y));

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

			// ---- Muro Inseguitore (Void Chase) ---------------------------------------------------------------------

			private void SpawnCorruptedChaseWall()
			{
				if (_container is null)
				{
					return;
				}

				foreach (Node child in _container.GetChildren())
				{
					if (child is Node2D n && n.Name.ToString().Contains("Laser", StringComparison.OrdinalIgnoreCase))
					{
						n.Visible = false;
						n.SetProcess(false);
						n.SetPhysicsProcess(false);
						if (n is Area2D a)
						{
							a.Monitoring = false;
						}
					}
				}

				_corruptedChaseX = -560f;
				_corruptedChaseSpeed = 248f + Mathf.Min(90f, _levelNumber * 7f);

				_corruptedChaseWall = new Node2D
				{
					Name = "CorruptedChaseWall",
					Position = new Vector2(_corruptedChaseX, 0f),
					ZIndex = 16
				};

				var visual = new Node2D { Name = "ChaseVoidVisual" };
				visual.Draw += () => DrawCorruptedChaseWall(visual);
				_corruptedChaseWall.AddChild(visual);
				_corruptedChaseVisual = visual;

				var particles = new CpuParticles2D
				{
					Position = Vector2.Zero,
					Amount = 68,
					Lifetime = 1.4f,
					Preprocess = 0.7f,
					Randomness = 0.75f,
					EmissionShape = CpuParticles2D.EmissionShapeEnum.Rectangle,
					EmissionRectExtents = new Vector2(14f, 720f),
					Direction = new Vector2(1f, -0.1f),
					Spread = 36f,
					InitialVelocityMin = 40f,
					InitialVelocityMax = 135f,
					Gravity = new Vector2(0f, -12f),
					DampingMin = 15f,
					DampingMax = 35f,
					ScaleAmountMin = 3.5f,
					ScaleAmountMax = 8.5f,
					Color = new Color(0.01f, 0.01f, 0.018f, 0.95f)
				};
				_corruptedChaseWall.AddChild(particles);

				_container.AddChild(_corruptedChaseWall);
			}

			private void UpdateCorruptedChaseWall(float dt)
			{
				if (_currentMode != StageMode.LaserChase || _corruptedChaseWall is null || !IsInstanceValid(_corruptedChaseWall) || Player is null)
				{
					return;
				}

				float playerLocalX = ToLocal(Player.GlobalPosition).X;
				float distance = playerLocalX - _corruptedChaseX;

				float catchupBonus = distance > 620f ? (distance - 620f) * 0.45f : 0f;
				_corruptedChaseX += (_corruptedChaseSpeed + catchupBonus) * dt;

				float camY = _camera is not null && IsInstanceValid(_camera)
				? ToLocal(_camera.GetScreenCenterPosition()).Y
				: ToLocal(Player.GlobalPosition).Y;
				_corruptedChaseWall.Position = new Vector2(_corruptedChaseX, camY);

				if (playerLocalX <= _corruptedChaseX + 10f)
				{
					ShowToast("INGHIOTTITO DALLA CORRUZIONE!", PortalColorDeathRun);
					TriggerCameraShake(10f, 0.35f);
					if (Vitality is not null && IsInstanceValid(Vitality) && Vitality.CurrentVitality > 0f)
					{
						Vitality.ModifyVitality(-9999f);
					}
					else
					{
						CallDeferred(MethodName.ShowGameOver);
					}
				}
			}

			private void DrawCorruptedChaseWall(Node2D canvas)
			{
				const float voidDepth = 2800f;
				const float halfHeight = 1600f;
				canvas.DrawRect(new Rect2(-voidDepth, -halfHeight, voidDepth, halfHeight * 2f), VoidBlack);

				const float step = 24f;
				for (float y = -halfHeight; y < halfHeight; y += step)
				{
					int idx = Mathf.FloorToInt((y + halfHeight) / step);
					float jag1 = Mathf.Max(2f, HashNoise(idx * 29 + 13) * 44f + Mathf.Sin(_corruptionAnimTime * 7.5f + idx * 1.9f) * 5.5f);
					float jag2 = Mathf.Max(2f, HashNoise((idx + 1) * 29 + 13) * 44f + Mathf.Sin(_corruptionAnimTime * 7.5f + (idx + 1) * 1.9f) * 5.5f);

					_corruptedQuadBuffer[0] = new Vector2(-4f, y);
					_corruptedQuadBuffer[1] = new Vector2(jag1, y);
					_corruptedQuadBuffer[2] = new Vector2(jag2, y + step);
					_corruptedQuadBuffer[3] = new Vector2(-4f, y + step);

					canvas.DrawColoredPolygon(_corruptedQuadBuffer, VoidBlack);
					canvas.DrawLine(new Vector2(jag1 + 3f, y), new Vector2(jag2 + 3f, y + step), VoidAuraSmoke, 6f);
					canvas.DrawLine(new Vector2(jag1, y), new Vector2(jag2, y + step), VoidRimDark, 2f);
				}
			}

			// ---- Bordo Corrotto Finale e Stanza Portali -------------------------------------------------------------

			private void SpawnCorruptedEndBoundary(Vector2 localPos, bool horizontalCeiling, bool reverseLeft)
			{
				if (_container is null)
				{
					return;
				}

				_hasCorruptedEndBoundary = true;
				_corruptedEndBoundaryLocalPos = localPos;
				_corruptedEndIsCeiling = horizontalCeiling;
				_corruptedEndReverseLeft = reverseLeft;

				// Hitbox sottile e aderente al disegno visivo:
				// - Orizzontale: 80px di spessore sull'asse X, estesa verticalmente verso l'alto e verso l'abisso
				// - Torre Verticale: 60px di spessore sull'asse Y centrata sul soffitto visivo
				Vector2 colliderOffset = horizontalCeiling
				? new Vector2(0f, -22f)
				: new Vector2(reverseLeft ? -28f : 28f, 400f);

				var area = new Area2D
				{
					Name = "CorruptedEndBoundary",
					Position = localPos,
					CollisionLayer = 0,
					CollisionMask = uint.MaxValue,
					Monitorable = false
				};

				var shape = new CollisionShape2D
				{
					Position = colliderOffset,
					Shape = horizontalCeiling
					? new RectangleShape2D { Size = new Vector2(TowerWidth + 160f, 60f) }
					: new RectangleShape2D { Size = new Vector2(80f, 3600f) }
				};
				area.AddChild(shape);

				var visual = new Node2D { Name = "CorruptedBoundaryVisual", ZIndex = 14 };
				visual.Draw += () => DrawCorruptedBoundary(visual, horizontalCeiling, reverseLeft);
				area.AddChild(visual);
				_corruptedBoundaryVisual = visual;

				var particles = new CpuParticles2D
				{
					Position = Vector2.Zero,
					Amount = 55,
					Lifetime = 1.6f,
					Preprocess = 0.8f,
					Randomness = 0.65f,
					EmissionShape = CpuParticles2D.EmissionShapeEnum.Rectangle,
					EmissionRectExtents = horizontalCeiling
					? new Vector2(TowerWidth * 0.5f + 60f, 10f)
					: new Vector2(10f, 650f),
					Direction = horizontalCeiling
					? new Vector2(0f, 1f)
					: new Vector2(reverseLeft ? 1f : -1f, -0.15f),
					Spread = 32f,
					InitialVelocityMin = 24f,
					InitialVelocityMax = 88f,
					Gravity = new Vector2(0f, -14f),
					DampingMin = 12f,
					DampingMax = 28f,
					ScaleAmountMin = 3.0f,
					ScaleAmountMax = 7.5f,
					Color = new Color(0.01f, 0.01f, 0.018f, 0.94f),
					ZIndex = 15
				};
				area.AddChild(particles);

				_container.AddChild(area);

				BindSensor(area, body =>
				{
					if (ReferenceEquals(body, Player) && !_inPortalRoom && !_transitioningLevel && !_isGameOver)
					{
						CallDeferred(MethodName.EnterPortalChoiceRoom, horizontalCeiling, reverseLeft);
					}
				});
			}

			private bool CheckCorruptedEndBoundaryTrigger()
			{
				if (!_hasCorruptedEndBoundary || Player is null || _inPortalRoom || _transitioningLevel || _isGameOver)
				{
					return false;
				}

				Vector2 playerLocalCenter = ToLocal(Player.GlobalPosition) + _bodyOffset;

				bool crossed;
				if (_corruptedEndIsCeiling)
				{
					// Scatta solo quando la testa del giocatore raggiunge il bordo inferiore del soffitto corrotto
					float ceilingBottomY = _corruptedEndBoundaryLocalPos.Y + 8f;
					crossed = playerLocalCenter.Y - _halfHeight <= ceilingBottomY;
				}
				else if (_corruptedEndReverseLeft)
				{
					// Scatta quando il lato sinistro del giocatore tocca il fronte del muro nero
					float wallFrontX = _corruptedEndBoundaryLocalPos.X + 8f;
					crossed = playerLocalCenter.X - _halfWidth <= wallFrontX;
				}
				else
				{
					// Scatta quando il lato destro del giocatore tocca il fronte del muro nero
					float wallFrontX = _corruptedEndBoundaryLocalPos.X - 8f;
					crossed = playerLocalCenter.X + _halfWidth >= wallFrontX;
				}

				if (!crossed)
				{
					return false;
				}

				EnterPortalChoiceRoom(_corruptedEndIsCeiling, _corruptedEndReverseLeft);
				return true;
			}

			private void DrawCorruptedBoundary(Node2D canvas, bool horizontalCeiling, bool reverseLeft)
			{
				if (horizontalCeiling)
				{
					float halfSpan = TowerWidth * 0.5f + 180f;
					canvas.DrawRect(new Rect2(-halfSpan, -420f, halfSpan * 2f, 412f), VoidBlack);

					const float step = 28f;
					for (float x = -halfSpan; x < halfSpan; x += step)
					{
						int idx = Mathf.FloorToInt((x + halfSpan) / step);
						float jag1 = Mathf.Max(2f, HashNoise(idx * 17 + 3) * 34f + Mathf.Sin(_corruptionAnimTime * 5.5f + idx * 1.3f) * 3.5f);
						float jag2 = Mathf.Max(2f, HashNoise((idx + 1) * 17 + 3) * 34f + Mathf.Sin(_corruptionAnimTime * 5.5f + (idx + 1) * 1.3f) * 3.5f);

						_corruptedQuadBuffer[0] = new Vector2(x, -12f);
						_corruptedQuadBuffer[1] = new Vector2(x + step, -12f);
						_corruptedQuadBuffer[2] = new Vector2(x + step, jag2);
						_corruptedQuadBuffer[3] = new Vector2(x, jag1);

						canvas.DrawColoredPolygon(_corruptedQuadBuffer, VoidBlack);
						canvas.DrawLine(new Vector2(x, jag1 + 3f), new Vector2(x + step, jag2 + 3f), VoidAuraSmoke, 5f);
						canvas.DrawLine(new Vector2(x, jag1), new Vector2(x + step, jag2), VoidRimDark, 2f);
					}
				}
				else
				{
					float dir = reverseLeft ? -1f : 1f;
					float voidX = reverseLeft ? -480f : 0f;

					canvas.DrawRect(new Rect2(voidX, -1400f, 480f, 2800f), VoidBlack);

					const float step = 26f;
					for (float y = -1380f; y < 1380f; y += step)
					{
						int idx = Mathf.FloorToInt((y + 1380f) / step);
						float mag1 = Mathf.Max(2f, HashNoise(idx * 23 + 7) * 38f + Mathf.Sin(_corruptionAnimTime * 6.0f + idx * 1.7f) * 4f);
						float mag2 = Mathf.Max(2f, HashNoise((idx + 1) * 23 + 7) * 38f + Mathf.Sin(_corruptionAnimTime * 6.0f + (idx + 1) * 1.7f) * 4f);
						float jag1 = mag1 * (-dir);
						float jag2 = mag2 * (-dir);
						float baseX = dir * 4f;

						if (reverseLeft)
						{
							_corruptedQuadBuffer[0] = new Vector2(baseX, y);
							_corruptedQuadBuffer[1] = new Vector2(jag1, y);
							_corruptedQuadBuffer[2] = new Vector2(jag2, y + step);
							_corruptedQuadBuffer[3] = new Vector2(baseX, y + step);
						}
						else
						{
							_corruptedQuadBuffer[0] = new Vector2(jag1, y);
							_corruptedQuadBuffer[1] = new Vector2(baseX, y);
							_corruptedQuadBuffer[2] = new Vector2(baseX, y + step);
							_corruptedQuadBuffer[3] = new Vector2(jag2, y + step);
						}

						canvas.DrawColoredPolygon(_corruptedQuadBuffer, VoidBlack);
						canvas.DrawLine(new Vector2(jag1 - dir * 3f, y), new Vector2(jag2 - dir * 3f, y + step), VoidAuraSmoke, 5.5f);
						canvas.DrawLine(new Vector2(jag1, y), new Vector2(jag2, y + step), VoidRimDark, 2f);
					}
				}
			}

			private static float HashNoise(int n)
			{
				uint x = (uint)n;
				x ^= x << 13;
				x ^= x >> 17;
				x ^= x << 5;
				return (x & 0xFFFFu) / 65535f;
			}

			private void EnterPortalChoiceRoom(bool enteredFromCeiling, bool enteredFromLeft)
			{
				if (_inPortalRoom || Player is null || _container is null || _transitioningLevel || _isGameOver)
				{
					return;
				}

				_inPortalRoom = true;
				_inGoalSafeZone = true;

				if (_corruptedChaseWall is not null && IsInstanceValid(_corruptedChaseWall))
				{
					_corruptedChaseWall.Visible = false;
				}

				Vector2 preservedVelocity = Player.Velocity;

				if (Vitality is not null && IsInstanceValid(Vitality))
				{
					Vitality.IsDecayPaused = true;
				}

				TriggerCameraShake(5.5f, 0.2f);
				ShowToast("CORRUZIONE RAGGIUNTA • SCEGLI IL PORTALE", PortalColorForward);

				_portalRoomRoot = new Node2D
				{
					Name = "PortalChoiceRoom",
					Position = new Vector2(0f, 15000f)
				};
				_container.AddChild(_portalRoomRoot);

				const float roomLeftX = -720f;
				const float roomRightX = 760f;
				const float lowerFloorY = 140f;
				const float upperTerraceY = 28f;
				const float stairsStartX = -170f;
				const float stairsEndX = 50f;
				const float floorDepth = 2400f;

				AddCorruptedSolidBlock(_portalRoomRoot, roomLeftX - 600f, stairsStartX, lowerFloorY, lowerFloorY + floorDepth);

				const int stairCount = 8;
				float stairStepW = (stairsEndX - stairsStartX) / stairCount;
				float stairStepH = (lowerFloorY - upperTerraceY) / stairCount;
				for (int s = 0; s < stairCount; s++)
				{
					float sx0 = stairsStartX + s * stairStepW;
					float sx1 = sx0 + stairStepW + 2f;
					float syTop = lowerFloorY - (s + 1) * stairStepH;
					AddCorruptedSolidBlock(_portalRoomRoot, sx0, sx1, syTop, lowerFloorY + floorDepth);
				}

				AddCorruptedSolidBlock(_portalRoomRoot, stairsEndX, roomRightX + 600f, upperTerraceY, lowerFloorY + floorDepth);

				SpawnRoomCorruptedSideWall(_portalRoomRoot, new Vector2(roomLeftX - 300f, upperTerraceY - 600f), 600f, 3600f, leftSide: true);
				SpawnRoomCorruptedSideWall(_portalRoomRoot, new Vector2(roomRightX + 300f, upperTerraceY - 600f), 600f, 3600f, leftSide: false);

				var floorParticles = new CpuParticles2D
				{
					Position = new Vector2(20f, (lowerFloorY + upperTerraceY) * 0.5f),
					Amount = 54,
					Lifetime = 1.9f,
					Preprocess = 1.0f,
					Randomness = 0.7f,
					EmissionShape = CpuParticles2D.EmissionShapeEnum.Rectangle,
					EmissionRectExtents = new Vector2(680f, 45f),
					Direction = new Vector2(0f, -1f),
					Spread = 25f,
					InitialVelocityMin = 16f,
					InitialVelocityMax = 52f,
					Gravity = new Vector2(0f, -8f),
					ScaleAmountMin = 2.5f,
					ScaleAmountMax = 6.0f,
					Color = new Color(0.01f, 0.01f, 0.018f, 0.9f),
					ZIndex = 5
				};
				_portalRoomRoot.AddChild(floorParticles);

				var rng = new Xorshift64(_currentSeed ^ 0xA5A5F0F012345678UL);
				if ((_levelNumber + 1) % 3 == 0)
				{
					Vector2 bossPedestalTop = BuildPortalPedestal(_portalRoomRoot, 400f, upperTerraceY);
					PortalSpec bossSpec = BuildPortalSpec(StageMode.BossArena, bossPedestalTop);
					SpawnPortalInRoom(_portalRoomRoot, bossSpec);
				}
				else
				{
					ReadOnlySpan<StageMode> pool = _currentMode == StageMode.VerticalTower ? TowerExitModes : HubExitModes;
					Span<StageMode> pickedModes = stackalloc StageMode[PortalChoiceCount];
					PickWeightedPortalModes(pool, pickedModes, ref rng);

					float[] pedestalCentersX = { 240f, 560f };
					for (int i = 0; i < pickedModes.Length; i++)
					{
						Vector2 pedestalTopSurface = BuildPortalPedestal(_portalRoomRoot, pedestalCentersX[i], upperTerraceY);
						PortalSpec spec = BuildPortalSpec(pickedModes[i], pedestalTopSurface);
						SpawnPortalInRoom(_portalRoomRoot, spec);
					}
				}

				SpawnPortalRoomMerchant(_portalRoomRoot, new Vector2(-55f, upperTerraceY - 12f));
				if (_levelNumber % 2 == 1 || _currentMode is StageMode.BossArena or StageMode.CombatArena)
				{
					SpawnProstheticPedestal(_portalRoomRoot, new Vector2(-340f, lowerFloorY - 12f));
				}
				else
				{
					SpawnPactAltar(_portalRoomRoot, new Vector2(-340f, lowerFloorY - 12f), ref rng);
				}

				_portalRoomSafeSpawnLocal = new Vector2(roomLeftX + 130f, lowerFloorY);
				Vector2 entrySurfacePoint = _portalRoomRoot.GlobalPosition + _portalRoomSafeSpawnLocal;
				Player.GlobalPosition = entrySurfacePoint - _bodyOffset + new Vector2(0f, -_halfHeight - 1f);

				if (enteredFromLeft && preservedVelocity.X < 0f)
				{
					preservedVelocity.X = -preservedVelocity.X;
				}

				if (enteredFromCeiling)
				{
					float upwardSpeed = Mathf.Abs(preservedVelocity.Y);
					preservedVelocity.X = Mathf.Max(Mathf.Abs(preservedVelocity.X), Mathf.Max(360f, upwardSpeed * 0.72f));
					preservedVelocity.Y = Mathf.Min(preservedVelocity.Y, 0f) * 0.35f;
				}
				else if (Mathf.Abs(preservedVelocity.X) < 340f)
				{
					preservedVelocity.X = 340f;
				}

				Player.Velocity = preservedVelocity;
				if (Player is CharacterBody2d cb)
				{
					cb.SetFacingDirection(1f);
				}

				_portalRoomKillY = ToGlobal(_portalRoomRoot.Position + new Vector2(0f, lowerFloorY + 600f)).Y;

				SetupCameraForHorizontalStage();
			}

			private Vector2 BuildPortalPedestal(Node2D roomParent, float centerX, float baseSurfaceY)
			{
				const float tierHeight = 13f;
				ReadOnlySpan<float> tierWidths = stackalloc float[] { 164f, 126f, 88f };

				for (int t = 0; t < tierWidths.Length; t++)
				{
					float w = tierWidths[t];
					float topY = baseSurfaceY - (t + 1) * tierHeight;
					float bottomY = baseSurfaceY - t * tierHeight + 2f;
					AddCorruptedSolidBlock(roomParent, centerX - w * 0.5f, centerX + w * 0.5f, topY, bottomY);
				}

				float summitY = baseSurfaceY - tierWidths.Length * tierHeight;
				return new Vector2(centerX, summitY);
			}

			private void AddCorruptedSolidBlock(Node2D roomParent, float leftX, float rightX, float topY, float bottomY)
			{
				float width = rightX - leftX;
				float height = bottomY - topY;
				float centerX = (leftX + rightX) * 0.5f;
				float centerY = (topY + bottomY) * 0.5f;

				var body = new StaticBody2D
				{
					Position = new Vector2(centerX, centerY),
					CollisionLayer = WorldLayer,
					CollisionMask = 0
				};
				body.AddChild(new CollisionShape2D
				{
					Shape = new RectangleShape2D { Size = new Vector2(width, height) }
				});

				var vis = new Node2D { Position = new Vector2(0f, -height * 0.5f), ZIndex = 4 };
				vis.Draw += () => DrawCorruptedSolidGround(vis, width, height);
				body.AddChild(vis);
				roomParent.AddChild(body);
			}

			private void DrawCorruptedSolidGround(Node2D canvas, float width, float depth)
			{
				float hw = width * 0.5f;

				canvas.DrawRect(new Rect2(-hw, 0f, width, depth), VoidBlack);

				float step = Mathf.Min(24f, Mathf.Max(12f, width / 6f));
				for (float x = -hw; x < hw; x += step)
				{
					float nextX = Mathf.Min(hw, x + step);
					if (nextX - x < 1f)
					{
						continue;
					}

					int idx = Mathf.FloorToInt((x + hw) / step);
					float h1 = Mathf.Max(1f, HashNoise(idx * 31 + 5) * 4.0f);
					float h2 = Mathf.Max(1f, HashNoise((idx + 1) * 31 + 5) * 4.0f);

					_corruptedQuadBuffer[0] = new Vector2(x, -h1);
					_corruptedQuadBuffer[1] = new Vector2(nextX, -h2);
					_corruptedQuadBuffer[2] = new Vector2(nextX, 2f);
					_corruptedQuadBuffer[3] = new Vector2(x, 2f);

					canvas.DrawColoredPolygon(_corruptedQuadBuffer, VoidBlack);
					canvas.DrawLine(new Vector2(x, -h1), new Vector2(nextX, -h2), VoidRimDark, 1.5f);
				}
			}

			private void SpawnRoomCorruptedSideWall(Node2D roomParent, Vector2 pos, float width, float height, bool leftSide)
			{
				var wall = new StaticBody2D
				{
					Position = pos,
					CollisionLayer = WorldLayer,
					CollisionMask = 0
				};
				wall.AddChild(new CollisionShape2D
				{
					Shape = new RectangleShape2D { Size = new Vector2(width, height) }
				});

				var vis = new Node2D { ZIndex = 6 };
				vis.Draw += () =>
				{
					float hw = width * 0.5f;
					float hh = height * 0.5f;
					vis.DrawRect(new Rect2(-hw, -hh, width, height), VoidBlack);

					float innerEdgeX = leftSide ? hw : -hw;
					float dir = leftSide ? 1f : -1f;
					const float step = 28f;
					for (float y = -hh; y < hh; y += step)
					{
						int idx = Mathf.FloorToInt((y + hh) / step);
						float jag1 = Mathf.Max(2f, HashNoise(idx * 19 + 11) * 22f) * dir;
						float jag2 = Mathf.Max(2f, HashNoise((idx + 1) * 19 + 11) * 22f) * dir;
						float baseX = innerEdgeX - dir * 4f;

						if (leftSide)
						{
							_corruptedQuadBuffer[0] = new Vector2(baseX, y);
							_corruptedQuadBuffer[1] = new Vector2(innerEdgeX + jag1, y);
							_corruptedQuadBuffer[2] = new Vector2(innerEdgeX + jag2, y + step);
							_corruptedQuadBuffer[3] = new Vector2(baseX, y + step);
						}
						else
						{
							_corruptedQuadBuffer[0] = new Vector2(innerEdgeX + jag1, y);
							_corruptedQuadBuffer[1] = new Vector2(baseX, y);
							_corruptedQuadBuffer[2] = new Vector2(baseX, y + step);
							_corruptedQuadBuffer[3] = new Vector2(innerEdgeX + jag2, y + step);
						}

						vis.DrawColoredPolygon(_corruptedQuadBuffer, VoidBlack);
						vis.DrawLine(new Vector2(innerEdgeX + jag1, y), new Vector2(innerEdgeX + jag2, y + step), VoidRimDark, 1.8f);
					}
				};
				wall.AddChild(vis);
				roomParent.AddChild(wall);
			}

			private void SpawnPortalInRoom(Node2D roomParent, PortalSpec spec)
			{
				var goal = new LevelGoal();
				goal.Setup(spec.LocalSurfacePos + new Vector2(0f, -30f), spec.Color);
				StageMode targetMode = spec.Mode;
				Action handler = () => StartLevelWithMode(targetMode);
				goal.Reached += handler;
				roomParent.AddChild(goal);
				_portalBindings.Add((goal, handler));

				var title = new Label
				{
					Text = spec.Title,
					Position = spec.LocalSurfacePos + new Vector2(-115f, -114f),
					CustomMinimumSize = new Vector2(230f, 16f),
					HorizontalAlignment = HorizontalAlignment.Center,
					MouseFilter = Control.MouseFilterEnum.Ignore
				};
				title.AddThemeFontSizeOverride("font_size", 11);
				title.AddThemeColorOverride("font_color", spec.Color);
				roomParent.AddChild(title);

				var sub = new Label
				{
					Text = spec.Subtitle,
					Position = spec.LocalSurfacePos + new Vector2(-115f, -99f),
					CustomMinimumSize = new Vector2(230f, 14f),
					HorizontalAlignment = HorizontalAlignment.Center,
					MouseFilter = Control.MouseFilterEnum.Ignore
				};
				sub.AddThemeFontSizeOverride("font_size", 8);
				sub.AddThemeColorOverride("font_color", new Color(0.85f, 0.88f, 0.95f, 0.85f));
				roomParent.AddChild(sub);
			}

			private static void PickWeightedPortalModes(ReadOnlySpan<StageMode> candidates, Span<StageMode> picked, ref Xorshift64 rng)
			{
				var pool = new List<StageMode>(candidates.Length);
				for (int i = 0; i < candidates.Length; i++)
				{
					pool.Add(candidates[i]);
				}

				int count = Math.Min(picked.Length, pool.Count);
				for (int i = 0; i < count; i++)
				{
					float totalWeight = 0f;
					for (int j = 0; j < pool.Count; j++)
					{
						totalWeight += ModeWeights.GetValueOrDefault(pool[j], 1.0f);
					}

					float roll = rng.NextFloat() * Mathf.Max(0.001f, totalWeight);
					float cumulative = 0f;
					int chosenIndex = 0;

					for (int j = 0; j < pool.Count; j++)
					{
						cumulative += ModeWeights.GetValueOrDefault(pool[j], 1.0f);
						if (roll <= cumulative)
						{
							chosenIndex = j;
							break;
						}
					}

					StageMode selected = pool[chosenIndex];
					picked[i] = selected;
					pool.RemoveAt(chosenIndex);

					AdjustModeWeightsOnSelection(selected, 0.72f, 0.14f);
				}
			}

			private static void ResetModeWeights()
			{
				ModeWeights[StageMode.StandardMultiPath] = 1.0f;
				ModeWeights[StageMode.ReverseRun] = 0.9f;
				ModeWeights[StageMode.DeathRun] = 0.85f;
				ModeWeights[StageMode.VerticalTower] = 0.95f;
				ModeWeights[StageMode.LaserChase] = 0.85f;
				ModeWeights[StageMode.ContinuousRun] = 0.95f;
				ModeWeights[StageMode.CombatArena] = 1.0f;
				ModeWeights[StageMode.TreasureRoom] = 0.55f;
				ModeWeights[StageMode.MerchantRoom] = 0.45f;
				ModeWeights[StageMode.Sanctuary] = 0.35f;
			}

			private static void AdjustModeWeightsOnSelection(StageMode selectedMode, float decayMultiplier, float otherBoost)
			{
				const float minWeight = 0.20f;
				const float maxWeight = 2.40f;

				var keys = new List<StageMode>(ModeWeights.Keys);
				for (int i = 0; i < keys.Count; i++)
				{
					StageMode mode = keys[i];
					if (mode == selectedMode)
					{
						ModeWeights[mode] = Mathf.Max(minWeight, ModeWeights[mode] * decayMultiplier);
					}
					else
					{
						ModeWeights[mode] = Mathf.Min(maxWeight, ModeWeights[mode] + otherBoost);
					}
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
								"1 VITA • TEMPO VELOCE (+12s)",
																 PortalColorDeathRun,
											localSurfacePos),
											StageMode.LaserChase => new PortalSpec(
												StageMode.LaserChase,
												"VOID CHASE",
												"FUGGI DALLA CORRUZIONE (+14s)",
																				   PortalColorChase,
												  localSurfacePos),
												  StageMode.ContinuousRun => new PortalSpec(
													  StageMode.ContinuousRun,
													  "CORSA CONTINUA",
													  "TRATTI LUNGHI • SALTI AMPI",
													  PortalColorContinuous,
													  localSurfacePos),
												  StageMode.CombatArena => new PortalSpec(
													  StageMode.CombatArena,
													  "ARENA DI GUERRA",
													  "ONDATE DI NEMICI • RELIQUIA",
													  new Color("#ff8c38"),
													  localSurfacePos),
												  StageMode.Sanctuary => new PortalSpec(
													  StageMode.Sanctuary,
													  "SANTUARIO DEL VUOTO",
													  "RIPOSO • FONTANA & ARMERIA",
													  new Color("#4ef29b"),
													  localSurfacePos),
												  StageMode.TreasureRoom => new PortalSpec(
													  StageMode.TreasureRoom,
													  "STANZA DEL TESORO",
													  "SCELTA PROTESI (1 SU 3) & SCARTI",
													  new Color("#ffbe3b"),
													  localSurfacePos),
												  StageMode.MerchantRoom => new PortalSpec(
													  StageMode.MerchantRoom,
													  "MERCATO & ALTARE",
													  "NEGOZIO SCARTI + ALTARE DEL PATTO",
													  new Color("#b88cff"),
													  localSurfacePos),
												  StageMode.BossArena => new PortalSpec(
													  StageMode.BossArena,
													  "BOSS ARENA",
													  "GUARDIANO DEL VUOTO • RELIQUIA EPICA",
													  PortalColorDeathRun,
													  localSurfacePos),
													  _ => new PortalSpec(
														  StageMode.VerticalTower,
								   "TORRE VERTICALE",
								   "SCALATA DOODLE JUMP",
								   PortalColorTower,
								   localSurfacePos)
				};
			}

			// ---- Costruzione Piattaforme ---------------------------------------------------------------------------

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

			// ---- Popolamento e Creazione Ostacoli / Interattivi -----------------------------------------------------

			private void PopulatePlatformObstacles(
				float platX,
				float platY,
				float width,
				bool isDeathRun,
				bool isLowerRoute,
				float dir,
				ref Xorshift64 rng)
			{
				int slots = width >= 680f ? 2 : 1;
				float usableWidth = width - 64f;
				float slotWidth = usableWidth / slots;
				float leftStart = platX - usableWidth * 0.5f;

				for (int s = 0; s < slots; s++)
				{
					if (rng.NextFloat() < (isDeathRun ? 0.50f : 0.62f))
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

				if (slotWidth >= 150f && (roll < 0.24f || (isLowerRoute && roll < 0.36f)))
				{
					SpawnCrouchGate(slotX, surfaceY);
					if (slotWidth >= 240f && rng.NextFloat() < 0.55f)
					{
						SpawnProceduralEnemyOnPlatform(slotX + dir * 74f, surfaceY, slotWidth * 0.5f, isDeathRun, ref rng);
					}
					return;
				}

				if (slotWidth >= 210f && roll < (isDeathRun ? 0.40f : 0.28f))
				{
					SpawnTrackSaw(slotX, surfaceY - 13f, slotWidth * 0.28f, 12f, isDeathRun ? 2.8f : 2.1f, rng.Range(0f, Mathf.Tau));
					CreateStaticPlatform(slotX, surfaceY - 96f, 130f, _palette.Accent, true);
					SpawnProceduralEnemyOnPlatform(slotX, surfaceY - 96f - OneWayThickness * 0.5f, 130f, isDeathRun, ref rng);
					return;
				}

				if (roll < (isDeathRun ? 0.50f : 0.38f))
				{
					SpawnPulseLaser(slotX, surfaceY, 84f, rng.Range(0f, 2f), isDeathRun ? 1.95f : 2.5f);
					return;
				}

				if (slotWidth >= 150f && roll < 0.52f)
				{
					SpawnRetractableSpikes(slotX, surfaceY, Mathf.Min(86f, slotWidth * 0.38f), rng.Range(0f, 2f));
					return;
				}

				if (slotWidth >= 155f && rng.NextFloat() < 0.72f)
				{
					SpawnTacticalEnemySquad(slotX, surfaceY, slotWidth, isDeathRun, ref rng);
				}
				else if (rng.NextFloat() < 0.24f)
				{
					SpawnVoidCrystal(new Vector2(slotX, surfaceY - 6f));
				}
				else if (rng.NextFloat() < 0.22f)
				{
					SpawnOrb(new Vector2(slotX, surfaceY - 18f));
				}
			}

			private float BuildTerracedStepsSetPiece(float cursorX, ref float mainY, float dir, ref Xorshift64 rng)
			{
				const int steps = 3;
				float stepSign = rng.NextFloat() < 0.5f ? -1f : 1f;
				for (int s = 0; s < steps; s++)
				{
					float gap = rng.Range(110f, 155f);
					float width = rng.Range(240f, 320f);
					mainY = Mathf.Clamp(mainY + stepSign * rng.Range(42f, 68f), -260f, 200f);
					float platX = cursorX + dir * (gap + width * 0.5f);
					CreateStaticPlatform(platX, mainY, width, _palette.Accent, false);

					float surfaceY = mainY - PlatformThickness * 0.5f;
					if (s == 1)
					{
						CreateArenaWall(platX - dir * 36f, surfaceY - 18f, 18f, 36f);
						SpawnTacticalEnemySquad(platX + dir * 40f, surfaceY, width * 0.6f, false, ref rng);
					}
					else if (s == 2)
					{
						CreateStaticPlatform(platX, surfaceY - 96f, 150f, _palette.Accent.Lightened(0.15f), true);
						SpawnProceduralEnemyOnPlatform(platX, surfaceY - 96f - OneWayThickness * 0.5f, 150f, false, ref rng);
					}

					cursorX = platX + dir * (width * 0.5f);
				}

				return cursorX;
			}

			private float BuildWallJumpShaftSetPiece(float cursorX, ref float mainY, float dir, bool isDeathRun, ref Xorshift64 rng)
			{
				float gap = rng.Range(125f, 165f);
				float baseW = 300f;
				float baseX = cursorX + dir * (gap + baseW * 0.5f);
				CreateStaticPlatform(baseX, mainY, baseW, _palette.Accent, false);

				float pillarX = baseX + dir * 95f;
				CreateArenaWall(pillarX, mainY - 130f, 26f, 210f);
				CreateArenaWall(pillarX - dir * 130f, mainY - 190f, 24f, 190f);

				CreateStaticPlatform(pillarX - dir * 65f, mainY - 92f, 95f, _palette.Accent, true);
				float topY = Mathf.Clamp(mainY - 185f, -280f, 140f);
				float exitW = 340f;
				float exitX = pillarX + dir * (exitW * 0.5f + 40f);
				CreateStaticPlatform(exitX, topY, exitW, _palette.Accent, false);

				if (!isDeathRun)
				{
					SpawnPulseLaser(exitX - dir * 60f, topY - PlatformThickness * 0.5f, 78f, 0.4f, 2.4f);
				}
				SpawnTacticalEnemySquad(exitX + dir * 45f, topY - PlatformThickness * 0.5f, exitW * 0.6f, isDeathRun, ref rng);

				mainY = topY;
				return exitX + dir * (exitW * 0.5f);
			}

			private float BuildTunnelOrBridgeSetPiece(float cursorX, ref float mainY, float dir, bool isDeathRun, ref Xorshift64 rng)
			{
				if (rng.NextFloat() < 0.5f)
				{
					float gap = rng.Range(125f, 165f);
					float floorW = 540f;
					float floorX = cursorX + dir * (gap + floorW * 0.5f);
					CreateStaticPlatform(floorX, mainY, floorW, _palette.Accent, false);
					float surfaceY = mainY - PlatformThickness * 0.5f;

					CreateArenaWall(floorX, surfaceY - 38f - 28f, 280f, 56f);
					SpawnCrouchGate(floorX - dir * 110f, surfaceY, wideClearance: false);
					SpawnProceduralEnemyOnPlatform(floorX + dir * 195f, surfaceY, 140f, isDeathRun, ref rng);
					return floorX + dir * (floorW * 0.5f);
				}
				else
				{
					for (int b = 0; b < 3; b++)
					{
						float gap = rng.Range(130f, 170f);
						float bw = 150f;
						float bx = cursorX + dir * (gap + bw * 0.5f);
						if (b == 1)
						{
							CreateMovingPlatform(bx, mainY, bw, new Vector2(0f, 44f), 2.5f, rng.Range(0f, Mathf.Tau));
						}
						else
						{
							CreateCrumblePlatform(bx, mainY, bw);
						}
						cursorX = bx + dir * (bw * 0.5f);
					}
					return cursorX;
				}
			}

			private void SpawnCrouchGate(float x, float surfaceY, bool wideClearance = false)
			{
				if (_container is null)
				{
					return;
				}

				float clearance = wideClearance ? ContinuousCrouchGateClearance : CrouchGateClearance;
				float gateW = wideClearance ? 32f : 22f;
				float gateH = wideClearance ? 42f : 44f;
				float centerY = surfaceY - clearance - gateH * 0.5f;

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
					Position = new Vector2(0f, gateH * 0.5f + clearance * 0.5f),
					CollisionLayer = 0,
					CollisionMask = PlayerSensorMask,
					Monitorable = false
				};
				sensor.AddChild(new CollisionShape2D
				{
					Shape = new RectangleShape2D { Size = new Vector2(gateW - 2f, clearance - 4f) }
				});
				body.AddChild(sensor);

				var gate = new CrouchGateData
				{
					Body = body,
					Sensor = sensor,
					EffectLocalPos = new Vector2(x, surfaceY - clearance * 0.5f)
				};

				Color fill = _palette.PlatformFill;
				Color border = _palette.PlatformBorder;
				body.Draw += () =>
				{
					Color neon = gate.BonusClaimed ? CrouchNeonSpent : CrouchNeonActive;
					body.DrawRect(new Rect2(-gateW * 0.5f, -gateH * 0.5f, gateW, gateH), fill);
					body.DrawRect(new Rect2(-gateW * 0.5f, -gateH * 0.5f, gateW, gateH), border, false, 1f);
					body.DrawRect(new Rect2(-gateW * 0.5f, gateH * 0.5f - (wideClearance ? 4.0f : 3.5f), gateW, wideClearance ? 4.0f : 3.5f), neon);
					if (wideClearance)
					{
						body.DrawLine(new Vector2(-5f, -4f), new Vector2(0f, 2f), neon, 1.8f);
						body.DrawLine(new Vector2(0f, 2f), new Vector2(5f, -4f), neon, 1.8f);
					}
					else
					{
						body.DrawLine(new Vector2(-4f, -4f), new Vector2(0f, 1f), neon, 1.5f);
						body.DrawLine(new Vector2(0f, 1f), new Vector2(4f, -4f), neon, 1.5f);
					}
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
				RunManager.Instance?.AddStylePoints(8f);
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

				bool large = height > 95f;
				var area = new Area2D
				{
					Position = new Vector2(x, surfaceY - height * 0.5f),
					CollisionLayer = 0,
					CollisionMask = PlayerSensorMask,
					Monitorable = false
				};
				area.AddChild(new CollisionShape2D
				{
					Shape = new RectangleShape2D { Size = new Vector2(large ? 10f : 7f, height) }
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
					float capW = large ? 16f : 10f;
					float capH = large ? 5f : 3f;
					area.DrawRect(new Rect2(-capW * 0.5f, -hh, capW, capH), capColor);
					area.DrawRect(new Rect2(-capW * 0.5f, hh - capH, capW, capH), capColor);

					if (laser.State == 0)
					{
						Color faintGuide = new(_palette.Hazard, large ? 0.20f : 0.16f);
						float step = large ? 11f : 10f;
						for (float y = -hh + capH + 3f; y < hh - capH - 3f; y += step)
						{
							area.DrawLine(new Vector2(0f, y), new Vector2(0f, Mathf.Min(y + 5f, hh - capH - 1f)), faintGuide, large ? 1.5f : 1f);
						}
					}
					else if (laser.State == 1)
					{
						float a = (large ? 0.40f : 0.35f) + 0.55f * Mathf.Abs(Mathf.Sin(laser.StateProgress * Mathf.Pi * 5f));
						area.DrawLine(new Vector2(0f, -hh + capH), new Vector2(0f, hh - capH), new Color(WarningAmber, a), large ? 3f : 2f);
					}
					else
					{
						float glowW = large ? 12f : 8f;
						area.DrawRect(new Rect2(-glowW * 0.5f, -hh + capH, glowW, (hh - capH) * 2f), new Color(_palette.Hazard, large ? 0.36f : 0.32f));
						area.DrawLine(new Vector2(0f, -hh + capH), new Vector2(0f, hh - capH), Colors.White, large ? 4f : 2.5f);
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

				bool large = radius > 14f;
				_container.AddChild(new Line2D
				{
					Points = new[] { new Vector2(x - halfSpanX, y), new Vector2(x + halfSpanX, y) },
									Width = large ? 2f : 1f,
									DefaultColor = new Color(1f, 1f, 1f, large ? 0.22f : 0.16f),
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
					area.DrawArc(Vector2.Zero, saw.Radius * 0.72f, 0f, Mathf.Tau, large ? 20 : 16, _palette.Hazard, large ? 2.5f : 2f);
					for (int i = 0; i < 6; i++)
					{
						float a = saw.SpinAngle + i * (Mathf.Tau / 6f);
						Vector2 p1 = Vector2.FromAngle(a) * (saw.Radius * 0.65f);
						Vector2 p2 = Vector2.FromAngle(a) * saw.Radius;
						area.DrawLine(p1, p2, _palette.Hazard, large ? 2.2f : 1.5f);
					}
				};

				_container.AddChild(area);
				_saws.Add(saw);
				BindSensor(
					area,
			   bodyNode => { if (ReferenceEquals(bodyNode, Player)) saw.PlayerInside = true; },
						   bodyNode => { if (ReferenceEquals(bodyNode, Player)) saw.PlayerInside = false; });
			}

			private void SpawnRetractableSpikes(float x, float surfaceY, float width, float phase, bool largeSpikes = false)
			{
				if (_container is null)
				{
					return;
				}

				float offsetY = largeSpikes ? 8.5f : 6f;
				var area = new Area2D
				{
					Position = new Vector2(x, surfaceY - offsetY),
					CollisionLayer = 0,
					CollisionMask = PlayerSensorMask,
					Monitorable = false
				};
				area.AddChild(new CollisionShape2D
				{
					Shape = new RectangleShape2D { Size = new Vector2(width - 6f, largeSpikes ? 15f : 10f) }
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
					area.DrawLine(new Vector2(-hw, offsetY), new Vector2(hw, offsetY), _palette.PlatformBorder, largeSpikes ? 2.5f : 2f);

					if (spike.State == 1)
					{
						float pulse = 0.45f + 0.55f * Mathf.Abs(Mathf.Sin(spike.StateProgress * Mathf.Pi * 4f));
						Color warn = new(WarningAmber, pulse);
						area.DrawLine(new Vector2(-hw, offsetY - (largeSpikes ? 3f : 2f)), new Vector2(hw, offsetY - (largeSpikes ? 3f : 2f)), warn, largeSpikes ? 2.5f : 2f);
						float step = largeSpikes ? 14f : 12f;
						float margin = largeSpikes ? 7f : 6f;
						for (float sx = -hw + margin; sx <= hw - margin; sx += step)
						{
							_spikeTriangleBuffer[0] = new Vector2(sx - (largeSpikes ? 4f : 3f), offsetY);
							_spikeTriangleBuffer[1] = new Vector2(sx, largeSpikes ? 3f : 2f);
							_spikeTriangleBuffer[2] = new Vector2(sx + (largeSpikes ? 4f : 3f), offsetY);
							area.DrawColoredPolygon(_spikeTriangleBuffer, warn);
						}
					}
					else if (spike.State == 2)
					{
						float step = largeSpikes ? 14f : 12f;
						float margin = largeSpikes ? 7f : 6f;
						for (float sx = -hw + margin; sx <= hw - margin; sx += step)
						{
							_spikeTriangleBuffer[0] = new Vector2(sx - margin, offsetY);
							_spikeTriangleBuffer[1] = new Vector2(sx, largeSpikes ? -10f : -6f);
							_spikeTriangleBuffer[2] = new Vector2(sx + margin, offsetY);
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

			private void SpawnSpringPad(float x, float surfaceY, float bounceSpeed, bool wideAndBoosted = false)
			{
				if (_container is null)
				{
					return;
				}

				var area = new Area2D
				{
					Position = new Vector2(x, surfaceY - (wideAndBoosted ? 5f : 4f)),
					CollisionLayer = 0,
					CollisionMask = PlayerSensorMask,
					Monitorable = false
				};
				area.AddChild(new CollisionShape2D
				{
					Shape = new RectangleShape2D { Size = new Vector2(wideAndBoosted ? 46f : 36f, wideAndBoosted ? 12f : 10f) }
				});

				var pad = new SpringPadData
				{
					Area = area,
					BounceSpeed = bounceSpeed,
					ApplyHorizontalBoost = wideAndBoosted
				};

				Color padCol = new("#4ef29b");
				Color baseCol = _palette.PlatformBorder;
				area.Draw += () =>
				{
					if (wideAndBoosted)
					{
						float h = 6f * (1f - pad.Compress * 0.55f);
						area.DrawRect(new Rect2(-23f, 3f, 46f, 2f), baseCol);
						area.DrawRect(new Rect2(-20f, 3f - h, 40f, h), padCol);
						area.DrawLine(new Vector2(-5f, -h - 2f), new Vector2(0f, -h - 7f), padCol, 1.8f);
						area.DrawLine(new Vector2(0f, -h - 7f), new Vector2(5f, -h - 2f), padCol, 1.8f);
					}
					else
					{
						float h = 5f * (1f - pad.Compress * 0.6f);
						area.DrawRect(new Rect2(-18f, 4f - h, 36f, h), padCol);
					}
				};

				_container.AddChild(area);
				_springPads.Add(pad);
				BindSensor(
					area,
			   bodyNode => { if (ReferenceEquals(bodyNode, Player)) pad.PlayerInside = true; },
						   bodyNode => { if (ReferenceEquals(bodyNode, Player)) pad.PlayerInside = false; });
			}

			private void SpawnBoostRing(Vector2 localPos, Vector2 launchVelocity, bool preserveMomentum = false)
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
					LaunchVelocity = launchVelocity,
					PreserveMomentum = preserveMomentum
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
				if (_container is null)
				{
					return;
				}

				if (EnemyScene is null)
				{
					var rng = new Xorshift64(_currentSeed ^ (ulong)Mathf.RoundToInt(platX * 31f + surfaceY * 17f));
					SpawnProceduralEnemyOnPlatform(platX, surfaceY, width, _currentMode is StageMode.DeathRun or StageMode.LaserChase, ref rng);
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

				Node2D? beacon = null;
				if (_container is not null)
				{
					int cpIndex = list.Count;
					beacon = new Node2D { Position = new Vector2(x, topY), ZIndex = 0 };
					Color accent = _palette.Accent;
					Color border = _palette.PlatformBorder;
					beacon.Draw += () =>
					{
						bool active = cpIndex < _checkpoints.Length && _checkpoints[cpIndex].Activated;
						Color col = active ? new Color("#4ef29b") : new Color(accent, 0.45f);
						beacon.DrawRect(new Rect2(-5f, -34f, 10f, 34f), new Color(0.08f, 0.10f, 0.15f, 0.85f));
						beacon.DrawRect(new Rect2(-5f, -34f, 10f, 34f), border, false, 1f);
						beacon.DrawCircle(new Vector2(0f, -38f), active ? 7f : 4.5f, new Color(col, active ? 0.32f : 0.15f));
						beacon.DrawCircle(new Vector2(0f, -38f), 3.5f, active ? Colors.White : col);
						beacon.DrawLine(new Vector2(0f, -30f), new Vector2(0f, -4f), col, 2f);
					};
					_container.AddChild(beacon);
				}

				list.Add(new Checkpoint
				{
					Left = left.X,
					Right = right.X,
					Top = left.Y,
					Respawn = ToGlobal(new Vector2(x, topY)),
					Beacon = beacon,
					Activated = false
				});
			}

			private void SpawnBiomeAmbientParticles()
			{
				if (_container is null || !IsInstanceValid(_container))
				{
					return;
				}

				var ambient = new CpuParticles2D
				{
					Position = Vector2.Zero,
					Amount = 34,
					Lifetime = 3.8f,
					Preprocess = 1.8f,
					EmissionShape = CpuParticles2D.EmissionShapeEnum.Rectangle,
					EmissionRectExtents = new Vector2(960f, 540f),
					Direction = _activeTwist == BiomeTwist.Headwind ? new Vector2(-1f, -0.15f) : new Vector2(0.1f, -1f),
					Spread = 35f,
					InitialVelocityMin = 12f,
					InitialVelocityMax = _activeTwist == BiomeTwist.Headwind ? 90f : 36f,
					Gravity = new Vector2(0f, _activeTwist == BiomeTwist.LowGravity ? -6f : 4f),
					ScaleAmountMin = 1.4f,
					ScaleAmountMax = 3.2f,
					Color = new Color(_palette.Accent, 0.32f),
					ZIndex = -3
				};
				if (_camera is not null && IsInstanceValid(_camera))
				{
					// Keep ambient dust anchored relative to stage center or camera
					_container.AddChild(ambient);
					ambient.Position = ToLocal(_camera.GetScreenCenterPosition());
				}
				else
				{
					_container.AddChild(ambient);
				}
			}

			// ---- Aggiornamento Fisico Piattaforme e Trappole -------------------------------------------------------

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

					float minVelY = pad.ApplyHorizontalBoost ? -30f : -10f;
					if (pad.PlayerInside && pad.Cooldown <= 0f && Player.Velocity.Y >= minVelY)
					{
						pad.Cooldown = 0.25f;
						pad.Compress = 1f;
						Player.Velocity = new Vector2(Player.Velocity.X, -pad.BounceSpeed);
						if (pad.ApplyHorizontalBoost && Player is CharacterBody2d cb)
						{
							cb.ApplySpeedBoost(1.15f, 0.75f);
						}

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
						if (ring.PreserveMomentum)
						{
							float preserveX = Mathf.Max(Mathf.Abs(ring.LaunchVelocity.X), Mathf.Abs(Player.Velocity.X));
							Player.Velocity = new Vector2(Mathf.Sign(ring.LaunchVelocity.X) * preserveX, ring.LaunchVelocity.Y);
						}
						else
						{
							Player.Velocity = ring.LaunchVelocity;
						}

						ShowToast("ANELLO PROPULSORE", _palette.Accent);
					}

					ring.Area.QueueRedraw();
				}
			}

			private void ApplyHazardHit(string label)
			{
				if (Player is CharacterBody2d dodgePlayer && dodgePlayer.IsInvulnerable)
				{
					dodgePlayer.NotifyPerfectDodge(dodgePlayer.GlobalPosition, unchecked((ulong)label.GetHashCode() + _hazardDodgeCounter));
					return;
				}

				if (_hazardCooldown > 0f)
				{
					return;
				}

				if (Player is CharacterBody2d shieldPlayer && shieldPlayer.TryConsumeKineticShield())
				{
					_hazardCooldown = 0.6f;
					return;
				}

				_hazardCooldown = 0.75f;
				SoundManager.Instance?.PlayDamage();
				Vitality?.TakeDamage(HazardDamage, this);
				if (_currentMode == StageMode.ContinuousRun && Player is CharacterBody2d playerBody)
				{
					playerBody.OnObstacleHitSlowdown(0.25f);
				}

				ShowToast($"{label} -{HazardDamage:0}s", _palette.Hazard);
				TriggerCameraShake(6f, 0.2f);
			}

			// ---- Sfondo Parallax, Skin e HUD -----------------------------------------------------------------------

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
					DrawProceduralAtmosphere(size, camPos);
					return;
				}

				float zoom = _camera is not null && IsInstanceValid(_camera) ? _camera.Zoom.X : 1f;

				if (_currentMode == StageMode.VerticalTower)
				{
					DrawBackdropLayer(_bgSky, size, 0f, -camPos.Y * TowerSkyScroll * zoom, true, true);
					DrawProceduralAtmosphere(size, camPos);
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

				DrawProceduralAtmosphere(size, camPos);
			}

			private void DrawProceduralAtmosphere(Vector2 size, Vector2 camPos)
			{
				if (_backdropCanvas is null) return;
				Color accent = _palette.Accent;
				float t = _corruptionAnimTime;

				// Layer 1: Distant slowly rotating orbital rings / monoliths (0.08x parallax)
				float farX = -Mathf.PosMod(camPos.X * 0.08f, 460f) + 230f;
				for (float x = farX; x < size.X + 240f; x += 460f)
				{
					float cy = size.Y * 0.34f + MathF.Sin(x * 0.01f + t * 0.35f) * 18f;
					_backdropCanvas.DrawArc(new Vector2(x, cy), 82f, t * 0.25f, t * 0.25f + Mathf.Pi * 1.4f, 28, new Color(accent, 0.065f), 1.6f);
					_backdropCanvas.DrawArc(new Vector2(x, cy), 54f, -t * 0.35f, -t * 0.35f + Mathf.Pi, 20, new Color(accent, 0.045f), 1.2f);
				}

				// Layer 2: Soft volumetric light beams / scanlines (0.22x parallax)
				float beamX = -Mathf.PosMod(camPos.X * 0.22f, 380f) + 140f;
				for (float x = beamX; x < size.X + 180f; x += 380f)
				{
					_backdropCanvas.DrawLine(new Vector2(x, 0f), new Vector2(x - 85f, size.Y), new Color(accent, 0.028f), 28f);
				}

				// Layer 3: Drifting minimal embers / rain / spores (0.45x parallax)
				bool storm = _activeTwist is BiomeTwist.MeteorStorm or BiomeTwist.CrimsonGauntlet or BiomeTwist.Headwind;
				int count = storm ? 28 : 16;
				for (int i = 0; i < count; i++)
				{
					float px = Mathf.PosMod(i * 173f - camPos.X * 0.45f - t * (storm ? 140f : 24f), size.X);
					float py = Mathf.PosMod(i * 97f + t * (storm ? 210f : -28f), size.Y);
					if (storm)
					{
						_backdropCanvas.DrawLine(new Vector2(px, py), new Vector2(px - 8f, py + 14f), new Color(accent, 0.14f), 1.2f);
					}
					else
					{
						_backdropCanvas.DrawCircle(new Vector2(px, py), 1.8f, new Color(accent, 0.13f));
					}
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

			// ---- Gestione Camera e Player --------------------------------------------------------------------------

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

				float baseZoom = Mathf.Clamp(CarmineGame.Autoload.SettingsManager.Instance?.CameraZoom ?? 1.0f, 0.4f, 2.0f);
				float targetZoom = _currentMode == StageMode.BossArena ? baseZoom * 0.78f : baseZoom;
				_camera.Zoom = new Vector2(targetZoom, targetZoom);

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

				float baseZoom = Mathf.Clamp(CarmineGame.Autoload.SettingsManager.Instance?.CameraZoom ?? 1.0f, 0.4f, 2.0f);
				_camera.Zoom = new Vector2(baseZoom, baseZoom);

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
				float scale = SettingsManager.Instance?.ScreenShakeIntensity ?? 1.0f;
				if (scale <= 0.01f)
				{
					return;
				}
				_cameraShakeIntensity = Mathf.Max(_cameraShakeIntensity, intensity * scale);
				_cameraShakeDuration = duration;
				_cameraShakeTimer = duration;
			}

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
							_halfWidth = rect.Size.X * 0.5f;
						}
						else if (shape.Shape is CapsuleShape2D capsule)
						{
							_halfHeight = capsule.Height * 0.5f;
							_halfWidth = capsule.Radius;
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
					ref Checkpoint c = ref _checkpoints[i];
					if (footX >= c.Left && footX <= c.Right && Mathf.Abs(footY - c.Top) < 8f)
					{
						_respawn = c.Respawn;
						if (!c.Activated)
						{
							c.Activated = true;
							if (c.Beacon is not null && IsInstanceValid(c.Beacon))
							{
								c.Beacon.QueueRedraw();
							}
							SoundManager.Instance?.PlayCheckpoint();
							EventBus.Instance?.EmitWorldPopup(c.Respawn + new Vector2(0f, -44f), "CHECKPOINT", new Color("#4ef29b"));
						}
						return;
					}
				}
			}

			private void HandleVoidFall()
			{
				if (_currentMode is StageMode.DeathRun or StageMode.LaserChase)
				{
					ShowToast(_currentMode == StageMode.LaserChase ? "VOID CHASE FALLITA!" : "DEATH RUN FALLITA!", _palette.Hazard);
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
				SoundManager.Instance?.PlayOrbPickup();
				Vitality?.ModifyVitality(amount);
				if (Player is CharacterBody2d playerBody)
				{
					playerBody.AddOrbEnergy();
				}

				ShowToast($"+{amount:0}s ORB  |  +CARICA DASH", WarningAmber);
			}

			// ---- Pulizia, Banner e Game Over -----------------------------------------------------------------------

			private void ClearLevel()
			{
				_inGoalSafeZone = false;
				_inPortalRoom = false;
				_hasCorruptedEndBoundary = false;
				_corruptedBoundaryVisual = null;
				_corruptedChaseWall = null;
				_corruptedChaseVisual = null;
				_portalRoomRoot = null;
				_portalRoomPlatformVisual = null;

				for (int i = 0; i < _portalBindings.Count; i++)
				{
					(LevelGoal goal, Action handler) = _portalBindings[i];
					if (IsInstanceValid(goal))
					{
						try { goal.Reached -= handler; } catch { /* ignore */ }
					}
				}
				_portalBindings.Clear();

				for (int i = 0; i < _pickupBindings.Count; i++)
				{
					(TimePickup pickup, Action<float> handler) = _pickupBindings[i];
					if (IsInstanceValid(pickup))
					{
						try { pickup.Collected -= handler; } catch { /* ignore */ }
					}
				}
				_pickupBindings.Clear();

				for (int i = 0; i < _sensorBindings.Count; i++)
				{
					(Area2D area, Area2D.BodyEnteredEventHandler enter, Area2D.BodyExitedEventHandler? exit) = _sensorBindings[i];
					if (IsInstanceValid(area))
					{
						try { area.BodyEntered -= enter; } catch { /* ignore */ }
						if (exit is not null)
						{
							try { area.BodyExited -= exit; } catch { /* ignore */ }
						}
					}
				}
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
				_checkpoints = Array.Empty<Checkpoint>();
				_towerAbyssLine = null;
				ClearExtraHazards();

				if (_container is not null && IsInstanceValid(_container))
				{
					if (_container.GetParent() == this)
					{
						RemoveChild(_container);
					}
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
					StageMode.BossArena => ($"LV.{_levelNumber:00}  •  BOSS ARENA", "SCONFIGGI IL GUARDIANO DEL VUOTO • SPARA CON CLICK SINISTRO"),
					StageMode.CombatArena => ($"LV.{_levelNumber:00}  •  ARENA DI GUERRA", "ELIMINA TUTTE LE ONDATE DI NEMICI • [F] ONDA CRONO"),
					StageMode.Sanctuary => ($"LV.{_levelNumber:00}  •  SANTUARIO DEL VUOTO", "IL DECADIMENTO È IN PAUSA • POTENZIA ARMA E RELIQUIE"),
					StageMode.TreasureRoom => ($"LV.{_levelNumber:00}  •  STANZA DEL TESORO", "SCEGLI 1 SU 2 PROTESI O RELIQUIA • RACCOGLI GLI SCARTI"),
					StageMode.MerchantRoom => ($"LV.{_levelNumber:00}  •  MERCATO DEL VUOTO", "SPENDI SCARTI O STRINGI UN PATTO SULL'ALTARE"),
					StageMode.ReverseRun => ($"LV.{_levelNumber:00}  •  PERCORSO INVERSO", "PROCEDI VERSO SINISTRA (DX -> SX) • VENTO CONTRARIO"),
					StageMode.DeathRun => ($"LV.{_levelNumber:00}  •  DEATH RUN", "TEMPO VELOCE • NESSUN CHECKPOINT (+12s ALLA FINE)"),
					StageMode.LaserChase => ($"LV.{_levelNumber:00}  •  VOID CHASE", "NON FERMARTI! LA CORRUZIONE TI INSEGUE (+14s ALLA FINE)"),
					StageMode.VerticalTower => ($"LV.{_levelNumber:00}  •  TORRE VERTICALE", "SALI IN CIMA • BORDI LATERALI COLLEGATI"),
					StageMode.ContinuousRun => ($"LV.{_levelNumber:00}  •  CORSA CONTINUA", "TRATTI LUNGHI • SALTI AMPI E RAMPE DI LANCIO"),
					_ => ($"LV.{_levelNumber:00}  •  {_palette.Name}", $"{CarmineGame.Enemies.EnemyPool.GetThemeLabel(CarmineGame.Enemies.EnemyPool.PickThemeForLevel(_currentSeed, _levelNumber))}  •  {GetBiomeTwistLabel()}")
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
						StageMode.BossArena => "BOSS ARENA",
						StageMode.CombatArena => "ARENA DI GUERRA",
						StageMode.Sanctuary => "SANTUARIO",
						StageMode.TreasureRoom => "STANZA TESORO",
						StageMode.MerchantRoom => "MERCATO DEL VUOTO",
						StageMode.ReverseRun => "PERCORSO INVERSO (DX -> SX)",
						StageMode.DeathRun => "DEATH RUN",
						StageMode.LaserChase => "VOID CHASE",
						StageMode.VerticalTower => "TORRE VERTICALE",
						StageMode.ContinuousRun => "CORSA CONTINUA (SX -> DX)",
						_ => "PERCORSO DOPPIO (SX -> DX)"
					};
					int sector = Math.Max(1, ((_levelNumber - 1) / 3) + 1);
					_hudModeLabel.Text = $"SETTORE {sector} • LV.{_levelNumber:00}  •  {modeName}";
					_hudModeLabel.AddThemeColorOverride("font_color", _palette.Accent);
				}

				if (_hudRuleLabel is not null)
				{
					if (_currentMode == StageMode.DeathRun)
					{
						_hudRuleLabel.Text = "TEMPO VELOCE • CADUTA = MORTE";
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
					if (_currentMode == StageMode.LaserChase && Player is not null && IsInstanceValid(Player) && !_inPortalRoom)
					{
						int gap = Mathf.Max(0, Mathf.RoundToInt(ToLocal(Player.GlobalPosition).X - _corruptedChaseX));
						_hudTimerLabel.Text = $"{_levelElapsed:0.0}s   |   CORRUZIONE: {gap}m";
					}
					else
					{
						_hudTimerLabel.Text = $"{_levelElapsed:0.0}s   |   SEED {_currentSeed:X}";
					}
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
					Text = "RUN4LIFE  •  FINE CORSA",
					HorizontalAlignment = HorizontalAlignment.Center
				};
				title.AddThemeFontSizeOverride("font_size", 26);
				title.AddThemeColorOverride("font_color", PortalColorDeathRun);
				vbox.AddChild(title);

				_gameOverStatsLabel = new Label
				{
					HorizontalAlignment = HorizontalAlignment.Center
				};
				_gameOverStatsLabel.AddThemeFontSizeOverride("font_size", 13);
				_gameOverStatsLabel.AddThemeColorOverride("font_color", new Color(0.86f, 0.90f, 0.96f));
				vbox.AddChild(_gameOverStatsLabel);

				_gameOverSynergiesLabel = new Label
				{
					HorizontalAlignment = HorizontalAlignment.Center,
					AutowrapMode = TextServer.AutowrapMode.WordSmart,
					CustomMinimumSize = new Vector2(540f, 0f)
				};
				_gameOverSynergiesLabel.AddThemeFontSizeOverride("font_size", 11);
				_gameOverSynergiesLabel.AddThemeColorOverride("font_color", new Color("#ffbe3b"));
				vbox.AddChild(_gameOverSynergiesLabel);

				BuildMetaShopSection(vbox);

				var actionRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
				actionRow.AddThemeConstantOverride("separation", 10);
				vbox.AddChild(actionRow);

				_retryButton = new Button
				{
					Text = "Riavvia Istantaneo [INVIO / R]",
					CustomMinimumSize = new Vector2(215f, 38f)
				};
				_retryButton.Pressed += OnRetryPressed;
				actionRow.AddChild(_retryButton);

				_copySeedButton = new Button
				{
					Text = "Copia Seed",
					CustomMinimumSize = new Vector2(130f, 38f)
				};
				_copySeedButton.Pressed += OnCopySeedPressed;
				actionRow.AddChild(_copySeedButton);

				_menuReturnButton = new Button
				{
					Text = "Menu Principale",
					CustomMinimumSize = new Vector2(150f, 38f)
				};
				_menuReturnButton.Pressed += OnReturnToMenuPressed;
				actionRow.AddChild(_menuReturnButton);

				var footer = new Label { Text = "Run4Life  •  © sakai23", HorizontalAlignment = HorizontalAlignment.Center };
				footer.AddThemeFontSizeOverride("font_size", 11);
				footer.AddThemeColorOverride("font_color", new Color("#64748b"));
				vbox.AddChild(footer);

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

				int kills = RunManager.Instance?.EnemiesKilledCount ?? 0;
				int bosses = RunManager.Instance?.BossesDefeatedCount ?? 0;
				int dodges = RunManager.Instance?.PerfectDodgesCount ?? 0;
				int maxCombo = RunManager.Instance?.HighestCombo ?? 0;
				int secrets = RunManager.Instance?.SecretsFoundCount ?? 0;
				int sector = Math.Max(1, ((_levelNumber - 1) / 3) + 1);
				string rankStr = RunManager.GetStyleRankName(RunManager.Instance?.HighestStyleRank ?? StyleRank.D);
				ulong seedVal = RunManager.Instance?.MasterSeed ?? _currentSeed;
				int earnedCores = MetaProgression.Instance?.AwardRunEchoes(_levelNumber, kills, bosses, _orbsCollectedThisRun, dodges, secrets) ?? 0;

				if (_gameOverStatsLabel is not null)
				{
					_gameOverStatsLabel.Text =
						$"Settore {sector} (Lv.{_levelNumber})  •  Boss: {bosses}  •  Nemici: {kills}  •  Segreti: {secrets}\n" +
						$"Max Combo: x{maxCombo}  •  Style Max: {rankStr}  •  Nuclei Guadagnati: +{earnedCores}  •  Seed: {seedVal:X}";
				}

				if (_gameOverSynergiesLabel is not null && RunManager.Instance is not null)
				{
					_gameOverSynergiesLabel.Text = RunManager.Instance.ActiveSynergies.Count > 0
						? "Sinergie Attive: " + string.Join(" • ", RunManager.Instance.ActiveSynergies)
						: "Sinergie Attive: Nessuna";
				}

				if (_copySeedButton is not null)
				{
					_copySeedButton.Text = $"Copia Seed ({seedVal:X})";
				}

				RefreshMetaShopUi(earnedCores);

				if (_gameOverLayer is not null)
				{
					_gameOverLayer.Visible = true;
				}

				_retryButton?.GrabFocus();
			}

			private void OnCopySeedPressed()
			{
				ulong seedVal = RunManager.Instance?.MasterSeed ?? _currentSeed;
				DisplayServer.ClipboardSet(seedVal.ToString());
				if (_copySeedButton is not null)
				{
					_copySeedButton.Text = "Seed Copiato!";
				}
			}

			private void OnReturnToMenuPressed()
			{
				if (IsInsideTree())
				{
					GetTree().Paused = false;
				}

				RunManager.SkipTitleOnNextLoad = false;
				RunManager.Instance?.StartNewRun();
				GetTree().ReloadCurrentScene();
			}

			private void OnRetryPressed()
			{
				if (IsInsideTree())
				{
					GetTree().Paused = false;
				}

				RunManager.SkipTitleOnNextLoad = true;
				RunManager.Instance?.StartNewRun();
				GetTree().ReloadCurrentScene();
			}
}
