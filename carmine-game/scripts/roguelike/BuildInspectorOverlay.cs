using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Components;
using CarmineGame.Resources;
using Godot;

namespace CarmineGame.Roguelike;

/// <summary>
/// Full-screen Run Build &amp; Stats Inspector toggled with [TAB].
/// Shows live StatSheet values, active weapon, acquired relics with stack counts, and awakened synergies.
/// </summary>
public partial class BuildInspectorOverlay : CanvasLayer
{
	private static readonly Color BackdropCol = new(0.03f, 0.04f, 0.07f, 0.88f);
	private static readonly Color PanelBg = new("#111521");
	private static readonly Color BorderCol = new("#38f2ff");

	private StatSheet? _stats;
	private Label? _statsLabel;
	private VBoxContainer? _relicsList;
	private VBoxContainer? _synergiesList;
	private bool _wasPausedBefore;
	private bool _canOpen = true;

	private readonly List<SynergySummary> _allSynergies = new();

	public bool IsOpen => Visible;
	public bool CanOpen { get => _canOpen; set => _canOpen = value; }

	public void BindStatSheet(StatSheet? stats) => _stats = stats;

	public override void _Ready()
	{
		Layer = 24;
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
		if (@event is not InputEventKey { Pressed: true, Echo: false } key)
		{
			return;
		}

		if (key.PhysicalKeycode == Key.Tab)
		{
			if (Visible)
			{
				GetViewport().SetInputAsHandled();
				Close();
			}
			else if (_canOpen && !GetTree().Paused)
			{
				GetViewport().SetInputAsHandled();
				Open();
			}
		}
		else if (Visible && key.PhysicalKeycode == Key.Escape)
		{
			GetViewport().SetInputAsHandled();
			Close();
		}
	}

	public void Open()
	{
		if (Visible || !IsInsideTree())
		{
			return;
		}

		_wasPausedBefore = GetTree().Paused;
		GetTree().Paused = true;
		Refresh();
		Visible = true;
	}

	public void Close()
	{
		if (!Visible)
		{
			return;
		}

		Visible = false;
		if (IsInsideTree())
		{
			GetTree().Paused = _wasPausedBefore;
		}
	}

