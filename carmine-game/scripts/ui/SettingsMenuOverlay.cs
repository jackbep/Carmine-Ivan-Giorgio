using CarmineGame.Autoload;
using Godot;

namespace CarmineGame.UI;

/// <summary>
/// Minimal geometric video-settings overlay toggled with ESC during gameplay.
/// Pauses the scene tree while open (restoring any prior pause state on close).
/// </summary>
public partial class SettingsMenuOverlay : CanvasLayer
{
	private static readonly Color BackdropColor = new(0.03f, 0.04f, 0.06f, 0.80f);
	private static readonly Color PanelBgColor = new("#141720");
	private static readonly Color PanelBorderColor = new("#38f2ff");
	private static readonly Color ButtonBgColor = new("#1b202d");
	private static readonly Color ButtonHoverColor = new("#242b3d");
	private static readonly Color ButtonBorderColor = new("#2f384f");
	private static readonly Color AccentColor = new("#38f2ff");
	private static readonly Color TextColor = new("#eef2ff");
	private static readonly Color MutedTextColor = new("#94a3b8");

	private Button? _fullscreenButton;
	private Button? _resDownButton;
	private Button? _resUpButton;
	private Button? _soundButton;
	private Button? _resumeButton;
	private Button? _restartButton;
	private Button? _menuButton;
	private HSlider? _fovSlider;
	private HSlider? _shakeSlider;
	private HSlider? _volumeSlider;
	private HSlider? _musicSlider;
	private HSlider? _sfxSlider;
	private Label? _fovValueLabel;
	private Label? _shakeValueLabel;
	private Label? _volumeValueLabel;
	private Label? _musicValueLabel;
	private Label? _sfxValueLabel;
	private Label? _buildSummaryLabel;
	private Label? _resolutionValueLabel;
	private Label? _resolutionHintLabel;
	private bool _wasPausedBeforeOpen;

	public override void _Ready()
	{
		Layer = 30;
		Visible = false;
		ProcessMode = ProcessModeEnum.Always;

		BuildUi();

		if (SettingsManager.Instance is not null)
		{
			SettingsManager.Instance.OnSettingsChanged += RefreshLabels;
		}

		RefreshLabels();
	}

	public override void _ExitTree()
	{
		if (SettingsManager.Instance is not null)
		{
			SettingsManager.Instance.OnSettingsChanged -= RefreshLabels;
		}

		if (_fullscreenButton is not null && IsInstanceValid(_fullscreenButton))
		{
			_fullscreenButton.Pressed -= OnFullscreenPressed;
		}

		if (_resDownButton is not null && IsInstanceValid(_resDownButton))
		{
			_resDownButton.Pressed -= OnResolutionDownPressed;
		}

		if (_resUpButton is not null && IsInstanceValid(_resUpButton))
		{
			_resUpButton.Pressed -= OnResolutionUpPressed;
		}

		if (_resumeButton is not null && IsInstanceValid(_resumeButton))
		{
			_resumeButton.Pressed -= OnResumePressed;
		}

		if (_restartButton is not null && IsInstanceValid(_restartButton))
		{
			_restartButton.Pressed -= OnRestartRunPressed;
		}

		if (_menuButton is not null && IsInstanceValid(_menuButton))
		{
			_menuButton.Pressed -= OnMainMenuPressed;
		}

		if (_soundButton is not null && IsInstanceValid(_soundButton))
		{
			_soundButton.Pressed -= OnSoundPressed;
		}

		if (_fovSlider is not null && IsInstanceValid(_fovSlider))
		{
			_fovSlider.ValueChanged -= OnFovSliderChanged;
		}

		if (_shakeSlider is not null && IsInstanceValid(_shakeSlider))
		{
			_shakeSlider.ValueChanged -= OnShakeSliderChanged;
		}

		if (_volumeSlider is not null && IsInstanceValid(_volumeSlider))
		{
			_volumeSlider.ValueChanged -= OnVolumeSliderChanged;
		}

		if (_musicSlider is not null && IsInstanceValid(_musicSlider))
		{
			_musicSlider.ValueChanged -= OnMusicSliderChanged;
		}

		if (_sfxSlider is not null && IsInstanceValid(_sfxSlider))
		{
			_sfxSlider.ValueChanged -= OnSfxSliderChanged;
		}

		if (Visible && IsInsideTree())
		{
			GetTree().Paused = _wasPausedBeforeOpen;
		}
	}

