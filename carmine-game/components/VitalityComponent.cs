using System;
using CarmineGame.Autoload;
using CarmineGame.Resources;
using Godot;

namespace CarmineGame.Components;

/// <summary>
/// Manages Vitality-as-Time decay, No-Hit flow bonus, combat refills, i-frames,
/// and synchronization with <see cref="RunManager"/> and <see cref="EventBus"/>.
/// </summary>
[GlobalClass]
public partial class VitalityComponent : Node
{
	[Export]
	public StatSheet? StatSheet { get; set; }

	[Export]
	public bool IsPlayer { get; set; } = true;

	[Export]
	public float NoHitThreshold { get; set; } = 6.0f;

	[Export(PropertyHint.Range, "0.0,1.0,0.05")]
	public float NoHitDecayMultiplier { get; set; } = 0.75f;

	[Export]
	public float RoomClearBonus { get; set; } = 15.0f;

	public float CurrentVitality { get; private set; } = 100.0f;
	public bool IsDecayPaused { get; set; }
	public float NoHitTimer { get; private set; }
	public float RemainingInvulnerability => _invulnerabilityTimer;
	public bool IsInvulnerable => _manualInvulnerable || _invulnerabilityTimer > 0.0f;
	public bool IsNoHitBonusActive => NoHitTimer >= NoHitThreshold;

	public event Action<float, float>? OnVitalityChanged;
	public event Action? OnVitalityDepleted;
	public event Action? OnDeath;

	[Signal]
	public delegate void DiedEventHandler();

	private bool _manualInvulnerable;
	private float _invulnerabilityTimer;
	private bool _hasDied;

	public override void _Ready()
	{
		if (StatSheet is null)
		{
			GD.PushError($"{nameof(VitalityComponent)} on '{Name}' requires a {nameof(Components.StatSheet)} reference.");
			return;
		}

		float maxVitality = StatSheet.GetStat(StatType.MaxVitality);

		if (IsPlayer)
		{
			if (RunManager.Instance is not null)
			{
				if (RunManager.Instance.CurrentVitality <= 0.0f)
				{
					RunManager.Instance.StartNewRun();
					CurrentVitality = maxVitality;
				}
				else
				{
					CurrentVitality = Mathf.Clamp(RunManager.Instance.CurrentVitality, 0.0f, maxVitality);
				}

				RunManager.Instance.CurrentVitality = CurrentVitality;
				RunManager.Instance.MaxVitality = maxVitality;
			}
			else
			{
				CurrentVitality = maxVitality;
			}

			if (EventBus.Instance is not null)
			{
				EventBus.Instance.OnEnemyKilled += HandleEnemyKilled;
				EventBus.Instance.OnPerfectDodgePerformed += HandlePerfectDodge;
				EventBus.Instance.OnRoomCleared += HandleRoomCleared;
			}
		}
		else
		{
			CurrentVitality = maxVitality;
		}

		_hasDied = CurrentVitality <= 0.0f;
		StatSheet.OnStatChanged += HandleStatChanged;
		EmitSync(maxVitality);
	}

	public override void _ExitTree()
	{
		if (StatSheet is not null)
		{
			StatSheet.OnStatChanged -= HandleStatChanged;
		}

		if (EventBus.Instance is not null)
		{
			EventBus.Instance.OnEnemyKilled -= HandleEnemyKilled;
			EventBus.Instance.OnPerfectDodgePerformed -= HandlePerfectDodge;
			EventBus.Instance.OnRoomCleared -= HandleRoomCleared;
		}
	}

	public override void _Process(double delta)
	{
		float dt = (float)delta;

		if (_invulnerabilityTimer > 0.0f)
		{
			_invulnerabilityTimer = MathF.Max(0.0f, _invulnerabilityTimer - dt);
		}

		if (!IsPlayer || IsDecayPaused || CurrentVitality <= 0.0f || StatSheet is null)
		{
			return;
		}

		NoHitTimer += dt;
		float decayRate = StatSheet.GetStat(StatType.VitalityDecayRate);

		if (NoHitTimer >= NoHitThreshold)
		{
			decayRate *= NoHitDecayMultiplier;
		}

		ModifyVitality(-decayRate * dt);
	}

	public void StartInvulnerability(float duration)
	{
		if (duration > _invulnerabilityTimer)
		{
			_invulnerabilityTimer = duration;
		}
	}

	public void SetManualInvulnerable(bool invulnerable)
	{
		_manualInvulnerable = invulnerable;
	}

	public void ModifyVitality(float amount)
	{
		if (StatSheet is null)
		{
			return;
		}

		float maxVitality = StatSheet.GetStat(StatType.MaxVitality);
		float previous = CurrentVitality;
		CurrentVitality = Mathf.Clamp(CurrentVitality + amount, 0.0f, maxVitality);

		if (IsPlayer && RunManager.Instance is not null)
		{
			RunManager.Instance.CurrentVitality = CurrentVitality;
			RunManager.Instance.MaxVitality = maxVitality;
		}

		EmitSync(maxVitality);

		if (!_hasDied && previous > 0.0f && CurrentVitality <= 0.0f)
		{
			_hasDied = true;
			OnVitalityDepleted?.Invoke();
			OnDeath?.Invoke();
			EmitSignal(SignalName.Died);
			if (IsPlayer)
			{
				EventBus.Instance?.EmitVitalityDepleted();
			}
		}
	}

	public void TakeDamage(float amount, Node2D? source = null)
	{
		if (amount <= 0.0f || IsInvulnerable || CurrentVitality <= 0.0f)
		{
			return;
		}

		NoHitTimer = 0.0f;
		ModifyVitality(-amount);

		if (IsPlayer)
		{
			EventBus.Instance?.EmitPlayerDamaged(amount, source);
		}
	}

	private void HandleEnemyKilled(Node2D _enemy, Vector2 _globalPos, float _overkillDamage)
	{
		if (StatSheet is null)
		{
			return;
		}

		float gain = StatSheet.GetStat(StatType.VitalityGainKill);
		ModifyVitality(gain);
	}

	private void HandlePerfectDodge(Vector2 _globalPos)
	{
		if (StatSheet is null)
		{
			return;
		}

		float gain = StatSheet.GetStat(StatType.VitalityGainDodge);
		ModifyVitality(gain);
	}

	private void HandleRoomCleared()
	{
		IsDecayPaused = true;
		ModifyVitality(RoomClearBonus);
	}

	private void HandleStatChanged(StatType stat, float newValue)
	{
		if (stat != StatType.MaxVitality)
		{
			return;
		}

		if (CurrentVitality > newValue)
		{
			CurrentVitality = newValue;
		}

		if (IsPlayer && RunManager.Instance is not null)
		{
			RunManager.Instance.CurrentVitality = CurrentVitality;
			RunManager.Instance.MaxVitality = newValue;
		}

		EmitSync(newValue);
	}

	private void EmitSync(float maxVitality)
	{
		OnVitalityChanged?.Invoke(CurrentVitality, maxVitality);

		if (IsPlayer)
		{
			EventBus.Instance?.EmitVitalityChanged(CurrentVitality, maxVitality);
		}
	}
}
