using System;
using CarmineGame.Autoload;
using Godot;

namespace CarmineGame.UI;

/// <summary>
/// Minimal high-contrast vector crosshair that replaces the OS cursor during active gameplay,
/// and safely restores Input.MouseModeEnum.Visible in menus, pause, drafts, and on exit.
/// </summary>
public partial class CustomCrosshair : CanvasLayer
{
	private static readonly Color DefaultWhite = new("#f4f6ff");
	private static readonly Color EnemyHoverRed = new("#ff3b5c");
	private static readonly Color StasisCyan = new("#38f2ff");
	private static readonly Color DodgeGold = new("#ffbe3b");
	private static readonly StringName GroupEnemies = new("enemies");

	private sealed partial class CrosshairCanvas : Control
	{
		public Vector2 CursorPos;
		public float Spread = 6f;
		public float RotationAngle;
		public Color ReticleColor = DefaultWhite;
		public float PulseScale = 1.0f;

		public override void _Draw()
		{
			Vector2 c = CursorPos;
			float s = Spread * PulseScale;
			float tickLen = 6.5f;

			// 4 minimal ticks rotated by RotationAngle
			for (int i = 0; i < 4; i++)
			{
				float a = RotationAngle + i * (Mathf.Pi * 0.5f);
				Vector2 dir = Vector2.FromAngle(a);
				Vector2 p0 = c + dir * s;
				Vector2 p1 = c + dir * (s + tickLen);
				DrawLine(p0, p1, new Color(0f, 0f, 0f, 0.65f), 3.4f, true);
				DrawLine(p0, p1, ReticleColor, 1.8f, true);
			}

			// Crisp center dot
			DrawCircle(c, 2.6f, new Color(0f, 0f, 0f, 0.7f));
			DrawCircle(c, 1.5f, ReticleColor);
		}
	}

	private CrosshairCanvas? _canvas;
	private float _recoilExpand;
	private float _dodgeSpinTimer;
	private float _time;

	public override void _Ready()
	{
		Layer = 45;
		ProcessMode = ProcessModeEnum.Always;

		_canvas = new CrosshairCanvas
		{
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_canvas.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		AddChild(_canvas);

		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnPerfectDodgePerformed += OnPerfectDodge;
		}
	}

	public override void _ExitTree()
	{
		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnPerfectDodgePerformed -= OnPerfectDodge;
		}
		Input.MouseMode = Input.MouseModeEnum.Visible;
	}

	private void OnPerfectDodge(Vector2 _pos)
	{
		_dodgeSpinTimer = 0.45f;
	}

	public override void _Process(double delta)
	{
		if (_canvas is null || !IsInstanceValid(_canvas))
		{
			return;
		}

		float dt = (float)delta;
		_time += dt;

		bool inMenuOrPaused = GetTree().Paused || !RunManager.SkipTitleOnNextLoad;
		if (inMenuOrPaused)
		{
			if (Input.MouseMode != Input.MouseModeEnum.Visible)
			{
				Input.MouseMode = Input.MouseModeEnum.Visible;
			}
			_canvas.Visible = false;
			return;
		}

		if (Input.MouseMode != Input.MouseModeEnum.Hidden)
		{
			Input.MouseMode = Input.MouseModeEnum.Hidden;
		}
		_canvas.Visible = true;

		if (Input.IsMouseButtonPressed(MouseButton.Left))
		{
			_recoilExpand = Mathf.MoveToward(_recoilExpand, 5.5f, dt * 48f);
		}
		else
		{
			_recoilExpand = Mathf.MoveToward(_recoilExpand, 0f, dt * 28f);
		}

		if (_dodgeSpinTimer > 0f)
		{
			_dodgeSpinTimer = MathF.Max(0f, _dodgeSpinTimer - dt);
		}

		Vector2 mouseViewport = GetViewport().GetMousePosition();
		_canvas.CursorPos = mouseViewport;
		_canvas.Spread = 5.5f + _recoilExpand;
		_canvas.RotationAngle = _dodgeSpinTimer > 0f
			? _dodgeSpinTimer * 14f
			: (RunManager.Instance?.IsTimeDilationActive == true ? _time * 1.4f : 0f);
		_canvas.PulseScale = _dodgeSpinTimer > 0f ? (1.0f + MathF.Sin(_dodgeSpinTimer * 20f) * 0.2f) : 1.0f;

		bool hoveringEnemy = IsHoveringEnemy(mouseViewport);
		if (hoveringEnemy)
		{
			_canvas.ReticleColor = EnemyHoverRed;
		}
		else if (_dodgeSpinTimer > 0f)
		{
			_canvas.ReticleColor = DodgeGold;
		}
		else if (RunManager.Instance?.IsTimeDilationActive == true)
		{
			_canvas.ReticleColor = StasisCyan;
		}
		else
		{
			_canvas.ReticleColor = DefaultWhite;
		}

		_canvas.QueueRedraw();
	}

	private bool IsHoveringEnemy(Vector2 mouseViewport)
	{
		Camera2D? cam = GetViewport().GetCamera2D();
		if (cam is null || !IsInstanceValid(cam))
		{
			return false;
		}

		Vector2 worldMouse = cam.GetCanvasTransform().AffineInverse() * mouseViewport;
		var enemies = GetTree().GetNodesInGroup(GroupEnemies);
		for (int i = 0; i < enemies.Count; i++)
		{
			if (enemies[i] is Node2D n && IsInstanceValid(n))
			{
				if (n.GlobalPosition.DistanceSquaredTo(worldMouse) <= 34f * 34f)
				{
					return true;
				}
			}
		}
		return false;
	}
}