	public override void _UnhandledKeyInput(InputEvent @event)
	{
		if (@event is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Escape })
		{
			GetViewport().SetInputAsHandled();
			if (Visible)
			{
				CloseMenu();
			}
			else
			{
				OpenMenu();
			}
		}
	}

	public void OpenMenu()
	{
		if (Visible || !IsInsideTree())
		{
			return;
		}

		_wasPausedBeforeOpen = GetTree().Paused;
		GetTree().Paused = true;
		RefreshLabels();
		Visible = true;
		_fullscreenButton?.GrabFocus();
	}

	public void CloseMenu()
	{
		if (!Visible)
		{
			return;
		}

		Visible = false;
		if (IsInsideTree())
		{
			GetTree().Paused = _wasPausedBeforeOpen;
		}
	}

	private void BuildUi()
	{
		var backdrop = new ColorRect
		{
			AnchorRight = 1f,
			AnchorBottom = 1f,
			Color = BackdropColor
		};
		AddChild(backdrop);

		var center = new CenterContainer
		{
			AnchorRight = 1f,
			AnchorBottom = 1f
		};
		AddChild(center);

		var panel = new PanelContainer
		{
			CustomMinimumSize = new Vector2(420f, 0f)
		};
		panel.AddThemeStyleboxOverride("panel", CreatePanelStyle());
		center.AddChild(panel);

		var vbox = new VBoxContainer();
		vbox.AddThemeConstantOverride("separation", 14);
		panel.AddChild(vbox);

		var title = new Label
		{
			Text = "RUN4LIFE  •  PAUSA & IMPOSTAZIONI",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		title.AddThemeFontSizeOverride("font_size", 20);
		title.AddThemeColorOverride("font_color", AccentColor);
		vbox.AddChild(title);

		_buildSummaryLabel = new Label
		{
			Text = string.Empty,
			HorizontalAlignment = HorizontalAlignment.Center,
			AutowrapMode = TextServer.AutowrapMode.WordSmart
		};
		_buildSummaryLabel.AddThemeFontSizeOverride("font_size", 11);
		_buildSummaryLabel.AddThemeColorOverride("font_color", MutedTextColor);
		vbox.AddChild(_buildSummaryLabel);

		var divider = new ColorRect
		{
			CustomMinimumSize = new Vector2(0f, 1f),
			Color = new Color(PanelBorderColor, 0.35f)
		};
		vbox.AddChild(divider);

		// Row 1: Fullscreen / Windowed toggle
		var modeRow = new HBoxContainer();
		modeRow.AddThemeConstantOverride("separation", 12);
		vbox.AddChild(modeRow);

		var modeLabel = new Label
		{
			Text = "Modalità Schermo",
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			VerticalAlignment = VerticalAlignment.Center
		};
		modeLabel.AddThemeFontSizeOverride("font_size", 14);
		modeLabel.AddThemeColorOverride("font_color", TextColor);
		modeRow.AddChild(modeLabel);

		_fullscreenButton = CreateStyledButton(string.Empty, new Vector2(180f, 36f));
		_fullscreenButton.Pressed += OnFullscreenPressed;
		modeRow.AddChild(_fullscreenButton);

		// Row 2: Resolution - / +
		var resRow = new HBoxContainer();
		resRow.AddThemeConstantOverride("separation", 8);
		vbox.AddChild(resRow);

		var resTitle = new Label
		{
			Text = "Risoluzione (16:9)",
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			VerticalAlignment = VerticalAlignment.Center
		};
		resTitle.AddThemeFontSizeOverride("font_size", 14);
		resTitle.AddThemeColorOverride("font_color", TextColor);
		resRow.AddChild(resTitle);

		_resDownButton = CreateStyledButton("-", new Vector2(38f, 36f));
		_resDownButton.Pressed += OnResolutionDownPressed;
		resRow.AddChild(_resDownButton);

		_resolutionValueLabel = new Label
		{
			CustomMinimumSize = new Vector2(108f, 0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center
		};
		_resolutionValueLabel.AddThemeFontSizeOverride("font_size", 14);
		_resolutionValueLabel.AddThemeColorOverride("font_color", AccentColor);
		resRow.AddChild(_resolutionValueLabel);

		_resUpButton = CreateStyledButton("+", new Vector2(38f, 36f));
		_resUpButton.Pressed += OnResolutionUpPressed;
		resRow.AddChild(_resUpButton);

		_resolutionHintLabel = new Label
		{
			Text = "Finestra centrata automaticamente sul monitor attivo",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_resolutionHintLabel.AddThemeFontSizeOverride("font_size", 11);
		_resolutionHintLabel.AddThemeColorOverride("font_color", MutedTextColor);
		vbox.AddChild(_resolutionHintLabel);

		// Row 3: FOV / Camera Zoom slider
		var fovRow = new HBoxContainer();
		fovRow.AddThemeConstantOverride("separation", 10);
		vbox.AddChild(fovRow);

		var fovTitle = new Label
		{
			Text = "FOV / Zoom",
			CustomMinimumSize = new Vector2(115f, 0f),
			VerticalAlignment = VerticalAlignment.Center
		};
		fovTitle.AddThemeFontSizeOverride("font_size", 14);
		fovTitle.AddThemeColorOverride("font_color", TextColor);
		fovRow.AddChild(fovTitle);

		_fovSlider = new HSlider
		{
			MinValue = SettingsManager.MinCameraZoom,
			MaxValue = SettingsManager.MaxCameraZoom,
			Step = 0.05,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			CustomMinimumSize = new Vector2(140f, 24f)
		};
		_fovSlider.ValueChanged += OnFovSliderChanged;
		fovRow.AddChild(_fovSlider);

		_fovValueLabel = new Label
		{
			CustomMinimumSize = new Vector2(52f, 0f),
			HorizontalAlignment = HorizontalAlignment.Right,
			VerticalAlignment = VerticalAlignment.Center
		};
		_fovValueLabel.AddThemeFontSizeOverride("font_size", 14);
		_fovValueLabel.AddThemeColorOverride("font_color", AccentColor);
		fovRow.AddChild(_fovValueLabel);

		// Row 3b: Screen Shake slider
		var shakeRow = new HBoxContainer();
		shakeRow.AddThemeConstantOverride("separation", 10);
		vbox.AddChild(shakeRow);

		var shakeTitle = new Label { Text = "Screen Shake", CustomMinimumSize = new Vector2(115f, 0f), VerticalAlignment = VerticalAlignment.Center };
		shakeTitle.AddThemeFontSizeOverride("font_size", 14);
		shakeTitle.AddThemeColorOverride("font_color", TextColor);
		shakeRow.AddChild(shakeTitle);

		_shakeSlider = new HSlider { MinValue = 0.0, MaxValue = 1.5, Step = 0.05, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(140f, 24f) };
		_shakeSlider.ValueChanged += OnShakeSliderChanged;
		shakeRow.AddChild(_shakeSlider);

		_shakeValueLabel = new Label { CustomMinimumSize = new Vector2(52f, 0f), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
		_shakeValueLabel.AddThemeFontSizeOverride("font_size", 14);
		_shakeValueLabel.AddThemeColorOverride("font_color", AccentColor);
		shakeRow.AddChild(_shakeValueLabel);

		// Row 4: Audio toggle
		var soundRow = new HBoxContainer();
		soundRow.AddThemeConstantOverride("separation", 12);
		vbox.AddChild(soundRow);

		var soundTitle = new Label
		{
			Text = "Effetti Audio",
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			VerticalAlignment = VerticalAlignment.Center
		};
		soundTitle.AddThemeFontSizeOverride("font_size", 14);
		soundTitle.AddThemeColorOverride("font_color", TextColor);
		soundRow.AddChild(soundTitle);

		_soundButton = CreateStyledButton(string.Empty, new Vector2(180f, 36f));
		_soundButton.Pressed += OnSoundPressed;
		soundRow.AddChild(_soundButton);

		// Row 5: Master Volume slider
		var volRow = new HBoxContainer();
		volRow.AddThemeConstantOverride("separation", 10);
		vbox.AddChild(volRow);

		var volTitle = new Label
		{
			Text = "Volume Audio",
			CustomMinimumSize = new Vector2(115f, 0f),
			VerticalAlignment = VerticalAlignment.Center
		};
		volTitle.AddThemeFontSizeOverride("font_size", 14);
		volTitle.AddThemeColorOverride("font_color", TextColor);
		volRow.AddChild(volTitle);

		_volumeSlider = new HSlider
		{
			MinValue = 0.0,
			MaxValue = 1.0,
			Step = 0.05,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			CustomMinimumSize = new Vector2(140f, 24f)
		};
		_volumeSlider.ValueChanged += OnVolumeSliderChanged;
		volRow.AddChild(_volumeSlider);

		_volumeValueLabel = new Label
		{
			CustomMinimumSize = new Vector2(52f, 0f),
			HorizontalAlignment = HorizontalAlignment.Right,
			VerticalAlignment = VerticalAlignment.Center
		};
		_volumeValueLabel.AddThemeFontSizeOverride("font_size", 14);
		_volumeValueLabel.AddThemeColorOverride("font_color", AccentColor);
		volRow.AddChild(_volumeValueLabel);

		// Row 5b: Music Volume slider
		var musRow = new HBoxContainer();
		musRow.AddThemeConstantOverride("separation", 10);
		vbox.AddChild(musRow);

		var musTitle = new Label { Text = "Musica", CustomMinimumSize = new Vector2(115f, 0f), VerticalAlignment = VerticalAlignment.Center };
		musTitle.AddThemeFontSizeOverride("font_size", 14);
		musTitle.AddThemeColorOverride("font_color", TextColor);
		musRow.AddChild(musTitle);

		_musicSlider = new HSlider { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(140f, 24f) };
		_musicSlider.ValueChanged += OnMusicSliderChanged;
		musRow.AddChild(_musicSlider);

		_musicValueLabel = new Label { CustomMinimumSize = new Vector2(52f, 0f), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
		_musicValueLabel.AddThemeFontSizeOverride("font_size", 14);
		_musicValueLabel.AddThemeColorOverride("font_color", AccentColor);
		musRow.AddChild(_musicValueLabel);

		// Row 5c: SFX Volume slider
		var sfxRow = new HBoxContainer();
		sfxRow.AddThemeConstantOverride("separation", 10);
		vbox.AddChild(sfxRow);

		var sfxTitle = new Label { Text = "SFX", CustomMinimumSize = new Vector2(115f, 0f), VerticalAlignment = VerticalAlignment.Center };
		sfxTitle.AddThemeFontSizeOverride("font_size", 14);
		sfxTitle.AddThemeColorOverride("font_color", TextColor);
		sfxRow.AddChild(sfxTitle);

		_sfxSlider = new HSlider { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(140f, 24f) };
		_sfxSlider.ValueChanged += OnSfxSliderChanged;
		sfxRow.AddChild(_sfxSlider);

		_sfxValueLabel = new Label { CustomMinimumSize = new Vector2(52f, 0f), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
		_sfxValueLabel.AddThemeFontSizeOverride("font_size", 14);
		_sfxValueLabel.AddThemeColorOverride("font_color", AccentColor);
		sfxRow.AddChild(_sfxValueLabel);

		var btnRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
		btnRow.AddThemeConstantOverride("separation", 10);
		vbox.AddChild(btnRow);

		_restartButton = CreateStyledButton("Riavvia Run", new Vector2(126f, 36f));
		_restartButton.Pressed += OnRestartRunPressed;
		btnRow.AddChild(_restartButton);

		_menuButton = CreateStyledButton("Menu Principale", new Vector2(138f, 36f));
		_menuButton.Pressed += OnMainMenuPressed;
		btnRow.AddChild(_menuButton);

		_resumeButton = CreateStyledButton("Riprendi (ESC)", new Vector2(190f, 38f));
		_resumeButton.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
		_resumeButton.Pressed += OnResumePressed;
		vbox.AddChild(_resumeButton);

		var footer = new Label { Text = "Run4Life  •  © sakai23", HorizontalAlignment = HorizontalAlignment.Center };
		footer.AddThemeFontSizeOverride("font_size", 10);
		footer.AddThemeColorOverride("font_color", MutedTextColor);
		vbox.AddChild(footer);
	}

	private void RefreshLabels()
	{
		SettingsManager? mgr = SettingsManager.Instance;
		if (mgr is null)
		{
			return;
		}

		if (_fullscreenButton is not null)
		{
			_fullscreenButton.Text = mgr.IsFullscreen ? "SCHERMO INTERO" : "FINESTRA";
		}

		if (_resolutionValueLabel is not null)
		{
			Vector2I res = mgr.CurrentResolution;
			_resolutionValueLabel.Text = $"{res.X} x {res.Y}";
		}

		if (_resDownButton is not null)
		{
			_resDownButton.Disabled = !mgr.CanDecreaseResolution;
		}

		if (_resUpButton is not null)
		{
			_resUpButton.Disabled = !mgr.CanIncreaseResolution;
		}

		if (_resolutionHintLabel is not null)
		{
			_resolutionHintLabel.Text = mgr.IsFullscreen
				? "Preset salvato: si applica in modalità Finestra"
				: "Finestra centrata automaticamente sul monitor attivo";
		}

		if (_fovSlider is not null)
		{
			_fovSlider.SetValueNoSignal(mgr.CameraZoom);
		}

		if (_fovValueLabel is not null)
		{
			_fovValueLabel.Text = $"{mgr.CameraZoom:0.00}x";
		}

		if (_shakeSlider is not null)
		{
			_shakeSlider.SetValueNoSignal(mgr.ScreenShakeIntensity);
		}

		if (_shakeValueLabel is not null)
		{
			_shakeValueLabel.Text = $"{Mathf.RoundToInt(mgr.ScreenShakeIntensity * 100f)}%";
		}

		if (_soundButton is not null)
		{
			_soundButton.Text = mgr.SoundEnabled ? "AUDIO: ATTIVO" : "AUDIO: MUTO";
		}

		if (_volumeSlider is not null)
		{
			_volumeSlider.SetValueNoSignal(mgr.MasterVolume);
		}

		if (_volumeValueLabel is not null)
		{
			_volumeValueLabel.Text = $"{Mathf.RoundToInt(mgr.MasterVolume * 100f)}%";
		}

		if (_musicSlider is not null)
		{
			_musicSlider.SetValueNoSignal(mgr.MusicVolume);
		}

		if (_musicValueLabel is not null)
		{
			_musicValueLabel.Text = $"{Mathf.RoundToInt(mgr.MusicVolume * 100f)}%";
		}

		if (_sfxSlider is not null)
		{
			_sfxSlider.SetValueNoSignal(mgr.SfxVolume);
		}

		if (_sfxValueLabel is not null)
		{
			_sfxValueLabel.Text = $"{Mathf.RoundToInt(mgr.SfxVolume * 100f)}%";
		}

		if (_buildSummaryLabel is not null && RunManager.Instance is not null)
		{
			RunManager rm = RunManager.Instance;
			string chName = CarmineGame.Resources.CharacterArchetype.Get(rm.ActiveCharacter).DisplayName;
			string diffName = SaveManager.GetDifficultyProfile(rm.ActiveDifficulty).Title;
			_buildSummaryLabel.Text = $"{chName} • {diffName} • Oggetti: {rm.AcquiredItems.Count} • Sinergie: {rm.ActiveSynergies.Count} • Seed: {rm.MasterSeed:X}";
		}
	}

	private void OnFullscreenPressed() => SettingsManager.Instance?.ToggleFullscreen();
	private void OnResolutionDownPressed() => SettingsManager.Instance?.DecreaseResolution();
	private void OnResolutionUpPressed() => SettingsManager.Instance?.IncreaseResolution();
	private void OnFovSliderChanged(double value) => SettingsManager.Instance?.SetCameraZoom((float)value);
	private void OnShakeSliderChanged(double value) => SettingsManager.Instance?.SetScreenShake((float)value);
	private void OnVolumeSliderChanged(double value) => SettingsManager.Instance?.SetMasterVolume((float)value);
	private void OnMusicSliderChanged(double value) => SettingsManager.Instance?.SetMusicVolume((float)value);
	private void OnSfxSliderChanged(double value) => SettingsManager.Instance?.SetSfxVolume((float)value);
	private void OnSoundPressed() => SettingsManager.Instance?.ToggleSound();
	private void OnResumePressed() => CloseMenu();

	private void OnRestartRunPressed()
	{
		CloseMenu();
		if (IsInsideTree())
		{
			GetTree().Paused = false;
			RunManager.SkipTitleOnNextLoad = true;
			RunManager.Instance?.StartNewRun();
			GetTree().ReloadCurrentScene();
		}
	}

	private void OnMainMenuPressed()
	{
		CloseMenu();
		if (IsInsideTree())
		{
			GetTree().Paused = false;
			RunManager.SkipTitleOnNextLoad = false;
			RunManager.Instance?.StartNewRun();
			GetTree().ReloadCurrentScene();
		}
	}

	private static StyleBoxFlat CreatePanelStyle()
	{
		return new StyleBoxFlat
		{
			BgColor = PanelBgColor,
			BorderColor = new Color(PanelBorderColor, 0.75f),
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 4,
			CornerRadiusTopRight = 4,
			CornerRadiusBottomRight = 4,
			CornerRadiusBottomLeft = 4,
			ContentMarginLeft = 24,
			ContentMarginTop = 22,
			ContentMarginRight = 24,
			ContentMarginBottom = 22
		};
	}

	private static Button CreateStyledButton(string text, Vector2 minSize)
	{
		var btn = new Button
		{
			Text = text,
			CustomMinimumSize = minSize
		};

		var normal = new StyleBoxFlat
		{
			BgColor = ButtonBgColor,
			BorderColor = ButtonBorderColor,
			BorderWidthLeft = 1,
			BorderWidthTop = 1,
			BorderWidthRight = 1,
			BorderWidthBottom = 1,
			CornerRadiusTopLeft = 3,
			CornerRadiusTopRight = 3,
			CornerRadiusBottomRight = 3,
			CornerRadiusBottomLeft = 3
		};

		var hover = (StyleBoxFlat)normal.Duplicate();
		hover.BgColor = ButtonHoverColor;
		hover.BorderColor = AccentColor;

		var pressed = (StyleBoxFlat)normal.Duplicate();
		pressed.BgColor = new Color(AccentColor, 0.22f);
		pressed.BorderColor = AccentColor;

		var disabled = (StyleBoxFlat)normal.Duplicate();
		disabled.BgColor = new Color(ButtonBgColor, 0.45f);
		disabled.BorderColor = new Color(ButtonBorderColor, 0.35f);

		btn.AddThemeStyleboxOverride("normal", normal);
		btn.AddThemeStyleboxOverride("hover", hover);
		btn.AddThemeStyleboxOverride("focus", hover);
		btn.AddThemeStyleboxOverride("pressed", pressed);
		btn.AddThemeStyleboxOverride("disabled", disabled);
		btn.AddThemeFontSizeOverride("font_size", 13);
		btn.AddThemeColorOverride("font_color", TextColor);
		btn.AddThemeColorOverride("font_hover_color", AccentColor);
		btn.AddThemeColorOverride("font_focus_color", AccentColor);
		return btn;
	}
}
