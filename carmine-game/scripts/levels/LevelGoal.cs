using System;
using Godot;

namespace CarmineGame.Levels;

/// <summary>Exit portal at the end of a level. Fires <see cref="Reached"/> when a character is inside and presses interact (E).</summary>
public partial class LevelGoal : Area2D
{
	private const float Radius = 26f;
	/// <summary>World + PlayerBody (prototype player uses layer 1, the final one layer 2).</summary>
	private const uint DetectMask = 1u | 2u;
	private const uint InteractablesLayer = 128u; // layer 8

	private static readonly StringName ActionInteract = new("interact");

	private float _time;
	private bool _fired;
	private bool _playerInside;
	private float _promptAlpha;
	private float _promptScale = 0.8f;
	private Color _color = Colors.White;
	private Label? _promptLabel;

	public event Action? Reached;

	public void Setup(Vector2 position, Color color)
	{
		Position = position;
		_color = color;
		CollisionLayer = InteractablesLayer;
		CollisionMask = DetectMask;
		Monitorable = false;
		AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = Radius } });
		CreatePromptBadge();
		BodyEntered += OnBodyEntered;
		BodyExited += OnBodyExited;
	}

	public override void _ExitTree()
	{
		BodyEntered -= OnBodyEntered;
		BodyExited -= OnBodyExited;
		Reached = null;
	}

	public override void _Process(double delta)
	{
		float dt = (float)delta;
		_time += dt;

		bool showPrompt = _playerInside && !_fired;
		float lerpT = Mathf.Clamp(dt * 14f, 0f, 1f);
		_promptAlpha = Mathf.Lerp(_promptAlpha, showPrompt ? 1f : 0f, lerpT);
		_promptScale = Mathf.Lerp(_promptScale, showPrompt ? 1f : 0.82f, lerpT);

		if (_promptLabel is not null)
		{
			_promptLabel.Visible = _promptAlpha > 0.01f;
			_promptLabel.Modulate = new Color(1f, 1f, 1f, _promptAlpha);
			_promptLabel.Scale = new Vector2(_promptScale, _promptScale);
			float bobY = Mathf.Sin(_time * 4.5f) * 2.5f;
			_promptLabel.Position = new Vector2(-16f, -52f + bobY);
		}

		if (showPrompt && IsInteractJustPressed())
		{
			_fired = true;
			Reached?.Invoke();
		}

		QueueRedraw();
	}

	private void OnBodyEntered(Node2D body)
	{
		if (body is CharacterBody2D)
		{
			_playerInside = true;
		}
	}

	private void OnBodyExited(Node2D body)
	{
		if (body is CharacterBody2D)
		{
			_playerInside = false;
		}
	}

	private void CreatePromptBadge()
	{
		var style = new StyleBoxFlat
		{
			BgColor = new Color(0.06f, 0.08f, 0.12f, 0.92f),
			BorderColor = _color,
			BorderWidthLeft = 1,
			BorderWidthTop = 1,
			BorderWidthRight = 1,
			BorderWidthBottom = 1,
			CornerRadiusTopLeft = 4,
			CornerRadiusTopRight = 4,
			CornerRadiusBottomRight = 4,
			CornerRadiusBottomLeft = 4,
			ContentMarginLeft = 6,
			ContentMarginTop = 2,
			ContentMarginRight = 6,
			ContentMarginBottom = 2
		};

		_promptLabel = new Label
		{
			Text = "E",
			Position = new Vector2(-16f, -52f),
			CustomMinimumSize = new Vector2(32f, 20f),
			PivotOffset = new Vector2(16f, 10f),
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore,
			Visible = false,
			ZIndex = 10
		};
		_promptLabel.AddThemeFontSizeOverride("font_size", 11);
		_promptLabel.AddThemeColorOverride("font_color", Colors.White);
		_promptLabel.AddThemeStyleboxOverride("normal", style);
		AddChild(_promptLabel);
	}

	private static bool IsInteractJustPressed()
	{
		if (InputMap.HasAction(ActionInteract))
		{
			return Input.IsActionJustPressed(ActionInteract);
		}

		return Input.IsKeyPressed(Key.E);
	}

	public override void _Draw()
	{
		float pulse = 0.5f + 0.5f * Mathf.Sin(_time * 3f);
		DrawCircle(Vector2.Zero, Radius, new Color(_color, 0.12f + 0.08f * pulse));
		DrawArc(Vector2.Zero, Radius * (0.55f + 0.1f * pulse), 0f, Mathf.Tau, 28, _color, 2f);
		DrawArc(Vector2.Zero, Radius * 0.9f, _time, _time + Mathf.Pi * 1.4f, 20, _color.Lightened(0.4f), 2f);
		DrawArc(Vector2.Zero, Radius * 0.3f, -_time * 1.5f, -_time * 1.5f + Mathf.Pi, 12, Colors.White, 2f);
	}
}