	private void BuildUi()
	{
		AddChild(new ColorRect { AnchorRight = 1f, AnchorBottom = 1f, Color = BackdropCol });

		var center = new CenterContainer { AnchorRight = 1f, AnchorBottom = 1f };
		AddChild(center);

		var panel = new PanelContainer { CustomMinimumSize = new Vector2(820f, 470f) };
		panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
		{
			BgColor = PanelBg,
			BorderColor = new Color(BorderCol, 0.7f),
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

		var root = new VBoxContainer();
		root.AddThemeConstantOverride("separation", 12);
		panel.AddChild(root);

		var title = new Label
		{
			Text = "ISPETTORE BUILD & STATISTICHE  [TAB / ESC PER CHIUDERE]",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		title.AddThemeFontSizeOverride("font_size", 18);
		title.AddThemeColorOverride("font_color", BorderCol);
		root.AddChild(title);

		var cols = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		cols.AddThemeConstantOverride("separation", 22);
		root.AddChild(cols);

		// Left Column: Stats
		var leftBox = new VBoxContainer { CustomMinimumSize = new Vector2(310f, 0f) };
		leftBox.AddThemeConstantOverride("separation", 8);
		cols.AddChild(leftBox);

		var statsHeader = new Label { Text = "PARAMETRI CORRENTI" };
		statsHeader.AddThemeFontSizeOverride("font_size", 14);
		statsHeader.AddThemeColorOverride("font_color", new Color("#4ef29b"));
		leftBox.AddChild(statsHeader);

		_statsLabel = new Label
		{
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			SizeFlagsVertical = Control.SizeFlags.ExpandFill
		};
		_statsLabel.AddThemeFontSizeOverride("font_size", 13);
		_statsLabel.AddThemeColorOverride("font_color", new Color("#e2e8f0"));
		leftBox.AddChild(_statsLabel);

		// Right Column: Relics & Synergies
		var rightBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		rightBox.AddThemeConstantOverride("separation", 8);
		cols.AddChild(rightBox);

		var synHeader = new Label { Text = "SINERGIE DUO" };
		synHeader.AddThemeFontSizeOverride("font_size", 14);
		synHeader.AddThemeColorOverride("font_color", new Color("#ffbe3b"));
		rightBox.AddChild(synHeader);

		_synergiesList = new VBoxContainer();
		_synergiesList.AddThemeConstantOverride("separation", 4);
		rightBox.AddChild(_synergiesList);

		var relHeader = new Label { Text = "RELIQUIE ACQUISITE" };
		relHeader.AddThemeFontSizeOverride("font_size", 14);
		relHeader.AddThemeColorOverride("font_color", new Color("#b88cff"));
		rightBox.AddChild(relHeader);

		var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		rightBox.AddChild(scroll);

		_relicsList = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		_relicsList.AddThemeConstantOverride("separation", 4);
		scroll.AddChild(_relicsList);
	}

	private void Refresh()
	{
		if (_statsLabel is not null)
		{
			RunManager? rm = RunManager.Instance;
			string weaponName = rm is not null ? RunManager.GetWeaponDisplayName(rm.ActiveWeapon) : "IMPULSO CINETICO";
			int wepLvl = rm?.WeaponUpgradeLevel ?? 0;

			if (_stats is not null && IsInstanceValid(_stats))
			{
				float maxVit = _stats.GetStat(StatType.MaxVitality);
				float decay = _stats.GetStat(StatType.VitalityDecayRate);
				float dmg = _stats.GetStat(StatType.BulletDamage) * (rm?.WeaponDamageBonusMultiplier ?? 1f);
				float rate = _stats.GetStat(StatType.FireRate);
				float crit = _stats.GetStat(StatType.CritChance) * 100f;
				float critDmg = _stats.GetStat(StatType.CritDamage);
				float spd = _stats.GetStat(StatType.MoveSpeed);
				int projCount = Mathf.RoundToInt(_stats.GetStat(StatType.ProjectileCount));
				int pierce = Mathf.RoundToInt(_stats.GetStat(StatType.ProjectilePierce));
				int bounce = Mathf.RoundToInt(_stats.GetStat(StatType.ProjectileBounce));
				int extraJumps = Mathf.RoundToInt(_stats.GetStat(StatType.ExtraJumps));
				int extraDash = Mathf.RoundToInt(_stats.GetStat(StatType.ExtraDashCharges));
				float dmgTaken = _stats.GetStat(StatType.DamageTakenMultiplier) * 100f;

				_statsLabel.Text =
					$"Arma Attiva: {weaponName}" + (wepLvl > 0 ? $" +{wepLvl}\n" : "\n") +
					$"Armi Sbloccate: {rm?.UnlockedWeapons.Count ?? 1}/4\n\n" +
					$"Vitalita' Max: {maxVit:0}s\n" +
					$"Decadimento Base: {decay:0.00}/s\n" +
					$"Danno Base: {dmg:0.0}\n" +
					$"Rateo Fuoco: {rate:0.00}/s\n" +
					$"Prob. Critico: {crit:0}% (x{critDmg:0.00})\n" +
					$"Velocita' Base: {spd:0}\n" +
					$"Proiettili Extra: +{Math.Max(0, projCount - 1)}\n" +
					$"Perforazione: {pierce}  |  Rimbalzi: {bounce}\n" +
					$"Salti Extra: +{extraJumps}  |  Dash Extra: +{extraDash}\n" +
					$"Danni Subiti: {dmgTaken:0}%";
			}
			else
			{
				_statsLabel.Text = $"Arma: {weaponName}";
			}
		}

		if (_synergiesList is not null)
		{
			foreach (Node c in _synergiesList.GetChildren()) c.QueueFree();
			RelicCatalog.GetAllSynergies(_allSynergies);
			for (int i = 0; i < _allSynergies.Count; i++)
			{
				SynergySummary s = _allSynergies[i];
				bool active = RunManager.Instance?.HasSynergy(s.Id) == true;
				string reqHint = $"{s.RelicA} + {s.RelicB}";
				var lbl = new Label
				{
					Text = active ? $"[ATTIVA] {s.Title}: {s.BonusDescription}" : $"[BLOCCATA] {s.Title} ({reqHint})",
					AutowrapMode = TextServer.AutowrapMode.WordSmart
				};
				lbl.AddThemeFontSizeOverride("font_size", 11);
				lbl.AddThemeColorOverride("font_color", active ? new Color("#ffbe3b") : new Color("#64748b"));
				_synergiesList.AddChild(lbl);
			}
		}

		if (_relicsList is not null)
		{
			foreach (Node c in _relicsList.GetChildren()) c.QueueFree();
			IReadOnlyList<Resource>? items = RunManager.Instance?.AcquiredItems;
			if (items is null || items.Count == 0)
			{
				var empty = new Label { Text = "Nessuna reliquia acquisita finora." };
				empty.AddThemeFontSizeOverride("font_size", 12);
				empty.AddThemeColorOverride("font_color", new Color("#94a3b8"));
				_relicsList.AddChild(empty);
				return;
			}

			var counts = new Dictionary<string, (RelicResource Relic, int Count)>();
			for (int i = 0; i < items.Count; i++)
			{
				if (items[i] is RelicResource r)
				{
					if (counts.TryGetValue(r.RelicId, out var existing))
					{
						counts[r.RelicId] = (existing.Relic, existing.Count + 1);
					}
					else
					{
						counts[r.RelicId] = (r, 1);
					}
				}
			}

			foreach (var kv in counts)
			{
				RelicResource r = kv.Value.Relic;
				int count = kv.Value.Count;
				string stack = count > 1 ? $" x{count}" : string.Empty;
				var lbl = new Label
				{
					Text = $"• {r.Title}{stack} [{RelicCatalog.GetRarityLabel(r.Rarity)}] — {r.Description}",
					AutowrapMode = TextServer.AutowrapMode.WordSmart
				};
				lbl.AddThemeFontSizeOverride("font_size", 12);
				lbl.AddThemeColorOverride("font_color", r.AccentColor);
				_relicsList.AddChild(lbl);
			}
		}
	}
}
