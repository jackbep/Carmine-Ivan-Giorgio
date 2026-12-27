using CarmineGame.Autoload;
using Godot;

namespace CarmineGame.Scenes;

/// <summary>
/// Test scene controller verifying RunManager initialization and VitalityComponent HUD updates.
/// </summary>
public partial class TestVitality : Node2D
{
	private static readonly NodePath ProgressBarPath = new("ProgressBar");
	private static readonly NodePath HudProgressBarPath = new("HUD/ProgressBar");
	private static readonly NodePath PercentLabelPath = new("PercentLabel");

	private ProgressBar? _progressBar;
	private Label? _percentLabel;
	private ColorRect? _vignetteTop;
	private ColorRect? _vignetteBottom;
	private ColorRect? _vignetteLeft;
	private ColorRect? _vignetteRight;
	private ColorRect? _stasisTint;
	private StyleBoxFlat? _barFillStyle;
	private int _lastDisplayedPercent = -1;
	private float _lowTimePulse;
	private bool _isLowVitality;

	public override void _EnterTree()
	{
		// Run before children's _Ready() so VitalityComponent reads fresh run vitality (100%).
		RunManager.Instance?.StartScheduledOrNewRun();
	}

	public override void _Ready()
	{
		_progressBar = GetNodeOrNull<ProgressBar>(ProgressBarPath)
			?? GetNodeOrNull<ProgressBar>(HudProgressBarPath);

		if (_progressBar is not null)
		{
			_progressBar.Step = 0.01;
			_progressBar.ShowPercentage = false;

			var bgStyle = new StyleBoxFlat
			{
				BgColor = new Color(0.05f, 0.07f, 0.11f, 0.86f),
				BorderColor = new Color("#38f2ff", 0.45f),
				BorderWidthLeft = 1,
				BorderWidthTop = 1,
				BorderWidthRight = 1,
				BorderWidthBottom = 1,
				CornerRadiusTopLeft = 4,
				CornerRadiusTopRight = 4,
				CornerRadiusBottomRight = 4,
				CornerRadiusBottomLeft = 4
			};
			_barFillStyle = new StyleBoxFlat
			{
				BgColor = new Color("#38f2ff"),
				CornerRadiusTopLeft = 3,
				CornerRadiusTopRight = 3,
				CornerRadiusBottomRight = 3,
				CornerRadiusBottomLeft = 3
			};
			_progressBar.AddThemeStyleboxOverride("background", bgStyle);
			_progressBar.AddThemeStyleboxOverride("fill", _barFillStyle);

			_percentLabel = _progressBar.GetNodeOrNull<Label>(PercentLabelPath);
			if (_percentLabel is null)
			{
				_percentLabel = new Label
				{
					Name = "PercentLabel",
					HorizontalAlignment = HorizontalAlignment.Center,
					VerticalAlignment = VerticalAlignment.Center,
					MouseFilter = Control.MouseFilterEnum.Ignore
				};
				_percentLabel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
				_progressBar.AddChild(_percentLabel);
			}
		}

		CreateLowVitalityVignette();

		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnVitalityChanged += HandleVitalityChanged;
		}

