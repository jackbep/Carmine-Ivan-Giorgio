using System;
using CarmineGame.Autoload;
using CarmineGame.Components;
using CarmineGame.Resources;
using Godot;

namespace CarmineGame.Roguelike;

/// <summary>
/// Void Merchant overlay opened in the Portal Choice Room to spend Chrono Shards
/// on healing vials, stat upgrades, or a guaranteed Relic Draft.
/// </summary>
public partial class VoidShopOverlay : CanvasLayer
{
	private Label? _shardsLabel;
	private Button? _healBtn;
	private Button? _dmgBtn;
	private Button? _spdBtn;
	private Button? _relicBtn;
	private Button? _weaponBtn;
	private StatSheet? _stats;
	private VitalityComponent? _vitality;
	private RelicDraftOverlay? _draftOverlay;
	private bool _wasPausedBefore;

	public override void _Ready()
	{
		Layer = 25;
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

		if (key.PhysicalKeycode is Key.Escape or Key.E)
		{
			GetViewport().SetInputAsHandled();
			CloseShop();
		}
	}

	public void OpenShop(StatSheet? stats, VitalityComponent? vitality, RelicDraftOverlay? draftOverlay)
	{
		if (!IsInsideTree())
		{
			return;
		}

		_stats = stats;
		_vitality = vitality;
		_draftOverlay = draftOverlay;
		_wasPausedBefore = GetTree().Paused;
		GetTree().Paused = true;
		Refresh();
		Visible = true;
		_healBtn?.GrabFocus();
	}

	private void BuildUi()
	{
		var bg = new ColorRect { AnchorRight = 1f, AnchorBottom = 1f, Color = new Color(0.03f, 0.03f, 0.06f, 0.84f) };
		AddChild(bg);

		var center = new CenterContainer { AnchorRight = 1f, AnchorBottom = 1f };
		AddChild(center);

		var panel = new PanelContainer { CustomMinimumSize = new Vector2(480f, 0f) };
		panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
		{
			BgColor = new Color("#12131f"),
			BorderColor = new Color("#b88cff"),
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 6,
			CornerRadiusTopRight = 6,
			CornerRadiusBottomRight = 6,
			CornerRadiusBottomLeft = 6,
			ContentMarginLeft = 24,
			ContentMarginTop = 20,
			ContentMarginRight = 24,
			ContentMarginBottom = 20
		});
		center.AddChild(panel);

		var vbox = new VBoxContainer();
		vbox.AddThemeConstantOverride("separation", 12);
		panel.AddChild(vbox);

		var title = new Label { Text = "MERCANTE DEL VUOTO", HorizontalAlignment = HorizontalAlignment.Center };
		title.AddThemeFontSizeOverride("font_size", 22);
		title.AddThemeColorOverride("font_color", new Color("#b88cff"));
		vbox.AddChild(title);

		_shardsLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center };
		_shardsLabel.AddThemeFontSizeOverride("font_size", 14);
		_shardsLabel.AddThemeColorOverride("font_color", new Color("#38f2ff"));
		vbox.AddChild(_shardsLabel);

		_healBtn = new Button { Text = "Fiala Temporale (+25s Vitalita') — 8 Frammenti", CustomMinimumSize = new Vector2(0f, 38f) };
		_healBtn.Pressed += BuyHeal;
		vbox.AddChild(_healBtn);

		_dmgBtn = new Button { Text = "Forgia Danno (+20% Danno Proiettili) — 12 Frammenti", CustomMinimumSize = new Vector2(0f, 38f) };
		_dmgBtn.Pressed += BuyDamage;
		vbox.AddChild(_dmgBtn);

		_spdBtn = new Button { Text = "Turbina di Fase (+12% Velocita' & -12% Dash CD) — 12 Frammenti", CustomMinimumSize = new Vector2(0f, 38f) };
		_spdBtn.Pressed += BuySpeed;
		vbox.AddChild(_spdBtn);

		_relicBtn = new Button { Text = "Scrigno di Reliquie (Draft 3 Scelte Rare+) — 16 Frammenti", CustomMinimumSize = new Vector2(0f, 38f) };
		_relicBtn.Pressed += BuyRelicDraft;
		vbox.AddChild(_relicBtn);

		_weaponBtn = new Button { Text = "Forgia Armeria (+16% Danno Arma) — 18 Frammenti", CustomMinimumSize = new Vector2(0f, 38f) };
		_weaponBtn.Pressed += BuyWeaponUpgrade;
		vbox.AddChild(_weaponBtn);

		var closeBtn = new Button { Text = "Chiudi [E / ESC]", CustomMinimumSize = new Vector2(180f, 34f), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
		closeBtn.Pressed += CloseShop;
		vbox.AddChild(closeBtn);
	}

	private void Refresh()
	{
		int shards = RunManager.Instance?.ChronoShards ?? 0;
		if (_shardsLabel is not null)
		{
			_shardsLabel.Text = $"Frammenti Disponibili: {shards}";
		}

		if (_healBtn is not null) _healBtn.Disabled = shards < 8;
		if (_dmgBtn is not null) _dmgBtn.Disabled = shards < 12;
		if (_spdBtn is not null) _spdBtn.Disabled = shards < 12;
		if (_relicBtn is not null) _relicBtn.Disabled = shards < 16;
		if (_weaponBtn is not null) _weaponBtn.Disabled = shards < 18;
	}

	private void BuyHeal()
	{
		if (RunManager.Instance?.SpendShards(8) != true) return;
		_vitality?.ModifyVitality(25f);
		SoundManager.Instance?.PlayOrbPickup();
		Refresh();
	}

	private void BuyDamage()
	{
		if (RunManager.Instance?.SpendShards(12) != true) return;
		_stats?.AddModifier(new StatModifier(StatType.BulletDamage, ModifierOperation.PercentAdd, 0.20f, new StringName("shop_dmg")));
		SoundManager.Instance?.PlayRelicPickup();
		Refresh();
	}

	private void BuySpeed()
	{
		if (RunManager.Instance?.SpendShards(12) != true) return;
		_stats?.AddModifier(new StatModifier(StatType.MoveSpeed, ModifierOperation.PercentAdd, 0.12f, new StringName("shop_spd")));
		_stats?.AddModifier(new StatModifier(StatType.DashCooldown, ModifierOperation.PercentAdd, -0.12f, new StringName("shop_dash")));
		SoundManager.Instance?.PlayRelicPickup();
		Refresh();
	}

	private void BuyWeaponUpgrade()
	{
		if (RunManager.Instance?.SpendShards(18) != true) return;
		RunManager.Instance.UpgradeWeapon();
		SoundManager.Instance?.PlayRelicPickup();
		Refresh();
	}

	private void BuyRelicDraft()
	{
		if (_draftOverlay is null || RunManager.Instance?.SpendShards(16) != true) return;
		Visible = false;
		if (IsInsideTree())
		{
			GetTree().Paused = _wasPausedBefore;
		}

		_draftOverlay.OpenDraft("Acquisto dal Mercante del Vuoto", _stats, _vitality, boostRarity: true);
	}

	private void CloseShop()
	{
		Visible = false;
		if (IsInsideTree())
		{
			GetTree().Paused = _wasPausedBefore;
		}
	}
}
