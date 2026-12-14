using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Components;
using Godot;

namespace CarmineGame.Levels;

/// <summary>
/// Minimalist procedural stage generator supporting multi-path branching routes,
/// varied kinetic obstacles, and multiple exit portals that transition into distinct
/// gameplay modes (Standard Multi-Path, One-Life Death Run, and Doodle-Jump Vertical Tower).
/// </summary>
[GlobalClass]
public partial class LevelGenerator : Node2D
{
	public enum StageMode
	{
		StandardMultiPath,
		DeathRun,
		VerticalTower
	}

	private readonly record struct MinimalPalette(
		string Name,
		Color Background,
		Color GridLine,
		Color PlatformFill,
		Color PlatformBorder,
		Color Accent,
		Color Hazard);

	private readonly record struct PortalSpec(
		StageMode Mode,
		string Title,
		string Subtitle,
		Color Color,
		Vector2 LocalSurfacePos);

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
	}

	private sealed class CrumblePlatformData
	{
		public StaticBody2D Body = null!;
		public CollisionShape2D Shape = null!;
		public Area2D Sensor = null!;
		public Vector2 Origin;
		public int State; // 0 = idle, 1 = shaking, 2 = gone
		public float Timer;
	}

	private sealed class SpringPadData
	{
		public Area2D Area = null!;
		public float BounceSpeed;
		public float Cooldown;
		public float Compress;
	}

	private sealed class LaserHazard
	{
		public Area2D Area = null!;
		public float HalfHeight;
		public float Phase;
		public float CycleDuration;
		public float OffRatio;
		public float WarnRatio;
		public float StateProgress;
		public int State; // 0 = off, 1 = warn, 2 = active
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
	}

	private sealed class SpikeHazard
	{
		public Area2D Area = null!;
		public float Width;
		public float Phase;
		public float CycleDuration;
		public int State; // 0 = hidden, 1 = priming, 2 = extended
	}

	private sealed class BoostRing
	{
		public Area2D Area = null!;
		public Vector2 LocalPosition;
		public Vector2 LaunchVelocity;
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

		public float NextFloat() => (NextULong() >> 40) / 16777216f;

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

	private static readonly MinimalPalette[] Palettes =
	{
		new("OBSIDIAN // CYAN", new Color("#0a0b0e"), new Color(1f, 1f, 1f, 0.032f), new Color("#141720"), new Color("#262b3b"), new Color("#38f2ff"), new Color("#ff3b5c")),
		new("GRAPHITE // MINT", new Color("#0a0d0c"), new Color(1f, 1f, 1f, 0.032f), new Color("#131b18"), new Color("#23332d"), new Color("#4ef29b"), new Color("#ff4757")),
		new("VOID // AMBER", new Color("#0d0b09"), new Color(1f, 1f, 1f, 0.032f), new Color("#1c1813"), new Color("#332b22"), new Color("#ffbe3b"), new Color("#ff3855")),
		new("MONOLITH // VIOLET", new Color("#0c0a0f"), new Color(1f, 1f, 1f, 0.032f), new Color("#181421"), new Color("#2d253d"), new Color("#b88cff"), new Color("#ff3b5c")),
	};

	private const uint WorldLayer = 1u;
	private const uint PlayerSensorMask = 1u | 2u;
	private const float PlatformThickness = 14f;
	private const float OneWayThickness = 7f;
	private const float CrouchGateClearance = 36f;

	[Export]
	public CharacterBody2D? Player { get; set; }

	[Export]
	public VitalityComponent? Vitality { get; set; }

	[Export]
	public PackedScene? EnemyScene { get; set; }

	[ExportGroup("Spaziatura Piattaforme (Horizontal)")]
	[Export] public float MinHorizontalGap = 125f;
	[Export] public float MaxHorizontalGap = 245f;
	[Export] public float MaxStepUpHeight = 102f;
	[Export] public float MaxStepDownHeight = 150f;
	[Export(PropertyHint.Range, "0.0,1.0,0.05")] public float BranchRouteChance = 0.75f;
	[Export] public int StageSegments = 9;

	[ExportGroup("Torre Verticale (Doodle Jump)")]
	[Export] public float TowerWidth = 620f;
	[Export] public float TowerHeight = 2600f;
	[Export] public float TowerMinGapY = 78f;
	[Export] public float TowerMaxGapY = 122f;
	[Export] public float TowerSpringJumpSpeed = 760f;

	[ExportGroup("Regole e Ricompense")]
	[Export] public float FallPenalty = 5f;
	[Export] public float OrbTimeBonus = 6f;
	[Export] public float ClearBonus = 5f;
	[Export] public float DeathRunClearBonus = 12f;
	[Export] public float HazardDamage = 5f;
	[Export] public bool RestartOnTimeUp = true;
	[Export] public bool ShowHud = true;

	[ExportGroup("Camera & Debug")]
	[Export] public float CameraLookAheadX = 68f;
	[Export] public long DebugSeed;
	[Export] public bool DebugHotkeys = true;

	private StageMode _currentMode = StageMode.StandardMultiPath;
	private StageMode _nextRequestedMode = StageMode.StandardMultiPath;
	private MinimalPalette _palette;

	private Node2D? _container;
	private Node2D? _backdropCanvas;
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
	private readonly List<MovingPlatformData> _movingPlatforms = new();
	private readonly List<BlinkPlatformData> _blinkPlatforms = new();
	private readonly List<CrumblePlatformData> _crumblePlatforms = new();
	private readonly List<SpringPadData> _springPads = new();
	private readonly List<LaserHazard> _lasers = new();
	private readonly List<TrackSawHazard> _saws = new();
	private readonly List<SpikeHazard> _spikes = new();
	private readonly List<BoostRing> _boostRings = new();
	private readonly List<PlatformSpecDummy> _surfacePlatforms = new();
	private Checkpoint[] _checkpoints = Array.Empty<Checkpoint>();

	private sealed class PlatformSpecDummy
	{
		public Area2D Sensor = null!;
		public int SurfaceType;
	}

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
	private int _orbsCollectedThisRun;
	private float _toastTimer;
	private float _bannerTimer;
	private float _hazardCooldown;
	private bool _isGameOver;
	private float _gameOverGraceTimer;
	private bool _transitioningLevel;

	private Vector2 _cameraLookOffset;
	private float _cameraShakeTimer;
	private float _cameraShakeDuration;
	private float _cameraShakeIntensity;

	public int LevelNumber => _levelNumber;
	public StageMode CurrentMode => _currentMode;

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

		_levelElapsed += dt;

		if (_hazardCooldown > 0f)
		{
			_hazardCooldown -= dt;
		}

		if (_toastTimer > 0f)
		{
			_toastTimer -= dt;
			if (_toastTimer <= 0f && _toastLabel is not null)
			{
				_toastLabel.Visible = false;
			}
		}

		if (_bannerTimer > 0f && _bannerTitleLabel is not null && _bannerSubLabel is not null)
		{
			_bannerTimer -= dt;
			float alpha = _bannerTimer < 0.5f ? Mathf.Clamp(_bannerTimer / 0.5f, 0f, 1f) : 1f;
			_bannerTitleLabel.Modulate = new Color(1f, 1f, 1f, alpha);
			_bannerSubLabel.Modulate = new Color(1f, 1f, 1f, alpha);
			if (_bannerTimer <= 0f)
			{
				_bannerTitleLabel.Visible = false;
				_bannerSubLabel.Visible = false;
			}
		}

		UpdateMinimalHud();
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

		if (DebugHotkeys && @event is InputEventKey { Pressed: true, Echo: false } dbg)
		{
			if (dbg.PhysicalKeycode == Key.F9)
			{
				_nextRequestedMode = StageMode.StandardMultiPath;
				CallDeferred(MethodName.StartLevel);
			}
			else if (dbg.PhysicalKeycode == Key.F10)
			{
				_nextRequestedMode = StageMode.DeathRun;
				CallDeferred(MethodName.StartLevel);
			}
			else if (dbg.PhysicalKeycode == Key.F11)
			{
				_nextRequestedMode = StageMode.VerticalTower;
				CallDeferred(MethodName.StartLevel);
			}
		}
	}

	public override void _PhysicsProcess(double delta)
	{
		if (Player is null || _isGameOver || _transitioningLevel)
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

		if (_currentMode == StageMode.VerticalTower)
		{
			HandleTowerWrapAndAbyss();
		}
		else if (_currentMode == StageMode.StandardMultiPath && Player.IsOnFloor())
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
		_palette = _currentMode == StageMode.DeathRun
			? new MinimalPalette("CRIMSON // DEATH RUN", new Color("#0f080a"), new Color(1f, 0.25f, 0.35f, 0.04f), new Color("#1c0f13"), new Color("#3d1c25"), new Color("#ff3b5c"), new Color("#ff3b5c"))
			: Palettes[rng.RangeInt(0, Palettes.Length)];

		ClearLevel();

		_container = new Node2D { Name = "StageRoot" };
		AddChild(_container);

		_levelElapsed = 0f;
		if (Vitality is not null)
		{
			Vitality.IsDecayPaused = false;
		}

		if (_currentMode == StageMode.VerticalTower)
		{
			BuildVerticalTowerStage(ref rng);
		}
		else
		{
			BuildHorizontalMultiPathStage(ref rng, _currentMode == StageMode.DeathRun);
		}

		ShowStageBanner();
		UpdateMinimalHud();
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

		float bonus = _currentMode == StageMode.DeathRun ? DeathRunClearBonus : ClearBonus;
		if (Vitality is not null)
		{
			Vitality.ModifyVitality(bonus);
			ShowToast($"+{bonus:0}s COMPLETATO!", _palette.Accent);
		}

		TriggerCameraShake(4.0f, 0.16f);
		CallDeferred(MethodName.StartLevel);
	}

	// ---- Horizontal Multi-Path & Death Run Builder -----------------------------------------------------------

	private void BuildHorizontalMultiPathStage(ref Xorshift64 rng, bool isDeathRun)
	{
		var checkpoints = new List<Checkpoint>();
		var portals = new List<PortalSpec>();

		float startX = 0f;
		float startY = 0f;
		CreateStaticPlatform(startX, startY, 210f, _palette.Accent, false);
		_respawn = ToGlobal(new Vector2(startX, startY - PlatformThickness * 0.5f));
		PlacePlayer(_respawn);

		float cursorX = startX + 105f;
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
					float width = rng.Range(115f, 175f);
					upperY = Mathf.Clamp(upperY + rng.Range(-70f, 65f), minY - 140f, mainY - 45f);
					float platX = upperX + gap + width * 0.5f;

					if (gap > 215f)
					{
						SpawnBoostRing(new Vector2(upperX + gap * 0.5f, upperY - 36f), new Vector2(460f, -380f));
					}

					if (s == 1 && rng.NextFloat() < 0.55f)
					{
						CreateMovingPlatform(platX, upperY, width, new Vector2(55f, 0f), 2.4f, rng.Range(0f, Mathf.Tau));
					}
					else if (rng.NextFloat() < 0.35f)
					{
						CreateBlinkPlatform(platX, upperY, width, 2.2f, rng.Range(0f, 2f));
					}
					else
					{
						CreateStaticPlatform(platX, upperY, width, _palette.Accent, false);
						if (rng.NextFloat() < 0.65f)
						{
							SpawnOrb(new Vector2(platX, upperY - PlatformThickness * 0.5f - 18f));
						}
					}

					upperX = platX + width * 0.5f;
				}

				for (int s = 0; s < branchSteps; s++)
				{
					float gap = rng.Range(MinHorizontalGap, MaxHorizontalGap);
					float width = rng.Range(180f, 260f);
					lowerY = Mathf.Clamp(lowerY + rng.Range(-55f, 75f), mainY + 40f, maxY + 140f);
					float platX = lowerX + gap + width * 0.5f;

					int specialSurface = rng.NextFloat() < 0.28f ? rng.RangeInt(1, 4) : 0;
					Color topCol = specialSurface switch
					{
						1 => new Color("#7ce8ff"),
						2 => new Color("#4ef29b"),
						3 => new Color("#b86bff"),
						_ => _palette.Accent
					};

					CreateStaticPlatform(platX, lowerY, width, topCol, false, specialSurface);
					PopulatePlatformObstacles(platX, lowerY, width, isDeathRun, true, ref rng);

					lowerX = platX + width * 0.5f;
				}

				if (i == segments - 1)
				{
					float topPortalX = upperX + rng.Range(120f, 170f) + 90f;
					CreateStaticPlatform(topPortalX, upperY, 180f, new Color("#ff3b5c"), false);
					portals.Add(new PortalSpec(
						StageMode.DeathRun,
						"DEATH RUN",
						"1 VITA • CADUTA = MORTE (+12s)",
						new Color("#ff3b5c"),
						new Vector2(topPortalX, upperY - PlatformThickness * 0.5f)));

					float botPortalX = lowerX + rng.Range(120f, 170f) + 90f;
					CreateStaticPlatform(botPortalX, lowerY, 180f, new Color("#ffbe3b"), false);
					portals.Add(new PortalSpec(
						StageMode.VerticalTower,
						"TORRE VERTICALE",
						"SCALATA DOODLE JUMP",
						new Color("#ffbe3b"),
						new Vector2(botPortalX, lowerY - PlatformThickness * 0.5f)));

					cursorX = Mathf.Max(topPortalX, botPortalX) + 120f;
					break;
				}

				cursorX = Mathf.Max(upperX, lowerX) + rng.Range(130f, 185f);
				float hubWidth = 220f;
				float hubX = cursorX + hubWidth * 0.5f;
				CreateStaticPlatform(hubX, mainY, hubWidth, _palette.Accent, false);
				AddCheckpointFromPlatform(checkpoints, hubX, mainY, hubWidth);
				cursorX = hubX + hubWidth * 0.5f;
			}
			else
			{
				float gap = rng.Range(MinHorizontalGap * gapScale, MaxHorizontalGap * gapScale);
				float width = rng.Range(150f, 250f);
				float deltaY = rng.Range(-MaxStepUpHeight, MaxStepDownHeight);
				mainY = Mathf.Clamp(mainY + deltaY, minY, maxY);
				float platX = cursorX + gap + width * 0.5f;

				if (gap > 215f)
				{
					SpawnBoostRing(new Vector2(cursorX + gap * 0.5f, mainY - 38f), new Vector2(460f, -380f));
				}

				float roll = rng.NextFloat();
				if (roll < 0.16f && i > 0)
				{
					CreateCrumblePlatform(platX, mainY, width);
				}
				else if (roll < 0.30f && i > 0)
				{
					CreateMovingPlatform(platX, mainY, width, new Vector2(0f, 52f), 2.3f, rng.Range(0f, Mathf.Tau));
				}
				else
				{
					CreateStaticPlatform(platX, mainY, width, _palette.Accent, false);
					if (!isDeathRun && i % 3 == 2 && width >= 170f)
					{
						AddCheckpointFromPlatform(checkpoints, platX, mainY, width);
					}
					else
					{
						PopulatePlatformObstacles(platX, mainY, width, isDeathRun, false, ref rng);
					}
				}

				cursorX = platX + width * 0.5f;
			}
		}

		if (portals.Count == 0)
		{
			float hubGap = rng.Range(130f, 180f);
			float hubStartX = cursorX + hubGap;

			float p1X = hubStartX + 85f;
			CreateStaticPlatform(p1X, mainY, 170f, new Color("#38f2ff"), false);
			portals.Add(new PortalSpec(
				StageMode.StandardMultiPath,
				"PERCORSO DOPPIO",
				"BIVI E CHECKPOINT",
				new Color("#38f2ff"),
				new Vector2(p1X, mainY - PlatformThickness * 0.5f)));

			float p2X = p1X + 165f;
			float p2Y = mainY - 75f;
			CreateStaticPlatform(p2X, p2Y, 170f, new Color("#ffbe3b"), false);
			portals.Add(new PortalSpec(
				StageMode.VerticalTower,
				"TORRE VERTICALE",
				"SCALATA DOODLE JUMP",
				new Color("#ffbe3b"),
				new Vector2(p2X, p2Y - PlatformThickness * 0.5f)));

			float p3X = p2X + 165f;
			float p3Y = mainY;
			CreateStaticPlatform(p3X, p3Y, 170f, new Color("#ff3b5c"), false);
			portals.Add(new PortalSpec(
				StageMode.DeathRun,
				"DEATH RUN",
				"1 VITA • CADUTA = MORTE",
				new Color("#ff3b5c"),
				new Vector2(p3X, p3Y - PlatformThickness * 0.5f)));

			cursorX = p3X + 140f;
		}

		foreach (PortalSpec spec in portals)
		{
			SpawnPortalWithLabel(spec);
		}

		_checkpoints = isDeathRun ? Array.Empty<Checkpoint>() : checkpoints.ToArray();
		_killGlobalY = ToGlobal(new Vector2(0f, maxY + 300f)).Y;

		SetupCamera(startX - 260f, cursorX + 260f, minY - 340f, maxY + 340f);
	}

	// ---- Vertical Tower (Doodle Jump Style) Builder ----------------------------------------------------------

	private void BuildVerticalTowerStage(ref Xorshift64 rng)
	{
		float halfW = TowerWidth * 0.5f;
		_towerLeftGlobalX = ToGlobal(new Vector2(-halfW, 0f)).X;
		_towerRightGlobalX = ToGlobal(new Vector2(halfW, 0f)).X;

		// Full-width base floor
		CreateStaticPlatform(0f, 0f, TowerWidth, _palette.Accent, false);
		_respawn = ToGlobal(new Vector2(0f, -PlatformThickness * 0.5f));
		_towerHighestGlobalY = _respawn.Y;
		PlacePlayer(_respawn);

		float currentY = 0f;
		float targetTopY = -TowerHeight;
		int stepIndex = 0;

		while (currentY > targetTopY + 135f)
		{
			float gapY = rng.Range(TowerMinGapY, TowerMaxGapY);
			currentY -= gapY;
			stepIndex++;

			float width = rng.Range(105f, 165f);
			float x = rng.Range(-halfW + width * 0.5f + 18f, halfW - width * 0.5f - 18f);

			float roll = rng.NextFloat();
			if (roll < 0.20f)
			{
				CreateMovingPlatform(x, currentY, width, new Vector2(rng.Range(60f, 110f), 0f), 2.3f, rng.Range(0f, Mathf.Tau));
			}
			else if (roll < 0.32f)
			{
				CreateCrumblePlatform(x, currentY, width);
			}
			else
			{
				CreateStaticPlatform(x, currentY, width, _palette.Accent, true);

				if (rng.NextFloat() < 0.24f)
				{
					SpawnSpringPad(x, currentY - OneWayThickness * 0.5f, TowerSpringJumpSpeed);
				}
				else if (rng.NextFloat() < 0.34f)
				{
					SpawnOrb(new Vector2(x, currentY - OneWayThickness * 0.5f - 18f));
				}
			}

			// Alternate platform on opposite side for multi-path climbing
			if (stepIndex % 2 == 0 && rng.NextFloat() < 0.78f)
			{
				float altWidth = rng.Range(95f, 140f);
				float altX = x > 0f
					? rng.Range(-halfW + altWidth * 0.5f + 18f, -35f)
					: rng.Range(35f, halfW - altWidth * 0.5f - 18f);
				float altY = currentY + rng.Range(-20f, 20f);

				CreateStaticPlatform(altX, altY, altWidth, _palette.Accent.Lightened(0.15f), true);
				if (rng.NextFloat() < 0.45f)
				{
					SpawnOrb(new Vector2(altX, altY - OneWayThickness * 0.5f - 18f));
				}
			}
		}

		// Summit platform with 2 exit portals
		float summitY = targetTopY;
		CreateStaticPlatform(0f, summitY, TowerWidth, _palette.Accent, false);

		SpawnPortalWithLabel(new PortalSpec(
			StageMode.StandardMultiPath,
			"PERCORSO DOPPIO",
			"RITORNA AL LIVELLO ORIZZONTALE",
			new Color("#38f2ff"),
			new Vector2(-140f, summitY - PlatformThickness * 0.5f)));

		SpawnPortalWithLabel(new PortalSpec(
			StageMode.DeathRun,
			"DEATH RUN",
			"SFIDA FINALE 1 VITA (+12s)",
			new Color("#ff3b5c"),
			new Vector2(140f, summitY - PlatformThickness * 0.5f)));

		DrawTowerGuides(halfW, summitY);

		_checkpoints = Array.Empty<Checkpoint>();
		_killGlobalY = ToGlobal(new Vector2(0f, 260f)).Y;

		// Centered symmetrically around X = 0
		SetupCamera(-halfW, halfW, summitY - 280f, 260f);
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
			Points = new[] { new Vector2(-halfW, 140f), new Vector2(-halfW, summitY - 140f) },
			Width = 2f,
			DefaultColor = wallColor
		});
		_container.AddChild(new Line2D
		{
			Points = new[] { new Vector2(halfW, 140f), new Vector2(halfW, summitY - 140f) },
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

		// Seamless horizontal wrap-around using body center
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

		// Save checkpoint ONLY on stationary StaticBody2D floors inside safe tower margins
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

	// ---- Platform & Obstacle Factory (Minimal Geometric Style) -----------------------------------------------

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

		Color fill = _palette.PlatformFill;
		Color border = _palette.PlatformBorder;
		body.Draw += () =>
		{
			float hw = width * 0.5f;
			float hh = thickness * 0.5f;
			body.DrawRect(new Rect2(-hw, -hh, width, thickness), fill);
			if (!oneWay)
			{
				body.DrawRect(new Rect2(-hw, -hh, width, thickness), border, false, 1f);
			}

			body.DrawRect(new Rect2(-hw, -hh, width, 2.5f), accentColor);
		};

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
			_surfacePlatforms.Add(new PlatformSpecDummy { Sensor = sensor, SurfaceType = surfaceType });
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

		Color fill = _palette.PlatformFill;
		Color accent = _palette.Accent;
		body.Draw += () =>
		{
			float hw = width * 0.5f;
			float hh = PlatformThickness * 0.5f;
			body.DrawRect(new Rect2(-hw, -hh, width, PlatformThickness), fill);
			body.DrawRect(new Rect2(-hw, -hh, width, 2.5f), accent);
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

		Color accent = _palette.Accent;
		body.Draw += () =>
		{
			float hw = width * 0.5f;
			float hh = PlatformThickness * 0.5f;
			body.DrawRect(new Rect2(-hw, -hh, width, PlatformThickness), accent, false, 1.5f);
		};

		_container.AddChild(body);
		body.QueueRedraw();

		_blinkPlatforms.Add(new BlinkPlatformData
		{
			Body = body,
			Shape = shape,
			Cycle = cycle,
			OnRatio = 0.58f,
			Phase = phase
		});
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

		Color warnCol = new("#ffbe3b");
		body.Draw += () =>
		{
			float hw = width * 0.5f;
			float hh = PlatformThickness * 0.5f;
			body.DrawRect(new Rect2(-hw, -hh, width, PlatformThickness), new Color(warnCol, 0.14f));
			body.DrawRect(new Rect2(-hw, -hh, width, 2f), warnCol);
		};

		_container.AddChild(body);
		body.QueueRedraw();

		_crumblePlatforms.Add(new CrumblePlatformData
		{
			Body = body,
			Shape = shape,
			Sensor = sensor,
			Origin = new Vector2(x, y)
		});
	}

	private void PopulatePlatformObstacles(
		float platX,
		float platY,
		float width,
		bool isDeathRun,
		bool isLowerRoute,
		ref Xorshift64 rng)
	{
		float surfaceY = platY - PlatformThickness * 0.5f;
		float roll = rng.NextFloat();

		if (width >= 185f && (roll < 0.30f || (isLowerRoute && roll < 0.45f)))
		{
			SpawnCrouchGate(platX, surfaceY);
			SpawnOrb(new Vector2(platX + 38f, surfaceY - 16f));
			return;
		}

		if (width >= 165f && roll < (isDeathRun ? 0.62f : 0.46f))
		{
			SpawnTrackSaw(platX, surfaceY - 13f, width * 0.34f, 12f, isDeathRun ? 3.2f : 2.2f, rng.Range(0f, Mathf.Tau));
			return;
		}

		if (roll < (isDeathRun ? 0.80f : 0.62f))
		{
			SpawnPulseLaser(platX, surfaceY, 84f, rng.Range(0f, 2f), isDeathRun ? 1.85f : 2.4f);
			return;
		}

		if (width >= 145f && roll < 0.80f)
		{
			SpawnRetractableSpikes(platX, surfaceY, Mathf.Min(72f, width * 0.4f), rng.Range(0f, 2f));
			return;
		}

		if (EnemyScene is not null && width >= 150f && rng.NextFloat() < 0.65f)
		{
			SpawnEnemyOnPlatform(platX, surfaceY, width);
		}
		else if (rng.NextFloat() < 0.55f)
		{
			SpawnOrb(new Vector2(platX, surfaceY - 18f));
		}
	}

	private void SpawnCrouchGate(float x, float surfaceY)
	{
		if (_container is null)
		{
			return;
		}

		const float gateW = 20f;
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

		Color fill = _palette.PlatformFill;
		Color accent = _palette.Accent;
		body.Draw += () =>
		{
			body.DrawRect(new Rect2(-gateW * 0.5f, -gateH * 0.5f, gateW, gateH), fill);
			body.DrawRect(new Rect2(-gateW * 0.5f, gateH * 0.5f - 3f, gateW, 3f), accent);
			body.DrawLine(new Vector2(-4f, -3f), new Vector2(0f, 2f), accent, 1.5f);
			body.DrawLine(new Vector2(0f, 2f), new Vector2(4f, -3f), accent, 1.5f);
		};

		_container.AddChild(body);
		body.QueueRedraw();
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
			area.DrawRect(new Rect2(-5f, -hh, 10f, 3f), _palette.PlatformBorder);
			area.DrawRect(new Rect2(-5f, hh - 3f, 10f, 3f), _palette.PlatformBorder);

			if (laser.State == 1)
			{
				float a = 0.25f + 0.5f * Mathf.Abs(Mathf.Sin(laser.StateProgress * Mathf.Pi * 4f));
				area.DrawLine(new Vector2(0f, -hh + 3f), new Vector2(0f, hh - 3f), new Color(_palette.Hazard, a), 1.5f);
			}
			else if (laser.State == 2)
			{
				area.DrawRect(new Rect2(-4f, -hh + 3f, 8f, (hh - 3f) * 2f), new Color(_palette.Hazard, 0.30f));
				area.DrawLine(new Vector2(0f, -hh + 3f), new Vector2(0f, hh - 3f), Colors.White, 2.5f);
			}
		};

		_container.AddChild(area);
		_lasers.Add(laser);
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
				area.DrawLine(new Vector2(-hw, 4f), new Vector2(hw, 4f), new Color("#ffbe3b"), 1.5f);
			}
			else if (spike.State == 2)
			{
				for (float sx = -hw + 6f; sx <= hw - 6f; sx += 12f)
				{
					area.DrawColoredPolygon(
						new[] { new Vector2(sx - 5f, 6f), new Vector2(sx, -6f), new Vector2(sx + 5f, 6f) },
						_palette.Hazard);
				}
			}
		};

		_container.AddChild(area);
		_spikes.Add(spike);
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
			LocalPosition = localPos,
			LaunchVelocity = launchVelocity
		};

		area.Draw += () =>
		{
			bool ready = ring.Cooldown <= 0f;
			float r = 14f + (ready ? Mathf.Sin(ring.PulsePhase) * 2f : -3f);
			Color col = ready ? _palette.Accent : new Color(_palette.Accent, 0.2f);
			area.DrawArc(Vector2.Zero, r, 0f, Mathf.Tau, 24, col, 2f);
		};

		_container.AddChild(area);
		_boostRings.Add(ring);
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

		if (enemy.HasMethod("SetupPatrolBounds"))
		{
			float minX = ToGlobal(new Vector2(platX - width * 0.5f + 16f, 0f)).X;
			float maxX = ToGlobal(new Vector2(platX + width * 0.5f - 16f, 0f)).X;
			enemy.Call("SetupPatrolBounds", minX, maxX);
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
			Position = spec.LocalSurfacePos + new Vector2(-110f, -86f),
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
			Position = spec.LocalSurfacePos + new Vector2(-110f, -71f),
			CustomMinimumSize = new Vector2(220f, 14f),
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		sub.AddThemeFontSizeOverride("font_size", 8);
		sub.AddThemeColorOverride("font_color", new Color(0.85f, 0.88f, 0.95f, 0.8f));
		_container.AddChild(sub);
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

	// ---- Runtime Updates -------------------------------------------------------------------------------------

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
			bool solid = (b.Phase / b.Cycle) < b.OnRatio;
			if (b.Solid != solid)
			{
				b.Solid = solid;
				b.Shape.Disabled = !solid;
				b.Body.Modulate = solid ? Colors.White : new Color(1f, 1f, 1f, 0.14f);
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
				if (Player is not null && Player.IsOnFloor() && c.Sensor.GetOverlappingBodies().Contains(Player))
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
					c.Body.Modulate = new Color(1f, 1f, 1f, 0.1f);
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

			if (pad.Cooldown <= 0f && Player.Velocity.Y >= -10f && pad.Area.GetOverlappingBodies().Contains(Player))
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
			PlatformSpecDummy surf = _surfacePlatforms[i];
			if (!surf.Sensor.GetOverlappingBodies().Contains(playerBody))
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
				laser.State = 0;
			}
			else if (norm < laser.OffRatio + laser.WarnRatio)
			{
				laser.State = 1;
				laser.StateProgress = (norm - laser.OffRatio) / laser.WarnRatio;
			}
			else
			{
				laser.State = 2;
				if (Player is not null && laser.Area.GetOverlappingBodies().Contains(Player))
				{
					ApplyHazardHit("LASER!");
				}
			}

			laser.Area.QueueRedraw();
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

			if (Player is not null && saw.Area.GetOverlappingBodies().Contains(Player))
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

			spike.State = norm < 0.52f ? 0 : (norm < 0.72f ? 1 : 2);
			spike.Area.QueueRedraw();

			if (spike.State == 2 && Player is not null && spike.Area.GetOverlappingBodies().Contains(Player))
			{
				ApplyHazardHit("PUNTE!");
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
			else if (Player is not null && ring.Area.GetOverlappingBodies().Contains(Player))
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
		if (_hazardCooldown > 0f)
		{
			return;
		}

		_hazardCooldown = 0.75f;
		Vitality?.TakeDamage(HazardDamage, this);
		ShowToast($"{label} -{HazardDamage:0}s", _palette.Hazard);
		TriggerCameraShake(6f, 0.2f);
	}

	// ---- Minimal Backdrop, Camera & HUD ----------------------------------------------------------------------

	private void CreateMinimalBackdropAndHud()
	{
		var backLayer = new CanvasLayer { Layer = -10 };
		_backdropCanvas = new Node2D();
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
			Position = new Vector2(12f, 32f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_hudModeLabel.AddThemeFontSizeOverride("font_size", 11);
		hudLayer.AddChild(_hudModeLabel);

		_hudTimerLabel = new Label
		{
			Position = new Vector2(12f, 48f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_hudTimerLabel.AddThemeFontSizeOverride("font_size", 9);
		_hudTimerLabel.AddThemeColorOverride("font_color", new Color(0.75f, 0.78f, 0.85f));
		hudLayer.AddChild(_hudTimerLabel);

		_hudRuleLabel = new Label
		{
			Position = new Vector2(12f, 62f),
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_hudRuleLabel.AddThemeFontSizeOverride("font_size", 9);
		hudLayer.AddChild(_hudRuleLabel);

		_toastLabel = new Label
		{
			Position = new Vector2(12f, 82f),
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_toastLabel.AddThemeFontSizeOverride("font_size", 11);
		hudLayer.AddChild(_toastLabel);

		_bannerTitleLabel = new Label
		{
			AnchorRight = 1f,
			OffsetTop = 58f,
			HorizontalAlignment = HorizontalAlignment.Center,
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_bannerTitleLabel.AddThemeFontSizeOverride("font_size", 16);
		hudLayer.AddChild(_bannerTitleLabel);

		_bannerSubLabel = new Label
		{
			AnchorRight = 1f,
			OffsetTop = 80f,
			HorizontalAlignment = HorizontalAlignment.Center,
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_bannerSubLabel.AddThemeFontSizeOverride("font_size", 10);
		_bannerSubLabel.AddThemeColorOverride("font_color", new Color(0.82f, 0.85f, 0.92f));
		hudLayer.AddChild(_bannerSubLabel);

		AddChild(hudLayer);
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

	private void SetupCamera(float minX, float maxX, float minY, float maxY)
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
		float spanX = maxX - minX;
		if (spanX < viewport.X)
		{
			float padX = (viewport.X - spanX) * 0.5f;
			minX -= padX;
			maxX += padX;
		}

		float spanY = maxY - minY;
		if (spanY < viewport.Y)
		{
			float padY = (viewport.Y - spanY) * 0.5f;
			minY -= padY;
			maxY += padY;
		}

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

		float targetLookX = _currentMode != StageMode.VerticalTower && Mathf.Abs(Player.Velocity.X) > 25f
			? Mathf.Sign(Player.Velocity.X) * CameraLookAheadX
			: 0f;
		float targetLookY = _currentMode == StageMode.VerticalTower ? -35f : (Player.Velocity.Y > 280f ? 28f : 0f);

		_cameraLookOffset = _cameraLookOffset.Lerp(
			new Vector2(targetLookX, targetLookY),
			Mathf.Clamp(dt * 5.5f, 0f, 1f));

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

	// ---- Helpers, Checkpoints & Death ------------------------------------------------------------------------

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
		if (_currentMode == StageMode.DeathRun)
		{
			ShowToast("DEATH RUN FALLITA!", _palette.Hazard);
			TriggerCameraShake(9f, 0.3f);
			if (Vitality is not null && Vitality.CurrentVitality > 0f)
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
		PlacePlayer(_respawn);
		_camera?.ResetSmoothing();
	}

	private void OnPickupCollected(float amount)
	{
		_orbsCollectedThisRun++;
		Vitality?.ModifyVitality(amount);
		ShowToast($"+{amount:0}s ORB", new Color("#ffbe3b"));
	}

	private void ClearLevel()
	{
		for (int i = 0; i < _portalBindings.Count; i++)
		{
			(LevelGoal goal, Action handler) = _portalBindings[i];
			if (IsInstanceValid(goal))
			{
				goal.Reached -= handler;
			}
		}

		_portalBindings.Clear();
		_movingPlatforms.Clear();
		_blinkPlatforms.Clear();
		_crumblePlatforms.Clear();
		_springPads.Clear();
		_lasers.Clear();
		_saws.Clear();
		_spikes.Clear();
		_boostRings.Clear();
		_surfacePlatforms.Clear();
		_towerAbyssLine = null;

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
			StageMode.DeathRun => ($"LV.{_levelNumber:00}  •  DEATH RUN", "NESSUN CHECKPOINT — SE CADI MUORI (+12s ALLA FINE)"),
			StageMode.VerticalTower => ($"LV.{_levelNumber:00}  •  TORRE VERTICALE", "SALI IN CIMA • I BORDI LATERALI COLLEGATI"),
			_ => ($"LV.{_levelNumber:00}  •  {_palette.Name}", "SCEGLI IL TUO PERCORSO E IL PROSSIMO PORTALE")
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

	private void UpdateMinimalHud()
	{
		if (_hudModeLabel is not null)
		{
			string modeName = _currentMode switch
			{
				StageMode.DeathRun => "DEATH RUN",
				StageMode.VerticalTower => "TORRE VERTICALE",
				_ => "PERCORSO DOPPIO"
			};
			_hudModeLabel.Text = $"LV.{_levelNumber:00}  •  {modeName}";
			_hudModeLabel.AddThemeColorOverride("font_color", _palette.Accent);
		}

		if (_hudTimerLabel is not null)
		{
			_hudTimerLabel.Text = $"{_levelElapsed:0.0}s   |   SEED {_currentSeed:X}";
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
				_hudRuleLabel.Visible = false;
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
			Text = "FINE CORSA",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		title.AddThemeFontSizeOverride("font_size", 26);
		title.AddThemeColorOverride("font_color", new Color("#ff3b5c"));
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
