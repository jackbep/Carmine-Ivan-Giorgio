using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Combat;
using CarmineGame.Components;
using CarmineGame.Resources;
using Godot;

namespace CarmineGame.Roguelike;

/// <summary>
/// Full-screen Roguelike Draft overlay presenting 3 Relic cards (with Reroll option).
/// Pauses the game safely while open and restores previous pause state on selection.
/// </summary>
public partial class RelicDraftOverlay : CanvasLayer
{
	private const int RerollCost = 8;

	private static readonly Color BackdropCol = new(0.03f, 0.04f, 0.07f, 0.86f);
	private static readonly Color CardBg = new("#121622");
	private static readonly Color CardHoverBg = new("#1b2236");

	private readonly List<RelicResource> _choices = new(2);
	private readonly List<ProstheticData> _prostheticChoices = new(2);
	private HBoxContainer? _cardsRow;
	private Button? _rerollButton;
	private Label? _titleLabel;
	private Label? _subtitleLabel;
	private StatSheet? _statSheet;
	private VitalityComponent? _vitality;
	private ProstheticRig? _prostheticRig;
	private bool _boostRarity;
	private bool _isProstheticMode;
	private bool _wasPausedBefore;
	private Action? _onClosed;

	public bool IsOpen => Visible;

	public override void _Ready()
	{
		Layer = 26;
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
	}

	public override void _UnhandledKeyInput(InputEvent @event)
	{
		if (!Visible || @event is not InputEventKey { Pressed: true, Echo: false } key)
		{
			return;
		}

		switch (key.PhysicalKeycode)
		{
			case Key.Key1 or Key.Kp1:
				GetViewport().SetInputAsHandled();
				PickIndex(0);
				break;
			case Key.Key2 or Key.Kp2:
				GetViewport().SetInputAsHandled();
				PickIndex(1);
				break;
			case Key.R:
				GetViewport().SetInputAsHandled();
				OnRerollPressed();
				break;
		}
	}

	public void OpenDraft(string subtitle, StatSheet? stats, VitalityComponent? vitality, bool boostRarity = false, Action? onClosed = null)
	{
		if (!IsInsideTree())
		{
			return;
		}

		_isProstheticMode = false;
		_statSheet = stats;
		_vitality = vitality;
		_prostheticRig = stats?.GetParent()?.GetNodeOrNull<ProstheticRig>("ProstheticRig");
		_boostRarity = boostRarity;
		_onClosed = onClosed;

		if (_titleLabel is not null) _titleLabel.Text = "SCEGLI UNA RELIQUIA (1 SU 2)";
		if (_subtitleLabel is not null) _subtitleLabel.Text = subtitle;

		_wasPausedBefore = GetTree().Paused;
		GetTree().Paused = true;
		Visible = true;
		RollAndBuildCards();
	}

	public void OpenProstheticDraft(string subtitle, CharacterBody2d? player, Action? onClosed = null)
	{
		if (!IsInsideTree())
		{
			return;
		}

		_isProstheticMode = true;
		_statSheet = player?.GetNodeOrNull<StatSheet>("StatSheet");
		_vitality = player?.GetNodeOrNull<VitalityComponent>("VitalityComponent");
		_prostheticRig = player?.Prosthetics;
		_onClosed = onClosed;

		if (_titleLabel is not null) _titleLabel.Text = "SCEGLI UN INNESTO PROTESICO (1 SU 2)";
		if (_subtitleLabel is not null) _subtitleLabel.Text = subtitle;

		_wasPausedBefore = GetTree().Paused;
		GetTree().Paused = true;
		Visible = true;
		RollAndBuildCards();
	}

