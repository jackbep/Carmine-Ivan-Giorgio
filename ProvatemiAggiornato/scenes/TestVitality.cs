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

	private ProgressBar? _progressBar;

	public override void _EnterTree()
	{
		// Run before children's _Ready() so VitalityComponent reads fresh run vitality (100%).
		RunManager.Instance?.StartNewRun();
	}

	public override void _Ready()
	{
		_progressBar = GetNodeOrNull<ProgressBar>(ProgressBarPath)
			?? GetNodeOrNull<ProgressBar>(HudProgressBarPath);

		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnVitalityChanged += HandleVitalityChanged;
		}

		if (_progressBar is not null && RunManager.Instance is not null)
		{
			_progressBar.MaxValue = RunManager.Instance.MaxVitality;
			_progressBar.Value = RunManager.Instance.CurrentVitality;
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
		if (_progressBar is null || !IsInstanceValid(_progressBar))
		{
			return;
		}

		_progressBar.MaxValue = maximum;
		_progressBar.Value = current;
	}
}
