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
	private int _lastDisplayedPercent = -1;

	public override void _EnterTree()
	{
		// Run before children's _Ready() so VitalityComponent reads fresh run vitality (100%).
		RunManager.Instance?.StartNewRun();
	}

	public override void _Ready()
	{
		_progressBar = GetNodeOrNull<ProgressBar>(ProgressBarPath)
			?? GetNodeOrNull<ProgressBar>(HudProgressBarPath);

		if (_progressBar is not null)
		{
			_progressBar.Step = 0.01;
			_progressBar.ShowPercentage = false;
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

	private void UpdateVitalityDisplay(float current, float maximum)
	{
		if (_progressBar is null || !IsInstanceValid(_progressBar))
		{
			return;
		}

		_progressBar.MaxValue = maximum;
		_progressBar.Value = current;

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
			Color textCol = current <= 20f
				? new Color("#ff5c7c")
				: (current >= maximum * 0.85f ? new Color("#4ef29b") : Colors.White);
			_percentLabel.AddThemeColorOverride("font_color", textCol);
		}
	}
}
