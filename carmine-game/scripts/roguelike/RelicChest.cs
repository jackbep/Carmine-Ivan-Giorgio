using System;
using Godot;

namespace CarmineGame.Roguelike;

public enum ShrineKind
{
	RelicChest,
	VoidMerchant,
	WeaponPedestal,
	ChronoFountain,
	PactAltar,
	ProstheticPedestal,
	LoreTerminal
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
			Text = kind switch
			{
				ShrineKind.VoidMerchant => "E • MERCANTE DEL VUOTO",
				ShrineKind.WeaponPedestal => "E • ARMERIA DEL VUOTO",
				ShrineKind.ChronoFountain => "E • FONTANA CRONO (+30s)",
				ShrineKind.PactAltar => "E • ALTARE DEL PATTO (-18% VITALITÀ)",
				ShrineKind.ProstheticPedestal => "E • INNESTO PROTESICO (1 SU 2)",
				ShrineKind.LoreTerminal => "E • TERMINALE ARCHIVIO",
				_ => "E • APRI RELIQUIA"
			},
			Position = new Vector2(-115f, -48f),
			CustomMinimumSize = new Vector2(230f, 20f),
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
			_promptLabel.Position = new Vector2(-115f, -48f + Mathf.Sin(_time * 4f) * 2.5f);
		}

		if (_playerInside && !_consumed && IsInteractPressed())
		{
			if (_kind != ShrineKind.VoidMerchant)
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
		Color accent = _kind switch
		{
			ShrineKind.VoidMerchant => new Color("#b88cff"),
			ShrineKind.WeaponPedestal => new Color("#38f2ff"),
			ShrineKind.ChronoFountain => new Color("#4ef29b"),
			ShrineKind.PactAltar => new Color("#ff3b5c"),
			ShrineKind.ProstheticPedestal => new Color("#ff8c38"),
			ShrineKind.LoreTerminal => new Color("#94a3b8"),
			_ => new Color("#ffbe3b")
		};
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
		else if (_kind == ShrineKind.WeaponPedestal)
		{
			DrawRect(new Rect2(-16f, -6f, 32f, 18f), new Color("#101a26"));
			DrawRect(new Rect2(-16f, -6f, 32f, 18f), accent, false, 2f);
			if (!_consumed)
			{
				DrawLine(new Vector2(-12f, -16f + bob), new Vector2(12f, -16f + bob), accent, 3.5f);
				DrawCircle(new Vector2(12f, -16f + bob), 3.5f, Colors.White);
			}
		}
		else if (_kind == ShrineKind.ChronoFountain)
		{
			DrawRect(new Rect2(-18f, -4f, 36f, 16f), new Color("#10221c"));
			DrawRect(new Rect2(-18f, -4f, 36f, 16f), accent, false, 2f);
			if (!_consumed)
			{
				DrawArc(new Vector2(0f, -16f + bob), 9f, 0f, Mathf.Tau, 20, accent, 2f);
				DrawCircle(new Vector2(0f, -16f + bob), 4f, Colors.White);
			}
		}
		else if (_kind == ShrineKind.PactAltar)
		{
			DrawRect(new Rect2(-18f, -4f, 36f, 16f), new Color("#1c0a12"));
			DrawRect(new Rect2(-18f, -4f, 36f, 16f), accent, false, 2f);
			if (!_consumed)
			{
				DrawLine(new Vector2(0f, -26f + bob), new Vector2(8f, -15f + bob), accent, 2.2f);
				DrawLine(new Vector2(8f, -15f + bob), new Vector2(0f, -6f + bob), accent, 2.2f);
				DrawLine(new Vector2(0f, -6f + bob), new Vector2(-8f, -15f + bob), accent, 2.2f);
				DrawLine(new Vector2(-8f, -15f + bob), new Vector2(0f, -26f + bob), accent, 2.2f);
			}
		}
		else if (_kind == ShrineKind.ProstheticPedestal)
		{
			DrawRect(new Rect2(-16f, -6f, 32f, 18f), new Color("#1a1410"));
			DrawRect(new Rect2(-16f, -6f, 32f, 18f), accent, false, 2f);
			if (!_consumed)
			{
				DrawArc(new Vector2(0f, -17f + bob), 8f, 0f, Mathf.Tau, 6, accent, 2f);
				DrawCircle(new Vector2(0f, -17f + bob), 3f, Colors.White);
			}
		}
		else if (_kind == ShrineKind.LoreTerminal)
		{
			DrawRect(new Rect2(-12f, -20f, 24f, 32f), new Color("#111622"));
			DrawRect(new Rect2(-12f, -20f, 24f, 32f), accent, false, 1.8f);
			if (!_consumed)
			{
				DrawRect(new Rect2(-8f, -16f, 16f, 9f), new Color("#38f2ff", 0.7f));
			}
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
