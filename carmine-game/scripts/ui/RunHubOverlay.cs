using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Resources;
using CarmineGame.Roguelike;
using Godot;

namespace CarmineGame.UI;

/// <summary>
/// Full-screen Minimal Main Menu &amp; Pre-Run Hub overlay with animated geometric backdrop,
/// 4 Playable Characters selector, 4 Difficulty Ascensions, Meta-Progression / Prosthetic Unlocks,
/// Relic &amp; Synergy Codex, Settings, and Exit.
/// </summary>
public partial class RunHubOverlay : CanvasLayer
{
	private static readonly Color BgColor = new(0.03f, 0.04f, 0.07f, 0.94f);
	private static readonly Color PanelBg = new("#0e121e");
	private static readonly Color AccentCyan = new("#38f2ff");
	private static readonly Color AccentMint = new("#4ef29b");
	private static readonly Color AccentAmber = new("#ffbe3b");
	private static readonly Color AccentViolet = new("#b88cff");
	private static readonly Color AccentCrimson = new("#ff3b5c");

	private Node2D? _bgAnimNode;
	private float _animTime;

	private Control? _mainView;
	private Control? _charactersView;
	private Control? _difficultyView;
	private Control? _workshopView;
	private Control? _codexView;

	private Label? _recordLabel;
	private Label? _selectedSummaryLabel;
	private LineEdit? _seedInput;
	private Button? _startBtn;

	private VBoxContainer? _charactersList;
	private Label? _charCoresLabel;
	private VBoxContainer? _difficultyList;
	private Label? _diffCoresLabel;
	private Label? _workshopEchoesLabel;
	private VBoxContainer? _workshopList;
	private VBoxContainer? _codexList;

	private CharacterId _selectedCharacter = CharacterId.Vector;
	private DifficultyTier _selectedDifficulty = DifficultyTier.Standard;
	private Action<ulong?, CharacterId, DifficultyTier>? _onStartRun;
	private bool _wasPausedBefore;

	private readonly List<RelicSummary> _relicBuffer = new();
	private readonly List<SynergySummary> _synergyBuffer = new();
	private readonly List<ProstheticData> _prostheticBuffer = new();

	public bool IsOpen => Visible;

	public override void _Ready()
	{
		Layer = 28;
		Visible = false;
		ProcessMode = ProcessModeEnum.Always;
		BuildUi();
	}

	public override void _ExitTree()
	{
		if (Visible && IsInsideTree())
		{
			GetTree().Paused = _wasPausedBefore;
		}

		_onStartRun = null;
	}

	public override void _Process(double delta)
	{
		if (!Visible)
		{
			return;
		}

		_animTime += (float)delta;
		_bgAnimNode?.QueueRedraw();
	}

	public override void _UnhandledKeyInput(InputEvent @event)
	{
		if (!Visible || @event is not InputEventKey { Pressed: true, Echo: false } key)
		{
			return;
		}

		if (key.PhysicalKeycode == Key.Escape)
		{
			bool inSub = (_charactersView?.Visible == true) || (_difficultyView?.Visible == true) || (_workshopView?.Visible == true) || (_codexView?.Visible == true);
			if (inSub)
			{
				GetViewport().SetInputAsHandled();
				ShowMainView();
			}
		}
		else if (key.PhysicalKeycode is Key.Enter or Key.KpEnter && _mainView is not null && _mainView.Visible)
		{
			if (_seedInput is null || !_seedInput.HasFocus())
			{
				GetViewport().SetInputAsHandled();
				StartRunPressed();
			}
		}
	}

	public void OpenHub(Action<ulong?, CharacterId, DifficultyTier> onStartRun)
	{
		if (!IsInsideTree())
		{
			return;
		}

		_onStartRun = onStartRun;
		if (SaveManager.Instance is not null)
		{
			_selectedCharacter = SaveManager.Instance.SelectedCharacter;
			_selectedDifficulty = SaveManager.Instance.SelectedDifficulty;
		}

		SoundManager.Instance?.SetMusicContext(MusicContext.Menu, 1.0f);
		_wasPausedBefore = GetTree().Paused;
		GetTree().Paused = true;
		Visible = true;
		ShowMainView();
	}