	private void BuildUi()
	{
		var bg = new ColorRect { AnchorRight = 1f, AnchorBottom = 1f, Color = BackdropCol };
		AddChild(bg);

		var center = new CenterContainer { AnchorRight = 1f, AnchorBottom = 1f };
		AddChild(center);

		var root = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
		root.AddThemeConstantOverride("separation", 18);
		center.AddChild(root);

		_titleLabel = new Label
		{
			Text = "SCEGLI UNA RELIQUIA",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_titleLabel.AddThemeFontSizeOverride("font_size", 28);
		_titleLabel.AddThemeColorOverride("font_color", new Color("#38f2ff"));
		root.AddChild(_titleLabel);

		_subtitleLabel = new Label
		{
			Text = "Potenzia la tua build per questa run",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_subtitleLabel.AddThemeFontSizeOverride("font_size", 13);
		_subtitleLabel.AddThemeColorOverride("font_color", new Color("#cbd5e1"));
		root.AddChild(_subtitleLabel);

		_cardsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
		_cardsRow.AddThemeConstantOverride("separation", 28);
		root.AddChild(_cardsRow);

		_rerollButton = new Button
		{
			Text = $"Reroll ({RerollCost} Frammenti) [R]",
			CustomMinimumSize = new Vector2(240f, 38f),
			SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter
		};
		_rerollButton.Pressed += OnRerollPressed;
		root.AddChild(_rerollButton);
	}

	private void RollAndBuildCards()
	{
		if (_cardsRow is null)
		{
			return;
		}

		foreach (Node child in _cardsRow.GetChildren())
		{
			child.QueueFree();
		}

		if (_isProstheticMode)
		{
			RelicCatalog.RollProstheticChoices(2, _prostheticChoices);
			for (int i = 0; i < _prostheticChoices.Count; i++)
			{
				_cardsRow.AddChild(CreateProstheticCardButton(_prostheticChoices[i], i));
			}
		}
		else
		{
			RelicCatalog.RollChoices(2, _choices, _boostRarity);

			for (int i = 0; i < _choices.Count; i++)
			{
				int idx = i;
				RelicResource relic = _choices[i];
				_cardsRow.AddChild(CreateCardButton(relic, idx));
			}
		}

		UpdateRerollButton();
	}

	private Button CreateProstheticCardButton(ProstheticData prosth, int index)
	{
		var btn = new Button
		{
			CustomMinimumSize = new Vector2(290f, 225f),
			ClipText = false
		};

		var normal = new StyleBoxFlat
		{
			BgColor = CardBg,
			BorderColor = prosth.AccentColor,
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 6,
			CornerRadiusTopRight = 6,
			CornerRadiusBottomRight = 6,
			CornerRadiusBottomLeft = 6,
			ContentMarginLeft = 16,
			ContentMarginTop = 16,
			ContentMarginRight = 16,
			ContentMarginBottom = 16
		};
		var hover = (StyleBoxFlat)normal.Duplicate();
		hover.BgColor = CardHoverBg;
		hover.BorderWidthLeft = 3;
		hover.BorderWidthTop = 3;
		hover.BorderWidthRight = 3;
		hover.BorderWidthBottom = 3;

		btn.AddThemeStyleboxOverride("normal", normal);
		btn.AddThemeStyleboxOverride("hover", hover);
		btn.AddThemeStyleboxOverride("focus", hover);

		var vbox = new VBoxContainer
		{
			AnchorRight = 1f,
			AnchorBottom = 1f,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		vbox.AddThemeConstantOverride("separation", 10);
		btn.AddChild(vbox);

		var header = new Label
		{
			Text = $"[{index + 1}]  SLOT {ProstheticCatalog.GetSlotLabel(prosth.Slot)}",
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		header.AddThemeFontSizeOverride("font_size", 11);
		header.AddThemeColorOverride("font_color", prosth.AccentColor);
		vbox.AddChild(header);

		var nameLabel = new Label
		{
			Text = prosth.Title,
			HorizontalAlignment = HorizontalAlignment.Center,
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		nameLabel.AddThemeFontSizeOverride("font_size", 17);
		nameLabel.AddThemeColorOverride("font_color", Colors.White);
		vbox.AddChild(nameLabel);

		var descLabel = new Label
		{
			Text = prosth.Description,
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			SizeFlagsVertical = Control.SizeFlags.ExpandFill,
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		descLabel.AddThemeFontSizeOverride("font_size", 13);
		descLabel.AddThemeColorOverride("font_color", new Color("#d8e2f3"));
		vbox.AddChild(descLabel);

		ProstheticData? currentInSlot = _prostheticRig?.GetEquipped(prosth.Slot);
		string slotNote = currentInSlot is null
			? "Slot Libero"
			: (currentInSlot.ProstheticId == prosth.ProstheticId ? "Già equipaggiata" : $"Sostituisce: {currentInSlot.Title}");
		var slotLabel = new Label
		{
			Text = slotNote,
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		slotLabel.AddThemeFontSizeOverride("font_size", 11);
		slotLabel.AddThemeColorOverride("font_color", new Color("#94a3b8"));
		vbox.AddChild(slotLabel);

		btn.Pressed += () => PickIndex(index);
		if (index == 0) btn.CallDeferred(Control.MethodName.GrabFocus);
		return btn;
	}

	private Button CreateCardButton(RelicResource relic, int index)
	{
		var btn = new Button
		{
			CustomMinimumSize = new Vector2(290f, 225f),
			ClipText = false
		};

		var normal = new StyleBoxFlat
		{
			BgColor = CardBg,
			BorderColor = relic.AccentColor,
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 6,
			CornerRadiusTopRight = 6,
			CornerRadiusBottomRight = 6,
			CornerRadiusBottomLeft = 6,
			ContentMarginLeft = 16,
			ContentMarginTop = 16,
			ContentMarginRight = 16,
			ContentMarginBottom = 16
		};
		var hover = (StyleBoxFlat)normal.Duplicate();
		hover.BgColor = CardHoverBg;
		hover.BorderWidthLeft = 3;
		hover.BorderWidthTop = 3;
		hover.BorderWidthRight = 3;
		hover.BorderWidthBottom = 3;

		btn.AddThemeStyleboxOverride("normal", normal);
		btn.AddThemeStyleboxOverride("hover", hover);
		btn.AddThemeStyleboxOverride("focus", hover);

		var vbox = new VBoxContainer
		{
			AnchorRight = 1f,
			AnchorBottom = 1f,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		vbox.AddThemeConstantOverride("separation", 10);
		btn.AddChild(vbox);

		var header = new Label
		{
			Text = $"[{index + 1}]  {RelicCatalog.GetRarityLabel(relic.Rarity)} • {relic.CategoryTag}",
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		header.AddThemeFontSizeOverride("font_size", 11);
		header.AddThemeColorOverride("font_color", relic.AccentColor);
		vbox.AddChild(header);

		var nameLabel = new Label
		{
			Text = relic.Title,
			HorizontalAlignment = HorizontalAlignment.Center,
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		nameLabel.AddThemeFontSizeOverride("font_size", 17);
		nameLabel.AddThemeColorOverride("font_color", Colors.White);
		vbox.AddChild(nameLabel);

		var descLabel = new Label
		{
			Text = relic.Description,
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			SizeFlagsVertical = Control.SizeFlags.ExpandFill,
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		descLabel.AddThemeFontSizeOverride("font_size", 13);
		descLabel.AddThemeColorOverride("font_color", new Color("#d8e2f3"));
		vbox.AddChild(descLabel);

		int stacks = RunManager.Instance?.GetRelicStacks(relic.RelicId) ?? 0;
		var stackLabel = new Label
		{
			Text = stacks > 0 ? $"Posseduta: x{stacks} -> x{stacks + 1}" : "Nuova Reliquia",
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		stackLabel.AddThemeFontSizeOverride("font_size", 11);
		stackLabel.AddThemeColorOverride("font_color", new Color("#94a3b8"));
		vbox.AddChild(stackLabel);

		btn.Pressed += () => PickIndex(index);
		if (index == 0)
		{
			btn.CallDeferred(Control.MethodName.GrabFocus);
		}

		return btn;
	}

	private void PickIndex(int idx)
	{
		if (!Visible || idx < 0)
		{
			return;
		}

		if (_isProstheticMode)
		{
			if (idx >= _prostheticChoices.Count) return;
			ProstheticData chosen = _prostheticChoices[idx];
			_prostheticRig?.EquipProsthetic(chosen, announce: true);
			(_statSheet?.GetParent() as CharacterBody2d)?.Inventory?.EvaluateAllSynergies();
			SoundManager.Instance?.PlayRelicPickup();
			CloseDraft();
			return;
		}

		if (idx >= _choices.Count) return;
		RelicResource chosenRelic = _choices[idx];
		RelicCatalog.ApplyRelic(chosenRelic, _statSheet, _vitality);
		CloseDraft();
	}

	private void OnRerollPressed()
	{
		if (!Visible || RunManager.Instance is null || !RunManager.Instance.SpendShards(RerollCost))
		{
			return;
		}

		SoundManager.Instance?.PlayOrbPickup();
		RollAndBuildCards();
	}

	private void UpdateRerollButton()
	{
		if (_rerollButton is null)
		{
			return;
		}

		int shards = RunManager.Instance?.ChronoShards ?? 0;
		_rerollButton.Disabled = shards < RerollCost;
		_rerollButton.Text = $"Reroll ({RerollCost} Frammenti) [R]  •  Hai: {shards}";
	}

	private void CloseDraft()
	{
		Visible = false;
		if (IsInsideTree())
		{
			GetTree().Paused = _wasPausedBefore;
		}

		Action? cb = _onClosed;
		_onClosed = null;
		cb?.Invoke();
	}
}
