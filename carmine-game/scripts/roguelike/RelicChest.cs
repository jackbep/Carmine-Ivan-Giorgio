using System;
using Godot;

namespace CarmineGame.Roguelike;

public enum ShrineKind
{
	RelicChest,
	VoidMerchant
}

/// <summary>
/// Interactive Roguelike node placed on platforms (Relic Chest) or in the Portal Room (Void Merchant).
/// Pressing E triggers the configured interaction callback.
/// </summary>
public partial class RelicChest : Area2D
{
	private const uint InteractablesLayer = 128u;
	private const uint DetectMask = 1u | 2u;
	private static readonly StringName ActionInteract = new("interact");

	private ShrineKind _kind = ShrineKind.RelicChest;
	private bool _playerInside;
	private bool _consumed;
	private float _time;
	private Label? _promptLabel;

	public event Action<RelicChest>? Activated;

	public void Setup(Vector2 localPos, ShrineKind kind)
	{
		Position = localPos;
		_kind = kind;
		CollisionLayer = InteractablesLayer;
		CollisionMask = DetectMask;
		Monitorable = false;
		AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new Vector2(44f, 44f) } });

		_promptLabel = new Label
		{
			Text = kind == ShrineKind.VoidMerchant ? "E • MERCANTE DEL VUOTO" : "E • APRI RELIQUIA",
			Position = new Vector2(-100f, -48f),
			CustomMinimumSize = new Vector2(200f, 20f),
			HorizontalAlignment = HorizontalAlignment.Center,
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore,
			ZIndex = 12
		};
		_promptLabel.AddThemeFontSizeOverride("font_size", 10);
		_promptLabel.AddThemeColorOverride("font_color", Colors.White);
		AddChild(_promptLabel);

		BodyEntered += OnBodyEntered;
		BodyExited += OnBodyExited;
	}

	public override void _ExitTree()
	{
		BodyEntered -= OnBodyEntered;
		BodyExited -= OnBodyExited;
		Activated = null;
	}

	public override void _Process(double delta)
	{
		_time += (float)delta;
		if (_promptLabel is not null)
		{
			_promptLabel.Visible = _playerInside && !_consumed;
			_promptLabel.Position = new Vector2(-100f, -48f + Mathf.Sin(_time * 4f) * 2.5f);
		}

		if (_playerInside && !_consumed && IsInteractPressed())
		{
			if (_kind == ShrineKind.RelicChest)
			{
				_consumed = true;
			}

			Activated?.Invoke(this);
		}

		QueueRedraw();
	}

	private static bool IsInteractPressed()
	{
		return InputMap.HasAction(ActionInteract)
			? Input.IsActionJustPressed(ActionInteract)
			: Input.IsKeyPressed(Key.E);
	}

	private void OnBodyEntered(Node2D body)
	{
		if (body is CharacterBody2D) _playerInside = true;
	}

	private void OnBodyExited(Node2D body)
	{
		if (body is CharacterBody2D) _playerInside = false;
	}

	public override void _Draw()
	{
		Color accent = _kind == ShrineKind.VoidMerchant ? new Color("#b88cff") : new Color("#ffbe3b");
		if (_consumed)
		{
			accent = new Color(0.35f, 0.38f, 0.45f, 0.6f);
		}

		float bob = _consumed ? 0f : Mathf.Sin(_time * 3f) * 2.5f;
		if (_kind == ShrineKind.VoidMerchant)
		{
			DrawRect(new Rect2(-18f, -14f, 36f, 26f), new Color("#151226"));
			DrawRect(new Rect2(-18f, -14f, 36f, 26f), accent, false, 2f);
			DrawCircle(new Vector2(0f, -24f + bob), 8f, new Color(accent, 0.25f));
			DrawCircle(new Vector2(0f, -24f + bob), 4.5f, accent);
		}
		else
		{
			DrawRect(new Rect2(-16f, -10f, 32f, 22f), new Color("#1b1710"));
			DrawRect(new Rect2(-16f, -10f, 32f, 22f), accent, false, 2f);
			DrawLine(new Vector2(-16f, -2f), new Vector2(16f, -2f), accent, 1.5f);
			if (!_consumed)
			{
				DrawCircle(new Vector2(0f, -18f + bob), 4f, accent);
			}
		}
	}
}
