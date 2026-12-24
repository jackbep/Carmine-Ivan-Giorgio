using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Roguelike;
using Godot;

namespace CarmineGame.UI;

/// <summary>
/// Full-screen Title &amp; Pre-Run Hub overlay shown on launch or when returning to Main Menu.
/// Includes Starting Weapon selection, optional Custom Seed, Pre-Run Meta-Progression Workshop,
/// and a full Relic &amp; Synergy Codex.
/// </summary>
public partial class RunHubOverlay : CanvasLayer
{
	private static readonly Color BgColor = new(0.03f, 0.04f, 0.07f, 0.96f);
	private static readonly Color PanelBg = new("#101420");
	private static readonly Color AccentCyan = new("#38f2ff");
	private static readonly Color AccentMint = new("#4ef29b");
	private static readonly Color AccentAmber = new("#ffbe3b");
	private static readonly Color AccentViolet = new("#b88cff");

	private Control? _mainView;
	private Control? _workshopView;
	private Control? _codexView;

	private Label? _recordLabel;
	private LineEdit? _seedInput;
	private Button? _weaponCycleBtn;
	private Button? _startBtn;
	private Label? _workshopEchoesLabel;
	private VBoxContainer? _workshopList;
	private VBoxContainer? _codexList;

	private WeaponKind _selectedStarterWeapon = WeaponKind.PulseCarbine;
	private Action<ulong?, WeaponKind>? _onStartRun;
	private bool _wasPausedBefore;

	private readonly List<RelicSummary> _relicBuffer = new();
	private readonly List<SynergySummary> _synergyBuffer = new();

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

