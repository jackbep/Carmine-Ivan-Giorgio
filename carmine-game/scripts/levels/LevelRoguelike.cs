using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Components;
using CarmineGame.Enemies;
using CarmineGame.Resources;
using CarmineGame.Roguelike;
using CarmineGame.UI;
using Godot;

namespace CarmineGame.Levels;

/// <summary>
/// Roguelike extensions for <see cref="LevelGenerator"/>:
/// enemies, Boss Arena encounters, Relic Chests, Chrono Shards, Void Merchant,
/// Relic Drafts, Combo/Shard/Relic HUD, Floating Damage Numbers, and Meta-Progression Game Over shop.
/// </summary>
public partial class LevelGenerator
{
	private static readonly NodePath StatSheetNodePath = new("StatSheet");
	private static readonly NodePath PopupPosYPath = new("position:y");
	private static readonly NodePath PopupAlphaPath = new("modulate:a");
	private static readonly StringName GroupEnemies = new("enemies");

	private RelicDraftOverlay? _draftOverlay;
	private VoidShopOverlay? _shopOverlay;
	private BuildInspectorOverlay? _buildInspector;
	private RunHubOverlay? _runHub;

	private CanvasLayer? _rogueHudLayer;
	private Label? _shardsHudLabel;
	private Label? _coresHudLabel;
	private Label? _styleRankLabel;
	private ColorRect? _styleDecayFill;
	private Label? _prostheticsHudLabel;
	private Label? _synergiesHudLabel;
	private Label? _comboHudLabel;
	private Label? _noHitHudLabel;
	private Label? _relicsHudLabel;
	private Control? _bossHudRoot;
	private Label? _bossNameLabel;
	private ColorRect? _bossHpFill;
	private VBoxContainer? _metaShopContainer;
	private Label? _metaEchoesLabel;

	private bool _bossActive;
	private bool _combatArenaActive;
	private int _combatWaveIndex;
	private int _combatWaveTotal;
	private float _combatWaveCheckTimer;
	private int _aliveArenaEnemies;
	private bool _lastNoHitVisible;
	private int _lastDisplayedCombo = -1;
	private int _chestsSpawnedThisLevel;
	private ulong _hazardDodgeCounter = 1000UL;
	private Label? _weaponHudLabel;

	private void InitializeRoguelikeSystems()
	{
		_draftOverlay = new RelicDraftOverlay { Name = "RelicDraftOverlay" };
		AddChild(_draftOverlay);

		_shopOverlay = new VoidShopOverlay { Name = "VoidShopOverlay" };
		AddChild(_shopOverlay);

		_buildInspector = new BuildInspectorOverlay { Name = "BuildInspectorOverlay" };
		_buildInspector.BindStatSheet(Player?.GetNodeOrNull<StatSheet>(StatSheetNodePath));
		AddChild(_buildInspector);

		_runHub = new RunHubOverlay { Name = "RunHubOverlay" };
		AddChild(_runHub);

		CreateRoguelikeHud();

		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnShardsChanged += HandleShardsChanged;
			EventBus.Instance.OnComboChanged += HandleComboChanged;
			EventBus.Instance.OnItemAcquired += HandleItemAcquiredHud;
			EventBus.Instance.OnDamageDealt += HandleDamageDealtPopup;
			EventBus.Instance.OnWorldPopupRequested += HandleWorldPopupRequested;
		}

		if (RunManager.Instance is not null)
		{
			RunManager.Instance.OnWeaponChanged += HandleWeaponChangedHud;
			RunManager.Instance.OnSynergyAwakened += HandleSynergyAwakenedHud;
			RunManager.Instance.OnStyleChanged += HandleStyleChangedHud;
		}

		if (Player is CharacterBody2d pb && pb.Prosthetics is not null)
		{
			pb.Prosthetics.OnProstheticsChanged += RefreshProstheticsHud;
		}