	private void BuildUi()
	{
		AddChild(new ColorRect { AnchorRight = 1f, AnchorBottom = 1f, Color = BgColor });

		_bgAnimNode = new Node2D { ZIndex = 0 };
		_bgAnimNode.Draw += DrawAnimatedBackdrop;
		AddChild(_bgAnimNode);

		var center = new CenterContainer { AnchorRight = 1f, AnchorBottom = 1f };
		AddChild(center);

		var panel = new PanelContainer { CustomMinimumSize = new Vector2(820f, 560f) };
		panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
		{
			BgColor = PanelBg,
			BorderColor = new Color(AccentCyan, 0.72f),
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 8,
			CornerRadiusTopRight = 8,
			CornerRadiusBottomRight = 8,
			CornerRadiusBottomLeft = 8,
			ContentMarginLeft = 28,
			ContentMarginTop = 22,
			ContentMarginRight = 28,
			ContentMarginBottom = 22
		});
		center.AddChild(panel);

		BuildMainView(panel);
		BuildCharactersView(panel);
		BuildDifficultyView(panel);
		BuildWorkshopView(panel);
		BuildCodexView(panel);
	}

	private void DrawAnimatedBackdrop()
	{
		if (_bgAnimNode is null) return;
		Vector2 vp = GetViewport()?.GetVisibleRect().Size ?? new Vector2(1280f, 720f);
		const float cell = 64f;
		float ox = -Mathf.PosMod(_animTime * 22f, cell);
		float oy = -Mathf.PosMod(_animTime * 14f, cell);

		Color gridCol = new(AccentCyan, 0.06f);
		for (float x = ox; x < vp.X; x += cell)
		{
			_bgAnimNode.DrawLine(new Vector2(x, 0f), new Vector2(x, vp.Y), gridCol, 1f);
		}
		for (float y = oy; y < vp.Y; y += cell)
		{
			_bgAnimNode.DrawLine(new Vector2(0f, y), new Vector2(vp.X, y), gridCol, 1f);
		}

		// Floating geometric diamonds
		for (int i = 0; i < 8; i++)
		{
			float px = ((i * 211f + _animTime * (18f + i * 3f)) % (vp.X + 80f)) - 40f;
			float py = ((i * 137f + MathF.Sin(_animTime * 0.9f + i) * 30f) % vp.Y);
			_bgAnimNode.DrawArc(new Vector2(px, py), 10f + i * 2f, _animTime + i, _animTime + i + Mathf.Pi, 4, new Color(AccentCyan, 0.16f), 1.5f);
		}
	}

	private void BuildMainView(PanelContainer panel)
	{
		var main = new VBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		main.AddThemeConstantOverride("separation", 11);
		panel.AddChild(main);
		_mainView = main;

		var title = new Label { Text = "RUN4LIFE", HorizontalAlignment = HorizontalAlignment.Center };
		title.AddThemeFontSizeOverride("font_size", 34);
		title.AddThemeColorOverride("font_color", AccentCyan);
		main.AddChild(title);

		var subtitle = new Label { Text = "ACTION ROGUELIKE PLATFORM  •  LA TUA VITA È IL TUO TEMPO", HorizontalAlignment = HorizontalAlignment.Center };
		subtitle.AddThemeFontSizeOverride("font_size", 12);
		subtitle.AddThemeColorOverride("font_color", new Color("#cbd5e1"));
		main.AddChild(subtitle);

		_recordLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center };
		_recordLabel.AddThemeFontSizeOverride("font_size", 12);
		_recordLabel.AddThemeColorOverride("font_color", AccentAmber);
		main.AddChild(_recordLabel);

		main.AddChild(new ColorRect { CustomMinimumSize = new Vector2(0f, 1f), Color = new Color(AccentCyan, 0.28f) });

		_selectedSummaryLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center };
		_selectedSummaryLabel.AddThemeFontSizeOverride("font_size", 13);
		_selectedSummaryLabel.AddThemeColorOverride("font_color", AccentMint);
		main.AddChild(_selectedSummaryLabel);

		var optsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
		optsRow.AddThemeConstantOverride("separation", 12);
		main.AddChild(optsRow);

		var charBtn = new Button { Text = "Personaggi (5)", CustomMinimumSize = new Vector2(180f, 38f) };
		charBtn.Pressed += ShowCharactersView;
		optsRow.AddChild(charBtn);

		var diffBtn = new Button { Text = "Difficoltà (4)", CustomMinimumSize = new Vector2(180f, 38f) };
		diffBtn.Pressed += ShowDifficultyView;
		optsRow.AddChild(diffBtn);

		_seedInput = new LineEdit { PlaceholderText = "Seed Opzionale", CustomMinimumSize = new Vector2(180f, 38f), Alignment = HorizontalAlignment.Center };
		optsRow.AddChild(_seedInput);

		_startBtn = new Button
		{
			Text = "GIOCA  [INVIO]",
			CustomMinimumSize = new Vector2(320f, 46f),
			SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter
		};
		_startBtn.AddThemeFontSizeOverride("font_size", 17);
		_startBtn.AddThemeColorOverride("font_color", AccentMint);
		_startBtn.Pressed += StartRunPressed;
		main.AddChild(_startBtn);

		var secondaryRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
		secondaryRow.AddThemeConstantOverride("separation", 10);
		main.AddChild(secondaryRow);

		var workshopBtn = new Button { Text = "Sblocchi Meta (Nuclei)", CustomMinimumSize = new Vector2(190f, 38f) };
		workshopBtn.Pressed += ShowWorkshopView;
		secondaryRow.AddChild(workshopBtn);

		var codexBtn = new Button { Text = $"Archivio ({RelicCatalog.TotalRelicCount} Oggetti)", CustomMinimumSize = new Vector2(175f, 38f) };
		codexBtn.Pressed += ShowCodexView;
		secondaryRow.AddChild(codexBtn);

		var settingsBtn = new Button { Text = "Impostazioni", CustomMinimumSize = new Vector2(140f, 38f) };
		settingsBtn.Pressed += () => SettingsManager.Instance?.OpenSettingsMenu();
		secondaryRow.AddChild(settingsBtn);

		var quitBtn = new Button { Text = "Esci", CustomMinimumSize = new Vector2(100f, 38f) };
		quitBtn.Pressed += () => GetTree()?.Quit();
		secondaryRow.AddChild(quitBtn);

		main.AddChild(new ColorRect { CustomMinimumSize = new Vector2(0f, 1f), Color = new Color(AccentCyan, 0.2f) });

		var controlsBox = new Label
		{
			Text =
				"COMANDI:  [A/D] Muovi  •  [S] Crouch / Scivola  •  [SPAZIO] Salto / Doppio Salto / Wall-Jump  •  [S + SPAZIO] Scendi Piattaforma\n" +
				"[SHIFT] Dash (i-frames + Schivata Perfetta)  •  [CLICK SX] Spara / Parry  •  [CLICK DX / C] Slow-Time (Kronos)  •  [F] Onda Crono  •  [Q] Protesi  •  [TAB] Build",
			HorizontalAlignment = HorizontalAlignment.Center,
			AutowrapMode = TextServer.AutowrapMode.WordSmart
		};
		controlsBox.AddThemeFontSizeOverride("font_size", 11);
		controlsBox.AddThemeColorOverride("font_color", new Color("#94a3b8"));
		main.AddChild(controlsBox);

		var footer = new Label
		{
			Text = "Run4Life  •  © sakai23",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		footer.AddThemeFontSizeOverride("font_size", 11);
		footer.AddThemeColorOverride("font_color", new Color("#64748b"));
		main.AddChild(footer);
	}

	private void BuildCharactersView(PanelContainer panel)
	{
		var view = new VBoxContainer { Visible = false, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		view.AddThemeConstantOverride("separation", 10);
		panel.AddChild(view);
		_charactersView = view;

		var title = new Label { Text = "SELEZIONA PERSONAGGIO", HorizontalAlignment = HorizontalAlignment.Center };
		title.AddThemeFontSizeOverride("font_size", 20);
		title.AddThemeColorOverride("font_color", AccentCyan);
		view.AddChild(title);

		_charCoresLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center };
		_charCoresLabel.AddThemeFontSizeOverride("font_size", 13);
		_charCoresLabel.AddThemeColorOverride("font_color", AccentViolet);
		view.AddChild(_charCoresLabel);

		var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		view.AddChild(scroll);

		_charactersList = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		_charactersList.AddThemeConstantOverride("separation", 10);
		scroll.AddChild(_charactersList);

		var back = new Button { Text = "Torna al Menu [ESC]", CustomMinimumSize = new Vector2(200f, 36f), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
		back.Pressed += ShowMainView;
		view.AddChild(back);
	}

	private void BuildDifficultyView(PanelContainer panel)
	{
		var view = new VBoxContainer { Visible = false, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		view.AddThemeConstantOverride("separation", 10);
		panel.AddChild(view);
		_difficultyView = view;

		var title = new Label { Text = "SELEZIONA DIFFICOLTÀ / ASCENSIONE", HorizontalAlignment = HorizontalAlignment.Center };
		title.AddThemeFontSizeOverride("font_size", 20);
		title.AddThemeColorOverride("font_color", AccentAmber);
		view.AddChild(title);

		_diffCoresLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center };
		_diffCoresLabel.AddThemeFontSizeOverride("font_size", 13);
		_diffCoresLabel.AddThemeColorOverride("font_color", AccentViolet);
		view.AddChild(_diffCoresLabel);

		var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		view.AddChild(scroll);

		_difficultyList = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		_difficultyList.AddThemeConstantOverride("separation", 10);
		scroll.AddChild(_difficultyList);

		var back = new Button { Text = "Torna al Menu [ESC]", CustomMinimumSize = new Vector2(200f, 36f), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
		back.Pressed += ShowMainView;
		view.AddChild(back);
	}

	private void BuildWorkshopView(PanelContainer panel)
	{
		var workshop = new VBoxContainer { Visible = false, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		workshop.AddThemeConstantOverride("separation", 10);
		panel.AddChild(workshop);
		_workshopView = workshop;

		var wTitle = new Label { Text = "OFFICINA DEL VUOTO • SBLOCCHI PERMANENTI (NUCLEI)", HorizontalAlignment = HorizontalAlignment.Center };
		wTitle.AddThemeFontSizeOverride("font_size", 18);
		wTitle.AddThemeColorOverride("font_color", AccentViolet);
		workshop.AddChild(wTitle);

		_workshopEchoesLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center };
		_workshopEchoesLabel.AddThemeFontSizeOverride("font_size", 14);
		_workshopEchoesLabel.AddThemeColorOverride("font_color", AccentCyan);
		workshop.AddChild(_workshopEchoesLabel);

		var wScroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		workshop.AddChild(wScroll);

		_workshopList = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		_workshopList.AddThemeConstantOverride("separation", 6);
		wScroll.AddChild(_workshopList);

		var wBack = new Button { Text = "Torna al Menu [ESC]", CustomMinimumSize = new Vector2(200f, 36f), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
		wBack.Pressed += ShowMainView;
		workshop.AddChild(wBack);
	}

	private void BuildCodexView(PanelContainer panel)
	{
		var codex = new VBoxContainer { Visible = false, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		codex.AddThemeConstantOverride("separation", 10);
		panel.AddChild(codex);
		_codexView = codex;

		var cTitle = new Label { Text = "ARCHIVIO PROTESI, OGGETTI & SINERGIE", HorizontalAlignment = HorizontalAlignment.Center };
		cTitle.AddThemeFontSizeOverride("font_size", 18);
		cTitle.AddThemeColorOverride("font_color", AccentAmber);
		codex.AddChild(cTitle);

		var cScroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		codex.AddChild(cScroll);

		_codexList = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		_codexList.AddThemeConstantOverride("separation", 5);
		cScroll.AddChild(_codexList);

		var cBack = new Button { Text = "Torna al Menu [ESC]", CustomMinimumSize = new Vector2(200f, 36f), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
		cBack.Pressed += ShowMainView;
		codex.AddChild(cBack);
	}

	private void HideAllViews()
	{
		if (_mainView is not null) _mainView.Visible = false;
		if (_charactersView is not null) _charactersView.Visible = false;
		if (_difficultyView is not null) _difficultyView.Visible = false;
		if (_workshopView is not null) _workshopView.Visible = false;
		if (_codexView is not null) _codexView.Visible = false;
	}

	private void ShowMainView()
	{
		HideAllViews();
		if (_mainView is not null) _mainView.Visible = true;

		if (_recordLabel is not null && SaveManager.Instance is not null)
		{
			SaveManager s = SaveManager.Instance;
			_recordLabel.Text = $"Nuclei Chrono: {s.ChronoCores}   •   Run: {s.TotalRuns}   •   Record: Lv.{s.BestLevel}   •   Kill: {s.TotalKills}   •   Boss: {s.TotalBosses}   •   Segreti: {s.TotalSecrets}";
		}

		if (_selectedSummaryLabel is not null)
		{
			CharacterArchetype ch = CharacterArchetype.Get(_selectedCharacter);
			DifficultyProfile diff = SaveManager.GetDifficultyProfile(_selectedDifficulty);
			_selectedSummaryLabel.Text = $"Unità: {ch.DisplayName}  •  Difficoltà: {diff.Title}";
		}

		_startBtn?.GrabFocus();
	}

	private void ShowCharactersView()
	{
		HideAllViews();
		if (_charactersView is not null) _charactersView.Visible = true;
		RefreshCharacters();
	}

	private void ShowDifficultyView()
	{
		HideAllViews();
		if (_difficultyView is not null) _difficultyView.Visible = true;
		RefreshDifficulty();
	}

	private void ShowWorkshopView()
	{
		HideAllViews();
		if (_workshopView is not null) _workshopView.Visible = true;
		RefreshWorkshop();
	}

	private void ShowCodexView()
	{
		HideAllViews();
		if (_codexView is not null) _codexView.Visible = true;
		PopulateCodex();
	}

	private void RefreshCharacters()
	{
		if (_charactersList is null) return;
		foreach (Node c in _charactersList.GetChildren()) c.QueueFree();

		int cores = SaveManager.Instance?.ChronoCores ?? 0;
		if (_charCoresLabel is not null)
		{
			_charCoresLabel.Text = $"Nuclei Disponibili: {cores}";
		}

		CharacterArchetype[] all = CharacterArchetype.GetAll();
		for (int i = 0; i < all.Length; i++)
		{
			CharacterArchetype ch = all[i];
			bool unlocked = SaveManager.Instance?.IsCharacterUnlocked(ch.Id) ?? (ch.UnlockCostCores == 0);
			bool selected = _selectedCharacter == ch.Id;

			var card = new PanelContainer();
			card.AddThemeStyleboxOverride("panel", new StyleBoxFlat
			{
				BgColor = selected ? new Color("#182236") : new Color("#121624"),
				BorderColor = selected ? ch.AccentColor : new Color(ch.AccentColor, 0.35f),
				BorderWidthLeft = selected ? 3 : 1,
				BorderWidthTop = 1,
				BorderWidthRight = 1,
				BorderWidthBottom = 1,
				CornerRadiusTopLeft = 6,
				CornerRadiusTopRight = 6,
				CornerRadiusBottomRight = 6,
				CornerRadiusBottomLeft = 6,
				ContentMarginLeft = 14,
				ContentMarginTop = 10,
				ContentMarginRight = 14,
				ContentMarginBottom = 10
			});

			var hbox = new HBoxContainer();
			hbox.AddThemeConstantOverride("separation", 12);
			card.AddChild(hbox);

			var info = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
			info.AddThemeConstantOverride("separation", 3);
			hbox.AddChild(info);

			var nameLbl = new Label { Text = $"{ch.DisplayName}  [{ch.RoleTag}]" };
			nameLbl.AddThemeFontSizeOverride("font_size", 15);
			nameLbl.AddThemeColorOverride("font_color", ch.AccentColor);
			info.AddChild(nameLbl);

			var descLbl = new Label { Text = $"{ch.Description}\n{ch.PassiveDescription}", AutowrapMode = TextServer.AutowrapMode.WordSmart };
			descLbl.AddThemeFontSizeOverride("font_size", 11);
			descLbl.AddThemeColorOverride("font_color", new Color("#cbd5e1"));
			info.AddChild(descLbl);

			CharacterId cid = ch.Id;
			int cost = ch.UnlockCostCores;
			var btn = new Button
			{
				CustomMinimumSize = new Vector2(150f, 38f),
				SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
				Disabled = !unlocked && cores < cost,
				Text = selected ? "SELEZIONATO" : (unlocked ? "SELEZIONA" : $"SBLOCCA ({cost} Nuclei)")
			};
			btn.Pressed += () =>
			{
				if (unlocked)
				{
					_selectedCharacter = cid;
					if (SaveManager.Instance is not null)
					{
						SaveManager.Instance.SelectedCharacter = cid;
						SaveManager.Instance.SaveData();
					}
					SoundManager.Instance?.PlayOrbPickup();
					RefreshCharacters();
				}
				else if (SaveManager.Instance?.TryUnlockCharacter(cid, cost) == true)
				{
					_selectedCharacter = cid;
					SaveManager.Instance.SelectedCharacter = cid;
					SaveManager.Instance.SaveData();
					SoundManager.Instance?.PlayRelicPickup();
					RefreshCharacters();
				}
			};
			hbox.AddChild(btn);

			_charactersList.AddChild(card);
		}
	}

	private void RefreshDifficulty()
	{
		if (_difficultyList is null) return;
		foreach (Node c in _difficultyList.GetChildren()) c.QueueFree();

		int cores = SaveManager.Instance?.ChronoCores ?? 0;
		if (_diffCoresLabel is not null)
		{
			_diffCoresLabel.Text = $"Nuclei Disponibili: {cores}  (Si sbloccano anche battendo Boss!)";
		}

		for (int i = 0; i < SaveManager.Difficulties.Length; i++)
		{
			DifficultyProfile d = SaveManager.Difficulties[i];
			bool unlocked = SaveManager.Instance?.IsDifficultyUnlocked(d.Tier) ?? (d.Tier == DifficultyTier.Standard);
			bool selected = _selectedDifficulty == d.Tier;

			var btn = new Button
			{
				CustomMinimumSize = new Vector2(0f, 46f),
				Disabled = !unlocked && cores < d.UnlockCostCores,
				Text = selected
					? $"[ATTIVA] {d.Title} — {d.Description}"
					: (unlocked ? $"{d.Title} — {d.Description}" : $"[BLOCCATA • {d.UnlockCostCores} Nuclei] {d.Title} — {d.Description}")
			};
			DifficultyTier tier = d.Tier;
			int cost = d.UnlockCostCores;
			btn.Pressed += () =>
			{
				if (unlocked)
				{
					_selectedDifficulty = tier;
					if (SaveManager.Instance is not null)
					{
						SaveManager.Instance.SelectedDifficulty = tier;
						SaveManager.Instance.SaveData();
					}
					SoundManager.Instance?.PlayOrbPickup();
					RefreshDifficulty();
				}
				else if (SaveManager.Instance?.TryUnlockDifficulty(tier, cost) == true)
				{
					_selectedDifficulty = tier;
					SaveManager.Instance.SelectedDifficulty = tier;
					SaveManager.Instance.SaveData();
					SoundManager.Instance?.PlayRelicPickup();
					RefreshDifficulty();
				}
			};
			_difficultyList.AddChild(btn);
		}
	}

	private void RefreshWorkshop()
	{
		MetaProgression? meta = MetaProgression.Instance;
		SaveManager? save = SaveManager.Instance;
		int cores = save?.ChronoCores ?? meta?.VoidEchoes ?? 0;

		if (_workshopEchoesLabel is not null)
		{
			_workshopEchoesLabel.Text = $"Nuclei Chrono Disponibili: {cores}";
		}

		if (_workshopList is null || meta is null)
		{
			return;
		}

		foreach (Node c in _workshopList.GetChildren()) c.QueueFree();

		// 1) Permanent Stat Upgrades
		foreach (MetaUpgradeDefinition def in MetaProgression.Definitions)
		{
			int rank = meta.GetRank(def.Id);
			int cost = meta.GetCost(def.Id);
			bool maxed = rank >= def.MaxRank;

			var btn = new Button
			{
				CustomMinimumSize = new Vector2(0f, 34f),
				Disabled = maxed || !meta.CanAfford(def.Id),
				Text = maxed
					? $"{def.Title} [MAX {rank}/{def.MaxRank}] — {def.Description}"
					: $"{def.Title} [{rank}/{def.MaxRank}] ({cost} Nuclei) — {def.Description}"
			};

			MetaUpgradeId id = def.Id;
			btn.Pressed += () =>
			{
				if (MetaProgression.Instance?.TryBuyUpgrade(id) == true)
				{
					SoundManager.Instance?.PlayRelicPickup();
					RefreshWorkshop();
				}
			};
			_workshopList.AddChild(btn);
		}

		// 2) Rare Prosthetic Unlocks
		_workshopList.AddChild(new ColorRect { CustomMinimumSize = new Vector2(0f, 1f), Color = new Color(AccentViolet, 0.35f) });
		var prosHeader = new Label { Text = "PROTESI RARE SBLOCCABILI:" };
		prosHeader.AddThemeFontSizeOverride("font_size", 13);
		prosHeader.AddThemeColorOverride("font_color", AccentAmber);
		_workshopList.AddChild(prosHeader);

		ProstheticCatalog.GetAll(_prostheticBuffer);
		for (int i = 0; i < _prostheticBuffer.Count; i++)
		{
			ProstheticData p = _prostheticBuffer[i];
			if (p.UnlockCostCores <= 0) continue;

			bool unlocked = save?.IsProstheticUnlocked(p.ProstheticId) == true;
			var btn = new Button
			{
				CustomMinimumSize = new Vector2(0f, 34f),
				Disabled = unlocked || cores < p.UnlockCostCores,
				Text = unlocked
					? $"[SBLOCCATA] {p.Title} ({ProstheticCatalog.GetSlotLabel(p.Slot)}) — {p.Description}"
					: $"Sblocca {p.Title} ({p.UnlockCostCores} Nuclei) — {p.Description}"
			};
			string pid = p.ProstheticId;
			int pcost = p.UnlockCostCores;
			btn.Pressed += () =>
			{
				if (SaveManager.Instance?.TryUnlockProsthetic(pid, pcost) == true)
				{
					SoundManager.Instance?.PlayRelicPickup();
					RefreshWorkshop();
				}
			};
			_workshopList.AddChild(btn);
		}
	}

	private void PopulateCodex()
	{
		if (_codexList is null || _codexList.GetChildCount() > 0)
		{
			return;
		}

		ProstheticCatalog.GetAll(_prostheticBuffer);
		var prosHeader = new Label { Text = $"PROTESI ANATOMICHE ({_prostheticBuffer.Count}):" };
		prosHeader.AddThemeFontSizeOverride("font_size", 13);
		prosHeader.AddThemeColorOverride("font_color", AccentCyan);
		_codexList.AddChild(prosHeader);

		for (int i = 0; i < _prostheticBuffer.Count; i++)
		{
			ProstheticData p = _prostheticBuffer[i];
			var lbl = new Label { Text = $"  [{ProstheticCatalog.GetSlotLabel(p.Slot)}] {p.Title} — {p.Description}", AutowrapMode = TextServer.AutowrapMode.WordSmart };
			lbl.AddThemeFontSizeOverride("font_size", 11);
			lbl.AddThemeColorOverride("font_color", p.AccentColor);
			_codexList.AddChild(lbl);
		}

		_codexList.AddChild(new ColorRect { CustomMinimumSize = new Vector2(0f, 1f), Color = new Color(AccentAmber, 0.25f) });

		RelicCatalog.GetAllSynergies(_synergyBuffer);
		var synHeader = new Label { Text = "SINERGIE (TAG & DUO):" };
		synHeader.AddThemeFontSizeOverride("font_size", 13);
		synHeader.AddThemeColorOverride("font_color", AccentAmber);
		_codexList.AddChild(synHeader);

		for (int i = 0; i < _synergyBuffer.Count; i++)
		{
			SynergySummary s = _synergyBuffer[i];
			var lbl = new Label { Text = $"  ★ {s.Title} ({s.RelicA} + {s.RelicB}): {s.BonusDescription}", AutowrapMode = TextServer.AutowrapMode.WordSmart };
			lbl.AddThemeFontSizeOverride("font_size", 11);
			lbl.AddThemeColorOverride("font_color", new Color("#fde68a"));
			_codexList.AddChild(lbl);
		}

		_codexList.AddChild(new ColorRect { CustomMinimumSize = new Vector2(0f, 1f), Color = new Color(AccentAmber, 0.25f) });

		RelicCatalog.GetAllSummaries(_relicBuffer);
		for (int i = 0; i < _relicBuffer.Count; i++)
		{
			RelicSummary r = _relicBuffer[i];
			var lbl = new Label
			{
				Text = $"• [{RelicCatalog.GetRarityLabel(r.Rarity)} | {r.CategoryTag}] {r.Title} — {r.Description}",
				AutowrapMode = TextServer.AutowrapMode.WordSmart
			};
			lbl.AddThemeFontSizeOverride("font_size", 11);
			lbl.AddThemeColorOverride("font_color", r.AccentColor);
			_codexList.AddChild(lbl);
		}
	}

	private void StartRunPressed()
	{
		ulong? customSeed = null;
		string raw = _seedInput?.Text.Trim() ?? string.Empty;
		if (!string.IsNullOrEmpty(raw))
		{
			if (ulong.TryParse(raw, out ulong parsed))
			{
				customSeed = parsed;
			}
			else
			{
				ulong hash = 14695981039346656037UL;
				for (int i = 0; i < raw.Length; i++)
				{
					hash ^= raw[i];
					hash *= 1099511628211UL;
				}

				customSeed = hash;
			}
		}

		Visible = false;
		if (IsInsideTree())
		{
			GetTree().Paused = _wasPausedBefore;
		}

		SoundManager.Instance?.PlayPortal();
		Action<ulong?, CharacterId, DifficultyTier>? cb = _onStartRun;
		_onStartRun = null;
		cb?.Invoke(customSeed, _selectedCharacter, _selectedDifficulty);
	}
}