	public override void _UnhandledKeyInput(InputEvent @event)
	{
		if (!Visible || @event is not InputEventKey { Pressed: true, Echo: false } key)
		{
			return;
		}

		if (key.PhysicalKeycode == Key.Escape)
		{
			GetViewport().SetInputAsHandled();
			if (_workshopView is not null && _workshopView.Visible)
			{
				ShowMainView();
			}
			else if (_codexView is not null && _codexView.Visible)
			{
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

	public void OpenHub(Action<ulong?, WeaponKind> onStartRun)
	{
		if (!IsInsideTree())
		{
			return;
		}

		_onStartRun = onStartRun;
		_wasPausedBefore = GetTree().Paused;
		GetTree().Paused = true;
		Visible = true;
		ShowMainView();
	}

	private void BuildUi()
	{
		AddChild(new ColorRect { AnchorRight = 1f, AnchorBottom = 1f, Color = BgColor });

		var center = new CenterContainer { AnchorRight = 1f, AnchorBottom = 1f };
		AddChild(center);

		var panel = new PanelContainer { CustomMinimumSize = new Vector2(760f, 520f) };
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
			ContentMarginTop = 24,
			ContentMarginRight = 28,
			ContentMarginBottom = 24
		});
		center.AddChild(panel);

		// ---- Main View ----
		var main = new VBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		main.AddThemeConstantOverride("separation", 12);
		panel.AddChild(main);
		_mainView = main;

		var title = new Label
		{
			Text = "CARMINE // CHRONO VOID",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		title.AddThemeFontSizeOverride("font_size", 32);
		title.AddThemeColorOverride("font_color", AccentCyan);
		main.AddChild(title);

		var subtitle = new Label
		{
			Text = "ACTION ROGUELIKE  •  LA TUA VITA È IL TUO TEMPO",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		subtitle.AddThemeFontSizeOverride("font_size", 13);
		subtitle.AddThemeColorOverride("font_color", new Color("#cbd5e1"));
		main.AddChild(subtitle);

		_recordLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center };
		_recordLabel.AddThemeFontSizeOverride("font_size", 12);
		_recordLabel.AddThemeColorOverride("font_color", AccentAmber);
		main.AddChild(_recordLabel);

		main.AddChild(new ColorRect { CustomMinimumSize = new Vector2(0f, 1f), Color = new Color(AccentCyan, 0.28f) });

		// Starter options row
		var optsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
		optsRow.AddThemeConstantOverride("separation", 14);
		main.AddChild(optsRow);

		_weaponCycleBtn = new Button
		{
			CustomMinimumSize = new Vector2(280f, 38f)
		};
		_weaponCycleBtn.Pressed += CycleStarterWeapon;
		optsRow.AddChild(_weaponCycleBtn);

		_seedInput = new LineEdit
		{
			PlaceholderText = "Seed Opzionale (es. 12345)",
			CustomMinimumSize = new Vector2(210f, 38f),
			Alignment = HorizontalAlignment.Center
		};
		optsRow.AddChild(_seedInput);

		// Primary action buttons
		_startBtn = new Button
		{
			Text = "INIZIA RUN  [INVIO]",
			CustomMinimumSize = new Vector2(320f, 46f),
			SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter
		};
		_startBtn.AddThemeFontSizeOverride("font_size", 16);
		_startBtn.AddThemeColorOverride("font_color", AccentMint);
		_startBtn.Pressed += StartRunPressed;
		main.AddChild(_startBtn);

		var secondaryRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
		secondaryRow.AddThemeConstantOverride("separation", 12);
		main.AddChild(secondaryRow);

		var workshopBtn = new Button { Text = "Officina del Vuoto", CustomMinimumSize = new Vector2(180f, 38f) };
		workshopBtn.Pressed += ShowWorkshopView;
		secondaryRow.AddChild(workshopBtn);

		var codexBtn = new Button { Text = $"Archivio Reliquie ({RelicCatalog.TotalRelicCount})", CustomMinimumSize = new Vector2(190f, 38f) };
		codexBtn.Pressed += ShowCodexView;
		secondaryRow.AddChild(codexBtn);

		var settingsBtn = new Button { Text = "Impostazioni", CustomMinimumSize = new Vector2(150f, 38f) };
		settingsBtn.Pressed += () => SettingsManager.Instance?.OpenSettingsMenu();
		secondaryRow.AddChild(settingsBtn);

		main.AddChild(new ColorRect { CustomMinimumSize = new Vector2(0f, 1f), Color = new Color(AccentCyan, 0.2f) });

		var controlsBox = new Label
		{
			Text =
				"COMANDI:  [A/D] Muovi  •  [SPAZIO] Salto / Doppio Salto / Wall-Jump  •  [S + SPAZIO] Scendi Piattaforma\n" +
				"[SHIFT / CLICK DX] Dash (i-frames + Schivata Perfetta)  •  [CLICK SX] Spara  •  [F] Onda Crono  •  [Q] Cambia Arma  •  [TAB] Build",
			HorizontalAlignment = HorizontalAlignment.Center,
			AutowrapMode = TextServer.AutowrapMode.WordSmart
		};
		controlsBox.AddThemeFontSizeOverride("font_size", 11);
		controlsBox.AddThemeColorOverride("font_color", new Color("#94a3b8"));
		main.AddChild(controlsBox);

		// ---- Workshop View ----
		var workshop = new VBoxContainer { Visible = false, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		workshop.AddThemeConstantOverride("separation", 10);
		panel.AddChild(workshop);
		_workshopView = workshop;

		var wTitle = new Label { Text = "OFFICINA DEL VUOTO (POTENZIAMENTI PERMANENTI)", HorizontalAlignment = HorizontalAlignment.Center };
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

		// ---- Codex View ----
		var codex = new VBoxContainer { Visible = false, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		codex.AddThemeConstantOverride("separation", 10);
		panel.AddChild(codex);
		_codexView = codex;

		var cTitle = new Label { Text = "ARCHIVIO RELIQUIE & SINERGIE", HorizontalAlignment = HorizontalAlignment.Center };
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

	private void ShowMainView()
	{
		if (_mainView is not null) _mainView.Visible = true;
		if (_workshopView is not null) _workshopView.Visible = false;
		if (_codexView is not null) _codexView.Visible = false;

		if (_recordLabel is not null && MetaProgression.Instance is not null)
		{
			MetaProgression m = MetaProgression.Instance;
			_recordLabel.Text = $"Echi del Vuoto: {m.VoidEchoes}   •   Run: {m.TotalRuns}   •   Record: Lv.{m.BestLevel}   •   Kill: {m.TotalKills}   •   Boss: {m.TotalBosses}";
		}

		UpdateStarterWeaponButton();
		_startBtn?.GrabFocus();
	}

	private void ShowWorkshopView()
	{
		if (_mainView is not null) _mainView.Visible = false;
		if (_workshopView is not null) _workshopView.Visible = true;
		if (_codexView is not null) _codexView.Visible = false;
		RefreshWorkshop();
	}

	private void ShowCodexView()
	{
		if (_mainView is not null) _mainView.Visible = false;
		if (_workshopView is not null) _workshopView.Visible = false;
		if (_codexView is not null) _codexView.Visible = true;
		PopulateCodex();
	}

	private void CycleStarterWeapon()
	{
		_selectedStarterWeapon = (WeaponKind)(((int)_selectedStarterWeapon + 1) % 4);
		UpdateStarterWeaponButton();
		SoundManager.Instance?.PlayOrbPickup();
	}

	private void UpdateStarterWeaponButton()
	{
		if (_weaponCycleBtn is not null)
		{
			_weaponCycleBtn.Text = $"Arma Iniziale: {RunManager.GetWeaponDisplayName(_selectedStarterWeapon)}";
		}
	}

	private void RefreshWorkshop()
	{
		MetaProgression? meta = MetaProgression.Instance;
		if (_workshopEchoesLabel is not null && meta is not null)
		{
			_workshopEchoesLabel.Text = $"Echi del Vuoto Disponibili: {meta.VoidEchoes}";
		}

		if (_workshopList is null || meta is null)
		{
			return;
		}

		foreach (Node c in _workshopList.GetChildren()) c.QueueFree();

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
					: $"{def.Title} [{rank}/{def.MaxRank}] ({cost} Echi) — {def.Description}"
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
	}

	private void PopulateCodex()
	{
		if (_codexList is null || _codexList.GetChildCount() > 0)
		{
			return;
		}

		RelicCatalog.GetAllSynergies(_synergyBuffer);
		var synHeader = new Label { Text = "SINERGIE DUO (SI ATTIVANO COMBINANDO LE 2 RELIQUIE):" };
		synHeader.AddThemeFontSizeOverride("font_size", 13);
		synHeader.AddThemeColorOverride("font_color", AccentAmber);
		_codexList.AddChild(synHeader);

		for (int i = 0; i < _synergyBuffer.Count; i++)
		{
			SynergySummary s = _synergyBuffer[i];
			var lbl = new Label { Text = $"  ★ {s.Title}: {s.BonusDescription}", AutowrapMode = TextServer.AutowrapMode.WordSmart };
			lbl.AddThemeFontSizeOverride("font_size", 12);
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
			lbl.AddThemeFontSizeOverride("font_size", 12);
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
		Action<ulong?, WeaponKind>? cb = _onStartRun;
		_onStartRun = null;
		cb?.Invoke(customSeed, _selectedStarterWeapon);
	}
}