		HandleShardsChanged(RunManager.Instance?.ChronoShards ?? 0);
		HandleWeaponChangedHud(RunManager.Instance?.ActiveWeapon ?? WeaponKind.PulseCarbine);
		HandleStyleChangedHud(RunManager.Instance?.CurrentStyleRank ?? StyleRank.D, RunManager.Instance?.StyleProgressNormalized ?? 0f);
		RefreshProstheticsHud();
		RefreshRelicsHud();
	}

	private void CleanupRoguelikeSystems()
	{
		if (EventBus.Instance is not null)
		{
			try { EventBus.Instance.OnShardsChanged -= HandleShardsChanged; } catch { /* ignore */ }
			try { EventBus.Instance.OnComboChanged -= HandleComboChanged; } catch { /* ignore */ }
			try { EventBus.Instance.OnItemAcquired -= HandleItemAcquiredHud; } catch { /* ignore */ }
			try { EventBus.Instance.OnDamageDealt -= HandleDamageDealtPopup; } catch { /* ignore */ }
			try { EventBus.Instance.OnWorldPopupRequested -= HandleWorldPopupRequested; } catch { /* ignore */ }
		}

		if (RunManager.Instance is not null)
		{
			try { RunManager.Instance.OnWeaponChanged -= HandleWeaponChangedHud; } catch { /* ignore */ }
			try { RunManager.Instance.OnSynergyAwakened -= HandleSynergyAwakenedHud; } catch { /* ignore */ }
			try { RunManager.Instance.OnStyleChanged -= HandleStyleChangedHud; } catch { /* ignore */ }
		}

		if (Player is CharacterBody2d pb && IsInstanceValid(pb) && pb.Prosthetics is not null && IsInstanceValid(pb.Prosthetics))
		{
			try { pb.Prosthetics.OnProstheticsChanged -= RefreshProstheticsHud; } catch { /* ignore */ }
		}
	}

	private void CreateRoguelikeHud()
	{
		_rogueHudLayer = new CanvasLayer { Layer = 6 };

		// Top-right Roguelike Status Panel (Shards, Combo, Relics)
		var topRight = new VBoxContainer
		{
			AnchorLeft = 1f,
			AnchorRight = 1f,
			OffsetLeft = -280f,
			OffsetRight = -14f,
			OffsetTop = 10f,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		topRight.AddThemeConstantOverride("separation", 3);

		_shardsHudLabel = new Label
		{
			Text = "SCARTI: 0",
			HorizontalAlignment = HorizontalAlignment.Right,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_shardsHudLabel.AddThemeFontSizeOverride("font_size", 14);
		_shardsHudLabel.AddThemeColorOverride("font_color", new Color("#38f2ff"));
		topRight.AddChild(_shardsHudLabel);

		_coresHudLabel = new Label
		{
			Text = $"NUCLEI: {SaveManager.Instance?.ChronoCores ?? 0}",
			HorizontalAlignment = HorizontalAlignment.Right,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_coresHudLabel.AddThemeFontSizeOverride("font_size", 11);
		_coresHudLabel.AddThemeColorOverride("font_color", new Color("#b88cff"));
		topRight.AddChild(_coresHudLabel);

		_styleRankLabel = new Label
		{
			Text = "STYLE: D",
			HorizontalAlignment = HorizontalAlignment.Right,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_styleRankLabel.AddThemeFontSizeOverride("font_size", 16);
		_styleRankLabel.AddThemeColorOverride("font_color", new Color("#94a3b8"));
		topRight.AddChild(_styleRankLabel);

		var styleBg = new ColorRect
		{
			CustomMinimumSize = new Vector2(120f, 4f),
			SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd,
			Color = new Color(0.12f, 0.14f, 0.20f, 0.85f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_styleDecayFill = new ColorRect
		{
			Position = Vector2.Zero,
			Size = new Vector2(0f, 4f),
			Color = new Color("#38f2ff"),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		styleBg.AddChild(_styleDecayFill);
		topRight.AddChild(styleBg);

		_weaponHudLabel = new Label
		{
			Text = "PROTESI: BRACCIO IMPULSI  [Q] | [TAB] BUILD",
			HorizontalAlignment = HorizontalAlignment.Right,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_weaponHudLabel.AddThemeFontSizeOverride("font_size", 11);
		_weaponHudLabel.AddThemeColorOverride("font_color", new Color("#e2e8f0"));
		topRight.AddChild(_weaponHudLabel);

		_prostheticsHudLabel = new Label
		{
			Text = string.Empty,
			HorizontalAlignment = HorizontalAlignment.Right,
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			CustomMinimumSize = new Vector2(260f, 0f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_prostheticsHudLabel.AddThemeFontSizeOverride("font_size", 10);
		_prostheticsHudLabel.AddThemeColorOverride("font_color", new Color("#94a3b8"));
		topRight.AddChild(_prostheticsHudLabel);

		_synergiesHudLabel = new Label
		{
			Text = string.Empty,
			HorizontalAlignment = HorizontalAlignment.Right,
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			CustomMinimumSize = new Vector2(260f, 0f),
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_synergiesHudLabel.AddThemeFontSizeOverride("font_size", 10);
		_synergiesHudLabel.AddThemeColorOverride("font_color", new Color("#ffbe3b"));
		topRight.AddChild(_synergiesHudLabel);

		_comboHudLabel = new Label
		{
			Text = string.Empty,
			HorizontalAlignment = HorizontalAlignment.Right,
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_comboHudLabel.AddThemeFontSizeOverride("font_size", 13);
		_comboHudLabel.AddThemeColorOverride("font_color", new Color("#ffbe3b"));
		topRight.AddChild(_comboHudLabel);

		_noHitHudLabel = new Label
		{
			Text = "FLUSSO NO-HIT (-25% DECADIMENTO)",
			HorizontalAlignment = HorizontalAlignment.Right,
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_noHitHudLabel.AddThemeFontSizeOverride("font_size", 10);
		_noHitHudLabel.AddThemeColorOverride("font_color", new Color("#4ef29b"));
		topRight.AddChild(_noHitHudLabel);

		_relicsHudLabel = new Label
		{
			Text = string.Empty,
			HorizontalAlignment = HorizontalAlignment.Right,
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			CustomMinimumSize = new Vector2(260f, 0f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_relicsHudLabel.AddThemeFontSizeOverride("font_size", 10);
		_relicsHudLabel.AddThemeColorOverride("font_color", new Color("#cbd5e1"));
		topRight.AddChild(_relicsHudLabel);

		_rogueHudLayer.AddChild(topRight);

		// Bottom-center Boss Health Bar
		_bossHudRoot = new VBoxContainer
		{
			AnchorLeft = 0.5f,
			AnchorRight = 0.5f,
			AnchorTop = 1f,
			AnchorBottom = 1f,
			OffsetLeft = -240f,
			OffsetRight = 240f,
			OffsetTop = -58f,
			OffsetBottom = -16f,
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_bossHudRoot.AddThemeConstantOverride("separation", 4);

		_bossNameLabel = new Label
		{
			Text = "ARCONTE DEL VUOTO",
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_bossNameLabel.AddThemeFontSizeOverride("font_size", 13);
		_bossNameLabel.AddThemeColorOverride("font_color", new Color("#ff3b5c"));
		_bossHudRoot.AddChild(_bossNameLabel);

		var barBg = new ColorRect
		{
			CustomMinimumSize = new Vector2(480f, 12f),
			Color = new Color(0.08f, 0.05f, 0.10f, 0.9f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_bossHpFill = new ColorRect
		{
			Position = new Vector2(2f, 2f),
			Size = new Vector2(476f, 8f),
			Color = new Color("#ff3b5c"),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		barBg.AddChild(_bossHpFill);
		_bossHudRoot.AddChild(barBg);

		_rogueHudLayer.AddChild(_bossHudRoot);
		AddChild(_rogueHudLayer);
	}

	private void OpenStarterDraftIfNeeded()
	{
		if (!RunManager.SkipTitleOnNextLoad && _runHub is not null)
		{
			if (Vitality is not null && IsInstanceValid(Vitality))
			{
				Vitality.IsDecayPaused = true;
			}

			if (_buildInspector is not null)
			{
				_buildInspector.CanOpen = false;
			}

			_runHub.OpenHub((customSeed, characterId, difficulty) =>
			{
				RunManager.SkipTitleOnNextLoad = true;
				RunManager.Instance?.ScheduleNextRun(customSeed, characterId, difficulty);
				if (IsInsideTree())
				{
					GetTree().Paused = false;
					GetTree().ReloadCurrentScene();
				}
			});
			return;
		}

		if (_buildInspector is not null)
		{
			_buildInspector.CanOpen = true;
		}

		if (RunManager.Instance is null || RunManager.Instance.StarterDraftClaimed || _draftOverlay is null)
		{
			return;
		}

		RunManager.Instance.StarterDraftClaimed = true;
		StatSheet? stats = Player?.GetNodeOrNull<StatSheet>(StatSheetNodePath);
		_draftOverlay.OpenDraft("BENEDIZIONE INIZIALE • Scegli il tuo primo potenziamento", stats, Vitality, boostRarity: false);
	}

	private void BuildBossArenaStage(ref Xorshift64 rng)
	{
		_bossActive = true;
		_checkpoints = Array.Empty<Checkpoint>();
		const float arenaWidth = 2280f;
		const float floorY = 60f;
		float halfW = arenaWidth * 0.5f;

		// Main Arena Floor
		CreateStaticPlatform(0f, floorY, arenaWidth, _palette.Accent, false);

		// Side Boundary Walls so player and boss stay inside the expanded arena
		CreateArenaWall(-halfW - 20f, -460f, 40f, 960f);
		CreateArenaWall(halfW + 20f, -460f, 40f, 960f);

		// Multi-tier tactical platforms
		CreateStaticPlatform(-680f, floorY - 125f, 260f, _palette.Accent, true);
		CreateStaticPlatform(680f, floorY - 125f, 260f, _palette.Accent, true);
		CreateStaticPlatform(-340f, floorY - 155f, 240f, _palette.Accent, true);
		CreateStaticPlatform(340f, floorY - 155f, 240f, _palette.Accent, true);
		CreateStaticPlatform(-560f, floorY - 285f, 230f, _palette.Accent, true);
		CreateStaticPlatform(0f, floorY - 285f, 280f, _palette.Accent, true);
		CreateStaticPlatform(560f, floorY - 285f, 230f, _palette.Accent, true);

		// Tactical cover pillars on main floor
		CreateArenaWall(-480f, floorY - 46f, 22f, 76f);
		CreateArenaWall(480f, floorY - 46f, 22f, 76f);

		// Repositioning springs & aerial boost rings
		SpawnSpringPad(-940f, floorY - PlatformThickness * 0.5f, 760f, wideAndBoosted: true);
		SpawnSpringPad(940f, floorY - PlatformThickness * 0.5f, 760f, wideAndBoosted: true);
		SpawnSpringPad(0f, floorY - PlatformThickness * 0.5f, 640f, wideAndBoosted: false);
		SpawnBoostRing(new Vector2(-840f, floorY - 250f), new Vector2(640f, -340f));
		SpawnBoostRing(new Vector2(840f, floorY - 250f), new Vector2(-640f, -340f));

		_respawn = ToGlobal(new Vector2(-820f, floorY - PlatformThickness * 0.5f));
		PlacePlayer(_respawn, 1f);

		_killGlobalY = ToGlobal(new Vector2(0f, floorY + 420f)).Y;
		SetupCameraForHorizontalStage();

		if (_container is null)
		{
			return;
		}

		int bossCycle = Math.Max(0, (_levelNumber / 3) - 1) % 3;
		string bossTitle;
		Color bossAccent;
		if (bossCycle == 0)
		{
			bossTitle = "IL GUARDIANO GEOMETRICO";
			bossAccent = new Color("#38f2ff");
			var guardian = new GeometricGuardian
			{
				Name = "GeometricGuardian",
				Position = new Vector2(360f, floorY - 170f)
			};
			guardian.Configure(
				_levelNumber,
				ToGlobal(new Vector2(-halfW + 60f, 0f)).X,
				ToGlobal(new Vector2(halfW - 60f, 0f)).X,
				ToGlobal(new Vector2(0f, floorY)).Y,
				Player,
				_container);

			guardian.HealthChanged += HandleBossHealthChanged;
			guardian.OnDroppedShards += SpawnChronoShardDrop;
			guardian.BossDefeated += HandleBossDefeated;
			guardian.OnPhase3PlatformCollapse += () =>
			{
				CreateCrumblePlatform(-340f, floorY - 155f, 200f);
				CreateCrumblePlatform(340f, floorY - 155f, 200f);
				ShowToast("PIATTAFORME INTERNE INSTABILI!", PortalColorDeathRun);
			};
			_container.AddChild(guardian);
		}
		else if (bossCycle == 1)
		{
			bossTitle = "TESLA-9";
			bossAccent = new Color("#38f2ff");
			var tesla = new TeslaBoss
			{
				Name = "TeslaBoss",
				Position = new Vector2(380f, floorY - 180f)
			};
			tesla.Configure(
				_levelNumber,
				ToGlobal(new Vector2(-halfW + 60f, 0f)).X,
				ToGlobal(new Vector2(halfW - 60f, 0f)).X,
				ToGlobal(new Vector2(0f, floorY)).Y,
				Player,
				_container);

			tesla.HealthChanged += HandleBossHealthChanged;
			tesla.OnDroppedShards += SpawnChronoShardDrop;
			tesla.BossDefeated += HandleBossDefeated;
			_container.AddChild(tesla);
		}
		else
		{
			bossTitle = "L'OROLOGIO DEL VUOTO";
			bossAccent = new Color("#ffbe3b");
			var clock = new VoidClockBoss
			{
				Name = "VoidClockBoss",
				Position = new Vector2(0f, floorY - 195f)
			};
			clock.Configure(
				_levelNumber,
				ToGlobal(new Vector2(-halfW + 60f, 0f)).X,
				ToGlobal(new Vector2(halfW - 60f, 0f)).X,
				ToGlobal(new Vector2(0f, floorY)).Y,
				Player,
				_container);

			clock.HealthChanged += HandleBossHealthChanged;
			clock.OnDroppedShards += SpawnChronoShardDrop;
			clock.BossDefeated += HandleBossDefeated;
			_container.AddChild(clock);
		}

		if (_bossHudRoot is not null)
		{
			_bossHudRoot.Visible = true;
			if (_bossNameLabel is not null)
			{
				_bossNameLabel.Text = $"{bossTitle} • SETTORE {Math.Max(1, ((_levelNumber - 1) / 3) + 1)} (LV.{_levelNumber:00})";
			}

			if (_bossHpFill is not null)
			{
				_bossHpFill.Size = new Vector2(476f, 8f);
				_bossHpFill.Color = bossAccent;
			}
		}

		TriggerCameraShake(7.5f, 0.35f);
		SoundManager.Instance?.PlayBossWarning();
		ShowToast($"BOSS ARENA! SCONFIGGI {bossTitle}!", bossAccent);
	}

	private void BuildCombatArenaStage(ref Xorshift64 rng)
	{
		_combatArenaActive = true;
		_combatWaveIndex = 0;
		_combatWaveTotal = _levelNumber >= 5 ? 3 : 2;
		_combatWaveCheckTimer = 0.5f;
		_checkpoints = Array.Empty<Checkpoint>();

		const float arenaWidth = 1280f;
		const float floorY = 60f;
		float halfW = arenaWidth * 0.5f;

		CreateStaticPlatform(0f, floorY, arenaWidth, _palette.Accent, false);
		CreateArenaWall(-halfW - 20f, -260f, 40f, 700f);
		CreateArenaWall(halfW + 20f, -260f, 40f, 700f);

		CreateStaticPlatform(-340f, floorY - 120f, 220f, _palette.Accent, true);
		CreateStaticPlatform(340f, floorY - 120f, 220f, _palette.Accent, true);
		CreateStaticPlatform(0f, floorY - 210f, 260f, _palette.Accent, true);
		SpawnSpringPad(-490f, floorY - PlatformThickness * 0.5f, 700f, wideAndBoosted: true);
		SpawnSpringPad(490f, floorY - PlatformThickness * 0.5f, 700f, wideAndBoosted: true);
		SpawnVoidCrystal(new Vector2(-180f, floorY - PlatformThickness * 0.5f - 6f));
		SpawnVoidCrystal(new Vector2(180f, floorY - PlatformThickness * 0.5f - 6f));

		_respawn = ToGlobal(new Vector2(0f, floorY - PlatformThickness * 0.5f));
		PlacePlayer(_respawn, 1f);
		_killGlobalY = ToGlobal(new Vector2(0f, floorY + 380f)).Y;
		SetupCameraForHorizontalStage();

		SpawnCombatWave(ref rng);
	}

	private void SpawnCombatWave(ref Xorshift64 rng)
	{
		if (_container is null || !IsInstanceValid(_container))
		{
			return;
		}

		_combatWaveIndex++;
		int enemyCount = Math.Clamp(3 + _combatWaveIndex + _levelNumber / 3, 3, 7);
		_aliveArenaEnemies = enemyCount;

		for (int i = 0; i < enemyCount; i++)
		{
			float x = rng.Range(-480f, 480f);
			bool aerial = i % 2 == 1;
			float y = aerial ? -120f - rng.Range(0f, 110f) : 44f;

			uint seed32 = (uint)(rng.NextU64() & 0xFFFFFFFFu);
			float NextR()
			{
				seed32 ^= seed32 << 13;
				seed32 ^= seed32 >> 17;
				seed32 ^= seed32 << 5;
				return (seed32 & 0xFFFFFFu) / 16777216f;
			}

			EncounterTheme theme = EnemyPool.PickThemeForLevel(_currentSeed, _levelNumber);
			EnemyArchetype arch = EnemyPool.PickWeighted(_levelNumber, _currentMode, theme, allowGroundRusher: true, preferAerial: aerial, NextR);
			EliteModifier elite = EnemyPool.RollEliteModifier(_levelNumber, RunManager.Instance?.ActiveDifficulty ?? DifficultyTier.Standard, NextR);

			var enemy = new EnemyBase { Position = new Vector2(x, y) };
			enemy.Configure(arch, _levelNumber, Player, _container, elite);
			enemy.SetupPatrolBounds(ToGlobal(new Vector2(-580f, 0f)).X, ToGlobal(new Vector2(580f, 0f)).X);
			enemy.OnDroppedShards += SpawnChronoShardDrop;
			enemy.TreeExited += () =>
			{
				if (_aliveArenaEnemies > 0)
				{
					_aliveArenaEnemies--;
				}
			};
			_container.AddChild(enemy);
		}

		ShowToast($"ONDATA {_combatWaveIndex}/{_combatWaveTotal}!", _palette.Accent);
	}

	private void UpdateCombatArena(float dt)
	{
		if (!_combatArenaActive || _inPortalRoom)
		{
			return;
		}

		_combatWaveCheckTimer -= dt;
		if (_combatWaveCheckTimer > 0f)
		{
			return;
		}

		_combatWaveCheckTimer = 0.25f;
		if (_aliveArenaEnemies > 0 && GetTree()?.GetFirstNodeInGroup(GroupEnemies) is not null)
		{
			return;
		}

		if (_combatWaveIndex < _combatWaveTotal)
		{
			var rng = new Xorshift64(_currentSeed ^ (ulong)(_combatWaveIndex * 9973));
			SpawnCombatWave(ref rng);
		}
		else
		{
			_combatArenaActive = false;
			if (Vitality is not null && IsInstanceValid(Vitality))
			{
				Vitality.ModifyVitality(15f);
				Vitality.IsDecayPaused = true;
			}

			var chest = new RelicChest();
			chest.Setup(new Vector2(-140f, 60f - PlatformThickness * 0.5f - 12f), ShrineKind.RelicChest);
			chest.Activated += _ =>
			{
				StatSheet? stats = Player?.GetNodeOrNull<StatSheet>(StatSheetNodePath);
				_draftOverlay?.OpenDraft("PREMIO ARENA • Scegli una Reliquia", stats, Vitality, boostRarity: true);
			};
			_container?.AddChild(chest);

			SpawnBossArenaExitPortal();
			ShowToast("ARENA COMPLETATA! +15s & RELIQUIA!", new Color("#4ef29b"));
		}
	}

	private void BuildSanctuaryStage(ref Xorshift64 rng)
	{
		_checkpoints = Array.Empty<Checkpoint>();
		const float width = 1100f;
		const float floorY = 60f;
		float halfW = width * 0.5f;

		CreateStaticPlatform(0f, floorY, width, new Color("#4ef29b"), false);
		CreateArenaWall(-halfW - 20f, -220f, 40f, 600f);
		CreateArenaWall(halfW + 20f, -220f, 40f, 600f);

		if (Vitality is not null && IsInstanceValid(Vitality))
		{
			Vitality.IsDecayPaused = true;
		}

		_respawn = ToGlobal(new Vector2(-380f, floorY - PlatformThickness * 0.5f));
		PlacePlayer(_respawn, 1f);
		_killGlobalY = ToGlobal(new Vector2(0f, floorY + 380f)).Y;
		SetupCameraForHorizontalStage();

		float surfaceY = floorY - PlatformThickness * 0.5f;
		SpawnChronoFountain(_container!, new Vector2(-180f, surfaceY - 12f));
		SpawnWeaponPedestal(_container!, new Vector2(0f, surfaceY - 12f), ref rng);

		var chest = new RelicChest();
		chest.Setup(new Vector2(160f, surfaceY - 12f), ShrineKind.RelicChest);
		chest.Activated += _ =>
		{
			StatSheet? stats = Player?.GetNodeOrNull<StatSheet>(StatSheetNodePath);
			_draftOverlay?.OpenDraft("ALTARE DEL SANTUARIO • Scegli una Reliquia", stats, Vitality, boostRarity: true);
		};
		_container?.AddChild(chest);

		var exitGoal = new LevelGoal();
		exitGoal.Setup(new Vector2(390f, surfaceY - 30f), new Color("#4ef29b"));
		Action handler = () => CallDeferred(MethodName.EnterPortalChoiceRoom, false, false);
		exitGoal.Reached += handler;
		_container?.AddChild(exitGoal);
		_portalBindings.Add((exitGoal, handler));

		ShowToast("SANTUARIO DEL VUOTO • TEMPO IN PAUSA", new Color("#4ef29b"));
	}

	private void BuildTreasureRoomStage(ref Xorshift64 rng)
	{
		_checkpoints = Array.Empty<Checkpoint>();
		const float width = 1040f;
		const float floorY = 60f;
		float halfW = width * 0.5f;

		CreateStaticPlatform(0f, floorY, width, new Color("#ffbe3b"), false);
		CreateArenaWall(-halfW - 20f, -220f, 40f, 600f);
		CreateArenaWall(halfW + 20f, -220f, 40f, 600f);

		if (Vitality is not null && IsInstanceValid(Vitality))
		{
			Vitality.IsDecayPaused = true;
		}

		_respawn = ToGlobal(new Vector2(-380f, floorY - PlatformThickness * 0.5f));
		PlacePlayer(_respawn, 1f);
		_killGlobalY = ToGlobal(new Vector2(0f, floorY + 380f)).Y;
		SetupCameraForHorizontalStage();

		float surfaceY = floorY - PlatformThickness * 0.5f;
		SpawnProstheticPedestal(_container!, new Vector2(-120f, surfaceY - 12f));
		SpawnShardCluster(new Vector2(0f, surfaceY - 20f), 6);

		var chest = new RelicChest();
		chest.Setup(new Vector2(130f, surfaceY - 12f), ShrineKind.RelicChest);
		chest.Activated += _ =>
		{
			StatSheet? stats = Player?.GetNodeOrNull<StatSheet>(StatSheetNodePath);
			_draftOverlay?.OpenDraft("TESORO DEL VUOTO • Scegli una Reliquia", stats, Vitality, boostRarity: true);
		};
		_container?.AddChild(chest);

		var exitGoal = new LevelGoal();
		exitGoal.Setup(new Vector2(360f, surfaceY - 30f), new Color("#ffbe3b"));
		Action handler = () => CallDeferred(MethodName.EnterPortalChoiceRoom, false, false);
		exitGoal.Reached += handler;
		_container?.AddChild(exitGoal);
		_portalBindings.Add((exitGoal, handler));

		ShowToast("STANZA DEL TESORO • PROTESI & RELIQUIA", new Color("#ffbe3b"));
	}

	private void BuildMerchantRoomStage(ref Xorshift64 rng)
	{
		_checkpoints = Array.Empty<Checkpoint>();
		const float width = 1080f;
		const float floorY = 60f;
		float halfW = width * 0.5f;

		CreateStaticPlatform(0f, floorY, width, new Color("#b88cff"), false);
		CreateArenaWall(-halfW - 20f, -220f, 40f, 600f);
		CreateArenaWall(halfW + 20f, -220f, 40f, 600f);

		if (Vitality is not null && IsInstanceValid(Vitality))
		{
			Vitality.IsDecayPaused = true;
		}

		_respawn = ToGlobal(new Vector2(-380f, floorY - PlatformThickness * 0.5f));
		PlacePlayer(_respawn, 1f);
		_killGlobalY = ToGlobal(new Vector2(0f, floorY + 380f)).Y;
		SetupCameraForHorizontalStage();

		float surfaceY = floorY - PlatformThickness * 0.5f;
		SpawnPortalRoomMerchant(_container!, new Vector2(-120f, surfaceY - 12f));
		SpawnPactAltar(_container!, new Vector2(130f, surfaceY - 12f), ref rng);

		var exitGoal = new LevelGoal();
		exitGoal.Setup(new Vector2(380f, surfaceY - 30f), new Color("#b88cff"));
		Action handler = () => CallDeferred(MethodName.EnterPortalChoiceRoom, false, false);
		exitGoal.Reached += handler;
		_container?.AddChild(exitGoal);
		_portalBindings.Add((exitGoal, handler));

		ShowToast("MERCATO DEL VUOTO • NEGOZIO & ALTARE DEL PATTO", new Color("#b88cff"));
	}

	private void SpawnSecretAlcoveAndSwitch(float anchorX, float anchorY, float dir, ref Xorshift64 rng)
	{
		if (_container is null || !IsInstanceValid(_container))
		{
			return;
		}

		// 1) Secret elevated platform with a cracked illusory wall hiding Chrono Cores & Lore Terminal
		float alcoveX = anchorX - dir * rng.Range(180f, 340f);
		float alcoveY = anchorY - 148f;
		CreateStaticPlatform(alcoveX, alcoveY, 210f, new Color("#4ef29b"), true);

		var wall = new SecretWall();
		wall.Setup(new Vector2(alcoveX - dir * 52f, alcoveY - PlatformThickness * 0.5f - 36f), 22f, 72f, _palette.PlatformFill, _palette.PlatformBorder);
		_container.AddChild(wall);

		var core = new ChronoCorePickup();
		core.Setup(new Vector2(alcoveX + dir * 24f, alcoveY - PlatformThickness * 0.5f - 22f), _currentMode == StageMode.DeathRun ? 6 : 3);
		_container.AddChild(core);

		var lore = new RelicChest();
		lore.Setup(new Vector2(alcoveX + dir * 68f, alcoveY - PlatformThickness * 0.5f - 12f), ShrineKind.LoreTerminal);
		int loreIdx = rng.RangeInt(0, 4);
		lore.Activated += _ =>
		{
			string[] logs =
			{
				"LOG #04: «Il Vuoto misura il valore di un'anima in secondi.»",
				"LOG #11: «Le protesi non sostituiscono la carne: la sincronizzano.»",
				"LOG #27: «Tesla-9 continua a ruotare anche dopo il blackout del Settore 2.»",
				"LOG #42: «L'Orologio del Vuoto non segna l'ora: segna quanto resta.»"
			};
			ShowToast(logs[loreIdx], new Color("#38f2ff"));
			RunManager.Instance?.AddShards(4);
		};
		_container.AddChild(lore);

		// 2) Hidden temporal switch unlocking a vault chest below/ahead
		float switchX = anchorX - dir * rng.Range(420f, 620f);
		float switchY = anchorY - 90f;
		var sw = new ChronoSwitch();
		sw.Setup(new Vector2(switchX, switchY));
		float vaultX = anchorX + dir * 35f;
		float vaultY = anchorY - PlatformThickness * 0.5f - 12f;
		sw.SwitchActivated += () =>
		{
			if (_container is null || !IsInstanceValid(_container)) return;
			SpawnShardCluster(new Vector2(vaultX, vaultY - 12f), 5);
			var vaultChest = new RelicChest();
			vaultChest.Setup(new Vector2(vaultX + dir * 40f, vaultY), ShrineKind.RelicChest);
			vaultChest.Activated += _ =>
			{
				StatSheet? stats = Player?.GetNodeOrNull<StatSheet>(StatSheetNodePath);
				_draftOverlay?.OpenDraft("CAVEAU SEGRETO • Reliquia Rara+", stats, Vitality, boostRarity: true);
			};
			_container.AddChild(vaultChest);
		};
		_container.AddChild(sw);
	}

	private void CreateArenaWall(float x, float y, float width, float height)
	{
		if (_container is null)
		{
			return;
		}

		var wall = new StaticBody2D
		{
			Position = new Vector2(x, y),
			CollisionLayer = WorldLayer,
			CollisionMask = 0
		};
		wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new Vector2(width, height) } });

		Color fill = _palette.PlatformFill;
		Color border = _palette.Accent;
		wall.Draw += () =>
		{
			wall.DrawRect(new Rect2(-width * 0.5f, -height * 0.5f, width, height), fill);
			wall.DrawRect(new Rect2(-width * 0.5f, -height * 0.5f, width, height), border, false, 1.5f);
		};
		_container.AddChild(wall);
	}

	private void HandleBossHealthChanged(float current, float max)
	{
		if (_bossHpFill is null || max <= 0f)
		{
			return;
		}

		float ratio = Mathf.Clamp(current / max, 0f, 1f);
		_bossHpFill.Size = new Vector2(476f * ratio, 8f);
		if (ratio <= 0.5f)
		{
			_bossHpFill.Color = new Color("#ffbe3b");
		}
	}

	private void HandleBossDefeated(Vector2 globalPos)
	{
		_bossActive = false;
		if (_bossHudRoot is not null)
		{
			_bossHudRoot.Visible = false;
		}

		if (Vitality is not null && IsInstanceValid(Vitality))
		{
			Vitality.ModifyVitality(25f);
			Vitality.IsDecayPaused = true;
		}

		TriggerCameraShake(11f, 0.35f);
		SaveManager.Instance?.AddCores(10);
		ShowToast("BOSS SCONFITTO! +25s, +10 NUCLEI & RELIQUIA EPICA!", new Color("#ffbe3b"));

		if (_container is not null && IsInstanceValid(_container))
		{
			SpawnProstheticPedestal(_container, new Vector2(-130f, 48f));
		}

		StatSheet? stats = Player?.GetNodeOrNull<StatSheet>(StatSheetNodePath);
		if (_draftOverlay is not null)
		{
			_draftOverlay.OpenDraft(
				"BOTTINO DEL BOSS • Scegli una Reliquia Potenziata",
				stats,
				Vitality,
				boostRarity: true,
				onClosed: SpawnBossArenaExitPortal);
		}
		else
		{
			SpawnBossArenaExitPortal();
		}
	}

	private void SpawnBossArenaExitPortal()
	{
		if (_container is null || !IsInstanceValid(_container))
		{
			return;
		}

		var exitGoal = new LevelGoal();
		exitGoal.Setup(new Vector2(0f, 22f), new Color("#ffbe3b"));
		Action handler = () => CallDeferred(MethodName.EnterPortalChoiceRoom, false, false);
		exitGoal.Reached += handler;
		_container.AddChild(exitGoal);
		_portalBindings.Add((exitGoal, handler));

		var lbl = new Label
		{
			Text = "VARCO DEL VUOTO",
			Position = new Vector2(-100f, -24f),
			CustomMinimumSize = new Vector2(200f, 16f),
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		lbl.AddThemeFontSizeOverride("font_size", 11);
		lbl.AddThemeColorOverride("font_color", new Color("#ffbe3b"));
		_container.AddChild(lbl);

		ShowToast("RACCOGLI I FRAMMENTI E RAGGIUNGI IL VARCO!", new Color("#ffbe3b"));
	}

	private void SpawnTacticalEnemySquad(float platX, float surfaceY, float width, bool isDeathRun, ref Xorshift64 rng)
	{
		if (_container is null) return;

		int squadSize = width >= 260f ? 3 : 2;
		for (int i = 0; i < squadSize; i++)
		{
			float offset = (i - (squadSize - 1) * 0.5f) * MathF.Min(78f, width * 0.28f);
			SpawnProceduralEnemyOnPlatform(platX + offset, surfaceY, width * 0.65f, isDeathRun, ref rng);
		}
	}

	private void SpawnProceduralEnemyOnPlatform(float platX, float surfaceY, float width, bool isDeathRun, ref Xorshift64 rng)
	{
		if (_container is null)
		{
			return;
		}

		float rollVal = 0f;
		// Local RNG wrapper using SplitMix/Xorshift via local state
		uint seed32 = (uint)(rng.NextU64() & 0xFFFFFFFFu);
		float NextR()
		{
			seed32 ^= seed32 << 13;
			seed32 ^= seed32 >> 17;
			seed32 ^= seed32 << 5;
			return (seed32 & 0xFFFFFFu) / 16777216f;
		}

		EncounterTheme theme = EnemyPool.PickThemeForLevel(_currentSeed, _levelNumber);
		EnemyArchetype arch = EnemyPool.PickWeighted(_levelNumber, _currentMode, theme, allowGroundRusher: !isDeathRun, preferAerial: false, NextR);
		EliteModifier elite = EnemyPool.RollEliteModifier(_levelNumber, RunManager.Instance?.ActiveDifficulty ?? DifficultyTier.Standard, NextR);
		rollVal = NextR();
		_ = rollVal;

		bool hovering = arch is EnemyArchetype.HoverFlier or EnemyArchetype.VoidBomber or EnemyArchetype.Summoner;
		var enemy = new EnemyBase();
		enemy.Configure(arch, _levelNumber, Player, _container, elite);
		enemy.Position = new Vector2(platX, hovering ? surfaceY - 72f : surfaceY - enemy.VisualHalfHeight - 1f);

		float margin = enemy.VisualHalfWidth + 8f;
		float minX = ToGlobal(new Vector2(platX - width * 0.5f + margin, 0f)).X;
		float maxX = ToGlobal(new Vector2(platX + width * 0.5f - margin, 0f)).X;
		enemy.SetupPatrolBounds(minX, maxX);
		enemy.OnDroppedShards += SpawnChronoShardDrop;
		if (elite != EliteModifier.None)
		{
			enemy.OnDroppedShards += (pos, _c) => SpawnOrb(ToLocal(pos + new Vector2(0f, -14f)));
		}
		_container.AddChild(enemy);
	}

	private void TrySpawnRelicChest(float x, float surfaceY, ref Xorshift64 rng)
	{
		if (_container is null || _chestsSpawnedThisLevel >= 1 || rng.NextFloat() >= 0.28f)
		{
			return;
		}

		_chestsSpawnedThisLevel++;
		var chest = new RelicChest();
		chest.Setup(new Vector2(x, surfaceY - 12f), ShrineKind.RelicChest);
		chest.Activated += _ =>
		{
			StatSheet? stats = Player?.GetNodeOrNull<StatSheet>(StatSheetNodePath);
			_draftOverlay?.OpenDraft("SCRIGNO DEL VUOTO • Scegli una Reliquia", stats, Vitality, boostRarity: false);
		};
		_container.AddChild(chest);
	}

	private void SpawnPortalRoomMerchant(Node2D roomParent, Vector2 localSurfacePos)
	{
		var merchant = new RelicChest();
		merchant.Setup(localSurfacePos, ShrineKind.VoidMerchant);
		merchant.Activated += _ =>
		{
			StatSheet? stats = Player?.GetNodeOrNull<StatSheet>(StatSheetNodePath);
			_shopOverlay?.OpenShop(stats, Vitality, _draftOverlay);
		};
		roomParent.AddChild(merchant);
	}

	private void SpawnWeaponPedestal(Node2D roomParent, Vector2 localPos, ref Xorshift64 rng)
	{
		var ped = new RelicChest();
		ped.Setup(localPos, ShrineKind.WeaponPedestal);
		ulong seedSnap = rng.NextU64();
		ped.Activated += _ =>
		{
			if (RunManager.Instance is null)
			{
				return;
			}

			var unlocked = RunManager.Instance.UnlockedWeapons;
			WeaponKind? newWeapon = null;
			WeaponKind[] all = { WeaponKind.ScatterNova, WeaponKind.RailLance, WeaponKind.VoidGlaive, WeaponKind.PulseCarbine };
			int startIdx = (int)(seedSnap % (ulong)all.Length);
			for (int i = 0; i < all.Length; i++)
			{
				WeaponKind candidate = all[(startIdx + i) % all.Length];
				bool alreadyHas = false;
				for (int j = 0; j < unlocked.Count; j++)
				{
					if (unlocked[j] == candidate)
					{
						alreadyHas = true;
						break;
					}
				}

				if (!alreadyHas)
				{
					newWeapon = candidate;
					break;
				}
			}

			if (newWeapon.HasValue)
			{
				RunManager.Instance.UnlockOrSelectWeapon(newWeapon.Value);
				SoundManager.Instance?.PlayRelicPickup();
				ShowToast($"NUOVA ARMA: {RunManager.GetWeaponDisplayName(newWeapon.Value)}!", new Color("#38f2ff"));
			}
			else
			{
				RunManager.Instance.UpgradeWeapon();
				SoundManager.Instance?.PlayRelicPickup();
				ShowToast($"ARMA POTENZIATA +{RunManager.Instance.WeaponUpgradeLevel} (+16% DMG)!", new Color("#ffbe3b"));
			}
		};
		roomParent.AddChild(ped);
	}

	private void SpawnChronoFountain(Node2D roomParent, Vector2 localPos)
	{
		var fountain = new RelicChest();
		fountain.Setup(localPos, ShrineKind.ChronoFountain);
		fountain.Activated += _ =>
		{
			StatSheet? stats = Player?.GetNodeOrNull<StatSheet>(StatSheetNodePath);
			stats?.AddModifier(new StatModifier(StatType.MaxVitality, ModifierOperation.FlatAdd, 10f, new StringName("sanctuary_maxvit")));
			Vitality?.ModifyVitality(30f);
			SoundManager.Instance?.PlayOrbPickup();
			ShowToast("+30s VITALITÀ & +10 MAX!", new Color("#4ef29b"));
		};
		roomParent.AddChild(fountain);
	}

	private void SpawnPactAltar(Node2D roomParent, Vector2 localPos, ref Xorshift64 rng)
	{
		var altar = new RelicChest();
		altar.Setup(localPos, ShrineKind.PactAltar);
		bool giveProsthetic = rng.NextFloat() < 0.45f;
		altar.Activated += _ =>
		{
			if (Vitality is null || !IsInstanceValid(Vitality) || Player is null || !IsInstanceValid(Player))
			{
				return;
			}

			float maxVit = Player.GetNodeOrNull<StatSheet>(StatSheetNodePath)?.GetStat(StatType.MaxVitality) ?? 100f;
			float cost = MathF.Round(maxVit * 0.18f);
			if (Vitality.CurrentVitality <= cost + 5f)
			{
				ShowToast("VITALITÀ INSUFFICIENTE PER IL PATTO!", PortalColorDeathRun);
				return;
			}

			Vitality.ModifyVitality(-cost);
			SoundManager.Instance?.PlayBossWarning();
			ShowToast($"PATTO SANCITO (-{cost:0}s VITALITÀ)!", new Color("#ff3b5c"));

			if (giveProsthetic && Player is CharacterBody2d pb)
			{
				_draftOverlay?.OpenProstheticDraft("PATTO DEL SANGUE • Scegli una Protesi", pb);
			}
			else
			{
				StatSheet? stats = Player.GetNodeOrNull<StatSheet>(StatSheetNodePath);
				_draftOverlay?.OpenDraft("PATTO DEL SANGUE • Oggetto Raro/Corrotto", stats, Vitality, boostRarity: true);
			}
		};
		roomParent.AddChild(altar);
	}

	private void SpawnProstheticPedestal(Node2D roomParent, Vector2 localPos)
	{
		var ped = new RelicChest();
		ped.Setup(localPos, ShrineKind.ProstheticPedestal);
		ped.Activated += _ =>
		{
			if (Player is CharacterBody2d pb)
			{
				_draftOverlay?.OpenProstheticDraft("PIEDISTALLO PROTESICO • Scegli 1 Innesto su 2", pb);
			}
		};
		roomParent.AddChild(ped);
	}

	private void SpawnVoidCrystal(Vector2 localPos)
	{
		if (_container is null || !IsInstanceValid(_container))
		{
			return;
		}

		var crystal = new VoidCrystal();
		crystal.Setup(localPos);
		crystal.OnShattered += SpawnChronoShardDrop;
		_container.AddChild(crystal);
	}

	private void HandleWeaponChangedHud(WeaponKind weapon)
	{
		if (_weaponHudLabel is null || !IsInstanceValid(_weaponHudLabel))
		{
			return;
		}

		int lvl = RunManager.Instance?.WeaponUpgradeLevel ?? 0;
		string tier = lvl > 0 ? $" +{lvl}" : string.Empty;
		string switchHint = (RunManager.Instance?.UnlockedWeapons.Count ?? 1) > 1 ? " [Q]" : string.Empty;
		_weaponHudLabel.Text = $"ARMA: {RunManager.GetWeaponDisplayName(weapon)}{tier}{switchHint}  •  [TAB] BUILD";
	}

	private void HandleSynergyAwakenedHud(string _id, string title)
	{
		SoundManager.Instance?.PlayRelicPickup();
		ShowToast($"SINERGIA ATTIVA: {title}!", new Color("#ffbe3b"));
		if (_synergiesHudLabel is not null && IsInstanceValid(_synergiesHudLabel) && RunManager.Instance is not null)
		{
			_synergiesHudLabel.Visible = RunManager.Instance.ActiveSynergies.Count > 0;
			_synergiesHudLabel.Text = "★ " + string.Join(" • ", RunManager.Instance.ActiveSynergies);
		}
	}

	private void HandleStyleChangedHud(StyleRank rank, float progress)
	{
		if (_styleRankLabel is not null && IsInstanceValid(_styleRankLabel))
		{
			Color col = rank switch
			{
				StyleRank.SS => new Color("#ff5cf4"),
				StyleRank.S => new Color("#ffbe3b"),
				StyleRank.A => new Color("#ff3b5c"),
				StyleRank.B => new Color("#4ef29b"),
				StyleRank.C => new Color("#38f2ff"),
				_ => new Color("#94a3b8")
			};
			_styleRankLabel.Text = $"STYLE: {RunManager.GetStyleRankName(rank)}";
			_styleRankLabel.AddThemeColorOverride("font_color", col);
			if (_styleDecayFill is not null && IsInstanceValid(_styleDecayFill))
			{
				_styleDecayFill.Size = new Vector2(120f * Mathf.Clamp(progress, 0f, 1f), 4f);
				_styleDecayFill.Color = col;
			}
		}
	}

	private void RefreshProstheticsHud()
	{
		if (_prostheticsHudLabel is null || !IsInstanceValid(_prostheticsHudLabel)) return;
		if (Player is not CharacterBody2d pb || pb.Prosthetics is null) return;

		var parts = new List<string>(4);
		foreach (var kv in pb.Prosthetics.Equipped)
		{
			parts.Add($"[{ProstheticCatalog.GetSlotLabel(kv.Key)[0]}] {kv.Value.Title}");
		}
		_prostheticsHudLabel.Text = parts.Count > 0 ? string.Join(" • ", parts) : string.Empty;
	}

	private void SpawnChronoShardDrop(Vector2 globalPos, int count)
	{
		if (_container is null || !IsInstanceValid(_container))
		{
			return;
		}

		Vector2 localCenter = _container.ToLocal(globalPos);
		for (int i = 0; i < count; i++)
		{
			var shard = new ChronoShard();
			Vector2 popVel = new((float)GD.RandRange(-110f, 110f), (float)GD.RandRange(-150f, -45f));
			shard.Setup(localCenter, 1, popVel);
			_container.AddChild(shard);
		}
	}

	private void SpawnShardCluster(Vector2 localPos, int count)
	{
		if (_container is null)
		{
			return;
		}

		for (int i = 0; i < count; i++)
		{
			var shard = new ChronoShard();
			shard.Setup(localPos + new Vector2((i - (count - 1) * 0.5f) * 18f, 0f), 1);
			_container.AddChild(shard);
		}
	}

	private void HandleShardsChanged(int total)
	{
		if (_shardsHudLabel is not null && IsInstanceValid(_shardsHudLabel))
		{
			_shardsHudLabel.Text = $"SCARTI: {total}";
		}
		if (_coresHudLabel is not null && IsInstanceValid(_coresHudLabel) && SaveManager.Instance is not null)
		{
			_coresHudLabel.Text = $"NUCLEI: {SaveManager.Instance.ChronoCores}";
		}
	}

	private void HandleComboChanged(int combo, float normalized)
	{
		if (_comboHudLabel is null || !IsInstanceValid(_comboHudLabel) || combo == _lastDisplayedCombo)
		{
			return;
		}

		_lastDisplayedCombo = combo;
		if (combo <= 0)
		{
			_comboHudLabel.Visible = false;
			return;
		}

		_comboHudLabel.Visible = true;
		int pct = Mathf.RoundToInt((RunManager.Instance?.ComboDamageMultiplier ?? 1f) * 100f - 100f);
		_comboHudLabel.Text = pct > 0 && RunManager.Instance?.HasRelic("void_hunger") == true
			? $"COMBO x{combo}  (+{pct}% DMG)"
			: $"COMBO x{combo}";
	}

	private void UpdateNoHitHudBadge()
	{
		if (_noHitHudLabel is null || !IsInstanceValid(_noHitHudLabel))
		{
			return;
		}

		bool active = Vitality is not null && IsInstanceValid(Vitality) && Vitality.IsNoHitBonusActive;
		if (active != _lastNoHitVisible)
		{
			_lastNoHitVisible = active;
			_noHitHudLabel.Visible = active;
		}
	}

	private void HandleItemAcquiredHud(Resource _item)
	{
		RefreshRelicsHud();
	}

	private void RefreshRelicsHud()
	{
		if (_relicsHudLabel is null || !IsInstanceValid(_relicsHudLabel) || RunManager.Instance is null)
		{
			return;
		}

		IReadOnlyList<Resource> items = RunManager.Instance.AcquiredItems;
		if (items.Count == 0)
		{
			_relicsHudLabel.Text = string.Empty;
			return;
		}

		var counts = new Dictionary<string, (string Title, int Count)>();
		for (int i = 0; i < items.Count; i++)
		{
			if (items[i] is RelicResource r)
			{
				if (counts.TryGetValue(r.RelicId, out var existing))
				{
					counts[r.RelicId] = (existing.Title, existing.Count + 1);
				}
				else
				{
					counts[r.RelicId] = (r.Title, 1);
				}
			}
		}

		var parts = new List<string>(counts.Count);
		foreach (var kv in counts)
		{
			parts.Add(kv.Value.Count > 1 ? $"{kv.Value.Title} x{kv.Value.Count}" : kv.Value.Title);
		}

		_relicsHudLabel.Text = "RELIQUIE: " + string.Join(" • ", parts);
	}

	private void HandleDamageDealtPopup(Vector2 worldPos, float amount, bool isCrit)
	{
		string txt = isCrit ? $"{amount:0}!" : $"{amount:0}";
		Color col = isCrit ? new Color("#ffbe3b") : new Color("#eef2ff");
		SpawnWorldTextPopup(worldPos, txt, col, isCrit ? 15 : 12);
	}

	private void HandleWorldPopupRequested(Vector2 worldPos, string text, Color color)
	{
		SpawnWorldTextPopup(worldPos, text, color, 12);
	}

	private void SpawnWorldTextPopup(Vector2 worldPos, string text, Color color, int fontSize)
	{
		if (_container is null || !IsInstanceValid(_container))
		{
			return;
		}

		Vector2 localPos = _container.ToLocal(worldPos);
		var lbl = new Label
		{
			Text = text,
			Position = localPos + new Vector2(-50f, -10f),
			CustomMinimumSize = new Vector2(100f, 16f),
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore,
			ZIndex = 18
		};
		lbl.AddThemeFontSizeOverride("font_size", fontSize);
		lbl.AddThemeColorOverride("font_color", color);
		_container.AddChild(lbl);

		Tween tw = lbl.CreateTween();
		tw.SetParallel(true);
		tw.TweenProperty(lbl, PopupPosYPath, lbl.Position.Y - 24f, 0.55f);
		tw.TweenProperty(lbl, PopupAlphaPath, 0.0f, 0.55f);
		tw.SetParallel(false);
		tw.TweenCallback(Callable.From(lbl.QueueFree));
	}

	private void BuildMetaShopSection(VBoxContainer parent)
	{
		var divider = new ColorRect
		{
			CustomMinimumSize = new Vector2(520f, 1f),
			Color = new Color("#38f2ff", 0.35f)
		};
		parent.AddChild(divider);

		var header = new Label
		{
			Text = "OFFICINA DEL VUOTO (POTENZIAMENTI PERMANENTI)",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		header.AddThemeFontSizeOverride("font_size", 14);
		header.AddThemeColorOverride("font_color", new Color("#b88cff"));
		parent.AddChild(header);

		_metaEchoesLabel = new Label
		{
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_metaEchoesLabel.AddThemeFontSizeOverride("font_size", 13);
		_metaEchoesLabel.AddThemeColorOverride("font_color", new Color("#38f2ff"));
		parent.AddChild(_metaEchoesLabel);

		var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(540f, 220f) };
		parent.AddChild(scroll);

		_metaShopContainer = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		_metaShopContainer.AddThemeConstantOverride("separation", 6);
		scroll.AddChild(_metaShopContainer);
	}

	private void RefreshMetaShopUi(int earnedEchoes)
	{
		if (_metaEchoesLabel is not null && MetaProgression.Instance is not null)
		{
			_metaEchoesLabel.Text = $"Nuclei Chrono: {MetaProgression.Instance.VoidEchoes}  (+{earnedEchoes} guadagnati)  •  Record: Lv.{MetaProgression.Instance.BestLevel}";
		}

		if (_metaShopContainer is null || MetaProgression.Instance is null)
		{
			return;
		}

		foreach (Node child in _metaShopContainer.GetChildren())
		{
			child.QueueFree();
		}

		foreach (MetaUpgradeDefinition def in MetaProgression.Definitions)
		{
			int rank = MetaProgression.Instance.GetRank(def.Id);
			int cost = MetaProgression.Instance.GetCost(def.Id);
			bool maxed = rank >= def.MaxRank;

			var btn = new Button
			{
				CustomMinimumSize = new Vector2(520f, 32f),
				Disabled = maxed || !MetaProgression.Instance.CanAfford(def.Id),
				Text = maxed
					? $"{def.Title} [MAX {rank}/{def.MaxRank}] — {def.Description}"
					: $"{def.Title} [{rank}/{def.MaxRank}] ({cost} Nuclei) — {def.Description}"
			};

			MetaUpgradeId upgradeId = def.Id;
			btn.Pressed += () =>
			{
				if (MetaProgression.Instance?.TryBuyUpgrade(upgradeId) == true)
				{
					SoundManager.Instance?.PlayRelicPickup();
					RefreshMetaShopUi(0);
				}
			};
			_metaShopContainer.AddChild(btn);
		}
	}
}