		if (RunManager.Instance is not null)
		{
			UpdateVitalityDisplay(RunManager.Instance.CurrentVitality, RunManager.Instance.MaxVitality);
		}
	}

	public override void _ExitTree()
	{
		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnVitalityChanged -= HandleVitalityChanged;
		}
	}

	private void HandleVitalityChanged(float current, float maximum)
	{
		UpdateVitalityDisplay(current, maximum);
	}

	public override void _Process(double delta)
	{
		if (_stasisTint is not null && IsInstanceValid(_stasisTint))
		{
			bool stasis = RunManager.Instance?.IsTimeDilationActive == true;
			float targetA = stasis ? 0.14f : 0f;
			Color c = _stasisTint.Color;
			_stasisTint.Color = new Color(c.R, c.G, c.B, Mathf.Lerp(c.A, targetA, Mathf.Clamp((float)delta * 10f, 0f, 1f)));
		}

		if (!_isLowVitality)
		{
			return;
		}

		_lowTimePulse += (float)delta * 5.5f;
		float a = 0.14f + 0.16f * (0.5f + 0.5f * Mathf.Sin(_lowTimePulse));
		SetVignetteAlpha(a);
	}

	private void CreateLowVitalityVignette()
	{
		var hud = GetNodeOrNull<CanvasLayer>("HUD");
		if (hud is null)
		{
			return;
		}

		Color col = new(1f, 0.15f, 0.25f, 0f);
		_vignetteTop = new ColorRect { AnchorRight = 1f, OffsetBottom = 18f, Color = col, MouseFilter = Control.MouseFilterEnum.Ignore };
		_vignetteBottom = new ColorRect { AnchorTop = 1f, AnchorRight = 1f, AnchorBottom = 1f, OffsetTop = -18f, Color = col, MouseFilter = Control.MouseFilterEnum.Ignore };
		_vignetteLeft = new ColorRect { AnchorBottom = 1f, OffsetRight = 18f, Color = col, MouseFilter = Control.MouseFilterEnum.Ignore };
		_vignetteRight = new ColorRect { AnchorLeft = 1f, AnchorRight = 1f, AnchorBottom = 1f, OffsetLeft = -18f, Color = col, MouseFilter = Control.MouseFilterEnum.Ignore };

		hud.AddChild(_vignetteTop);
		hud.AddChild(_vignetteBottom);
		hud.AddChild(_vignetteLeft);
		hud.AddChild(_vignetteRight);

		_stasisTint = new ColorRect
		{
			AnchorRight = 1f,
			AnchorBottom = 1f,
			Color = new Color(0.45f, 0.92f, 1.0f, 0f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		hud.AddChild(_stasisTint);
		AddChild(new CarmineGame.UI.CustomCrosshair());
	}

	private void SetVignetteAlpha(float alpha)
	{
		Color c = new(1f, 0.15f, 0.25f, alpha);
		if (_vignetteTop is not null) _vignetteTop.Color = c;
		if (_vignetteBottom is not null) _vignetteBottom.Color = c;
		if (_vignetteLeft is not null) _vignetteLeft.Color = c;
		if (_vignetteRight is not null) _vignetteRight.Color = c;
	}

	private void UpdateVitalityDisplay(float current, float maximum)
	{
		if (_progressBar is null || !IsInstanceValid(_progressBar))
		{
			return;
		}

		_progressBar.MaxValue = maximum;
		_progressBar.Value = current;
		SoundManager.Instance?.UpdateVitalityRatio(maximum > 0f ? current / maximum : 1f);

		bool low = current > 0.0f && current <= 22.0f;
		if (_isLowVitality != low)
		{
			_isLowVitality = low;
			if (!low)
			{
				SetVignetteAlpha(0f);
			}
		}

		if (_percentLabel is null || !IsInstanceValid(_percentLabel))
		{
			return;
		}

		// Ceiling with a tiny epsilon keeps integer seconds crisp without floating-point jitter.
		int displayValue = current <= 0.0f ? 0 : Mathf.CeilToInt(current - 0.001f);
		int maxDisplay = Mathf.RoundToInt(maximum);

		if (displayValue != _lastDisplayedPercent)
		{
			_lastDisplayedPercent = displayValue;
			_percentLabel.Text = $"{displayValue}s / {maxDisplay}s";
			Color fillCol = current <= 22f
				? new Color("#ff3b5c")
				: (current <= 45f ? new Color("#ffbe3b") : (current >= maximum * 0.85f ? new Color("#4ef29b") : new Color("#38f2ff")));
			_percentLabel.AddThemeColorOverride("font_color", current <= 22f ? new Color("#ffd6de") : Colors.White);
			if (_barFillStyle is not null)
			{
				_barFillStyle.BgColor = fillCol;
			}
		}
	}
}
