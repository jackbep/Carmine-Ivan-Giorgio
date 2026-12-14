using CarmineGame.Autoload;
using CarmineGame.Components;
using CarmineGame.Resources;
using Godot;

namespace CarmineGame.UI;

[GlobalClass]
public partial class VitalityBar : ProgressBar
{
	private static readonly StringName PlayerGroup = new("player");
	private static readonly NodePath VitalityComponentNodePath = new("VitalityComponent");

	[Export]
	public NodePath? VitalityComponentPath { get; set; }

	private VitalityComponent? _vitalityComponent;
	private bool _subscribedToEventBus;

	public override void _Ready()
	{
		TryBindVitalityComponent();
		CallDeferred(MethodName.EnsureBoundDeferred);
	}

	public override void _ExitTree()
	{
		UnbindVitalityComponent();
		UnsubscribeFromEventBus();
	}

	private void EnsureBoundDeferred()
	{
		if (!IsInsideTree())
		{
			return;
		}

		if (_vitalityComponent is null && !TryBindVitalityComponent())
		{
			SubscribeToEventBus();
			SyncFromRunManager();
			return;
		}

		SyncFromVitalityComponent();
	}

	private bool TryBindVitalityComponent()
	{
		VitalityComponent? target = ResolveVitalityComponent();
		if (target is null)
		{
			return false;
		}

		if (_vitalityComponent == target)
		{
			SyncFromVitalityComponent();
			return true;
		}

		UnbindVitalityComponent();
		UnsubscribeFromEventBus();

		_vitalityComponent = target;
		_vitalityComponent.OnVitalityChanged += HandleVitalityChanged;
		SyncFromVitalityComponent();
		return true;
	}

	private VitalityComponent? ResolveVitalityComponent()
	{
		if (VitalityComponentPath is not null && !VitalityComponentPath.IsEmpty)
		{
			VitalityComponent? explicitTarget = GetNodeOrNull<VitalityComponent>(VitalityComponentPath);
			if (explicitTarget is not null)
			{
				return explicitTarget;
			}
		}

		SceneTree? tree = GetTree();
		if (tree is null)
		{
			return null;
		}

		Node? player = tree.GetFirstNodeInGroup(PlayerGroup);
		if (player is null)
		{
			return null;
		}

		VitalityComponent? directChild = player.GetNodeOrNull<VitalityComponent>(VitalityComponentNodePath);
		if (directChild is not null)
		{
			return directChild;
		}

		return FindVitalityComponentRecursive(player);
	}

	private static VitalityComponent? FindVitalityComponentRecursive(Node root)
	{
		int childCount = root.GetChildCount();
		for (int i = 0; i < childCount; i++)
		{
			Node child = root.GetChild(i);
			if (child is VitalityComponent component)
			{
				return component;
			}

			VitalityComponent? nested = FindVitalityComponentRecursive(child);
			if (nested is not null)
			{
				return nested;
			}
		}

		return null;
	}

	private void SyncFromVitalityComponent()
	{
		if (_vitalityComponent is null || !IsInstanceValid(_vitalityComponent))
		{
			return;
		}

		float max = _vitalityComponent.StatSheet is not null
			? _vitalityComponent.StatSheet.GetStat(StatType.MaxVitality)
			: (RunManager.Instance?.MaxVitality ?? 100.0f);

		HandleVitalityChanged(_vitalityComponent.CurrentVitality, max);
	}

	private void SyncFromRunManager()
	{
		if (!IsInsideTree() || RunManager.Instance is null)
		{
			return;
		}

		HandleVitalityChanged(RunManager.Instance.CurrentVitality, RunManager.Instance.MaxVitality);
	}

	private void UnbindVitalityComponent()
	{
		if (_vitalityComponent is not null && IsInstanceValid(_vitalityComponent))
		{
			_vitalityComponent.OnVitalityChanged -= HandleVitalityChanged;
		}

		_vitalityComponent = null;
	}

	private void SubscribeToEventBus()
	{
		if (_subscribedToEventBus || EventBus.Instance is null)
		{
			return;
		}

		EventBus.Instance.OnVitalityChanged += HandleVitalityChanged;
		_subscribedToEventBus = true;
	}

	private void UnsubscribeFromEventBus()
	{
		if (!_subscribedToEventBus || EventBus.Instance is null)
		{
			return;
		}

		EventBus.Instance.OnVitalityChanged -= HandleVitalityChanged;
		_subscribedToEventBus = false;
	}

	private void HandleVitalityChanged(float current, float max)
	{
		MaxValue = max;
		Value = current;
	}
}
