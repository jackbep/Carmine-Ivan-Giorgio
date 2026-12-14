using System;
using CarmineGame.Components;
using Godot;

namespace CarmineGame.Levels;

/// <summary>
/// One generated platform. A single class implements every <see cref="PlatformKind"/> behaviour;
/// <see cref="LevelGenerator"/> configures it through <see cref="Setup"/> before adding it to the tree.
/// </summary>
public partial class LevelPlatform : AnimatableBody2D
{
	private const uint WorldLayer = 1u;
	/// <summary>World + PlayerBody, so the sensors work with the prototype player (layer 1) and the final one (layer 2).</summary>
	private const uint SensorMask = 1u | 2u;
	private const float Half = PlatformSpec.Height * 0.5f;
	private const float BlinkWarnTime = 0.6f;
	private const float BounceCooldown = 0.3f;
	private const float OneWayThickness = 6f;
	private const float ChevronSpacing = 16f;

	private static readonly Color AccentMove = new(1.0f, 0.85f, 0.25f);
	private static readonly Color AccentBlink = new(0.35f, 0.95f, 1.0f);
	private static readonly Color AccentCrumble = new(0.80f, 0.65f, 0.40f);
	private static readonly Color AccentBounce = new(1.0f, 0.40f, 0.75f);
	private static readonly Color AccentConveyor = new(1.0f, 0.60f, 0.20f);
	private static readonly Color AccentOneWay = new(0.85f, 0.95f, 1.0f);
	private static readonly Color AccentSlow = new(0.55f, 0.20f, 0.72f);
	private static readonly Color AccentSpeedBoost = new(0.15f, 1.0f, 0.75f);
	private static readonly Color AccentTimeDrain = new(1.0f, 0.22f, 0.18f);
	private static readonly Color AccentIce = new(0.65f, 0.92f, 1.0f);

	private enum CrumbleState
	{
		Idle,
		Shaking,
		Gone
	}

	private PlatformKind _kind;
	private float _width;
	private Color _body;
	private Vector2 _home;
	private float _time;
	private float _omega;
	private float _phase;
	private float _amplitude;
	private float _onTime;
	private float _offTime;
	private float _crumbleDelay;
	private float _respawnTime;
	private float _bounceSpeed;
	private float _conveyorSpeed;
	private float _speedMultiplier = 1f;
	private float _drainRate;

	private CollisionShape2D? _shape;
	private Area2D? _sensor;
	private CharacterBody2D? _riding;
	private VitalityComponent? _vitality;
	private Action<PlatformKind>? _onPlayerLandedSpecial;

	private bool _solid = true;
	private CrumbleState _crumbleState;
	private float _crumbleTimer;
	private float _bounceCooldown;
	private float _compress;
	private float _scroll;

	/// <summary>Behaviour of this platform.</summary>
	public PlatformKind Kind => _kind;

	/// <summary>Configures the platform from a planner spec. Call before adding the node to the scene tree.</summary>
	public void Setup(
		PlatformSpec spec,
		Color bodyColor,
		VitalityComponent? vitality = null,
		Action<PlatformKind>? onPlayerLandedSpecial = null)
	{
		_kind = spec.Kind;
		_width = spec.Width;
		_body = bodyColor;
		_home = new Vector2(spec.X, spec.Y);
		_phase = spec.Phase;
		_amplitude = spec.Amplitude;
		_omega = spec.Period != 0f ? Mathf.Tau / spec.Period : 0f;
		_onTime = spec.OnTime;
		_offTime = spec.OffTime;
		_crumbleDelay = spec.CrumbleDelay;
		_respawnTime = spec.RespawnTime;
		_bounceSpeed = spec.BounceSpeed;
		_conveyorSpeed = spec.ConveyorSpeed;
		_speedMultiplier = spec.SpeedMultiplier;
		_drainRate = spec.DrainRate;
		_vitality = vitality;
		_onPlayerLandedSpecial = onPlayerLandedSpecial;

		Position = _home;
		CollisionLayer = WorldLayer;
		CollisionMask = 0;

		bool moves = _kind is PlatformKind.MovingHorizontal or PlatformKind.MovingVertical
			or PlatformKind.Orbit or PlatformKind.Crumbling;
		SyncToPhysics = moves;

		var rect = new RectangleShape2D();
		_shape = new CollisionShape2D { Shape = rect };
		if (_kind == PlatformKind.OneWay)
		{
			rect.Size = new Vector2(_width, OneWayThickness);
			_shape.Position = new Vector2(0f, -Half + OneWayThickness * 0.5f);
			_shape.OneWayCollision = true;
			_shape.OneWayCollisionMargin = 4f;
		}
		else
		{
			rect.Size = new Vector2(_width, PlatformSpec.Height);
		}

		AddChild(_shape);

		if (_kind is PlatformKind.Crumbling or PlatformKind.Bouncy
			or PlatformKind.Slow or PlatformKind.SpeedBoost or PlatformKind.TimeDrain or PlatformKind.Ice)
		{
			var sensorShape = new CollisionShape2D
			{
				Shape = new RectangleShape2D { Size = new Vector2(_width - 4f, 14f) },
				Position = new Vector2(0f, -Half - 4f)
			};
			_sensor = new Area2D
			{
				CollisionLayer = 0,
				CollisionMask = SensorMask,
				Monitorable = false
			};
			_sensor.AddChild(sensorShape);
			AddChild(_sensor);
			_sensor.BodyEntered += OnSensorBodyEntered;
			_sensor.BodyExited += OnSensorBodyExited;
		}

		if (_kind == PlatformKind.Conveyor)
		{
			ConstantLinearVelocity = new Vector2(_conveyorSpeed, 0f);
		}

	}

	public override void _Ready()
	{
		// Godot re-enables processing for overridden callbacks right before _Ready, so this must happen here.
		SetProcess(_kind is PlatformKind.Conveyor or PlatformKind.SpeedBoost or PlatformKind.TimeDrain);
		SetPhysicsProcess(_kind is not (PlatformKind.Static or PlatformKind.OneWay or PlatformKind.Conveyor));
	}

	public override void _ExitTree()
	{
		if (_sensor is not null && IsInstanceValid(_sensor))
		{
			_sensor.BodyEntered -= OnSensorBodyEntered;
			_sensor.BodyExited -= OnSensorBodyExited;
		}

		_riding = null;
		_vitality = null;
		_onPlayerLandedSpecial = null;
	}

	public override void _Process(double delta)
	{
		float dt = (float)delta;
		if (_kind == PlatformKind.Conveyor)
		{
			_scroll += _conveyorSpeed * dt;
		}
		else
		{
			_scroll += dt * 45f;
		}

		QueueRedraw();
	}

	public override void _PhysicsProcess(double delta)
	{
		float dt = (float)delta;
		_time += dt;
		if (_bounceCooldown > 0f)
		{
			_bounceCooldown -= dt;
		}

		switch (_kind)
		{
			case PlatformKind.MovingHorizontal:
				Position = _home + new Vector2(Mathf.Sin(_time * _omega + _phase) * _amplitude, 0f);
				break;
			case PlatformKind.MovingVertical:
				Position = _home + new Vector2(0f, Mathf.Sin(_time * _omega + _phase) * _amplitude);
				break;
			case PlatformKind.Orbit:
				float angle = _time * _omega + _phase;
				Position = _home + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * _amplitude;
				break;
			case PlatformKind.Blinking:
				UpdateBlinking();
				break;
			case PlatformKind.Crumbling:
				UpdateCrumbling(dt);
				break;
			case PlatformKind.Bouncy:
				UpdateBouncy(dt);
				break;
			case PlatformKind.Slow:
				if (_riding is CharacterBody2d slowPlayer && IsInstanceValid(slowPlayer) && slowPlayer.IsOnFloor())
				{
					slowPlayer.ApplySurfaceModifier(_speedMultiplier, 1.0f);
				}
				break;
			case PlatformKind.Ice:
				if (_riding is CharacterBody2d icePlayer && IsInstanceValid(icePlayer) && icePlayer.IsOnFloor())
				{
					icePlayer.ApplySurfaceModifier(_speedMultiplier, 0.22f);
				}
				break;
			case PlatformKind.SpeedBoost:
				if (_riding is CharacterBody2d boostPlayer && IsInstanceValid(boostPlayer) && boostPlayer.IsOnFloor())
				{
					boostPlayer.ApplySpeedBoost(_speedMultiplier, 1.2f);
				}
				break;
			case PlatformKind.TimeDrain:
				if (_riding is not null && IsInstanceValid(_riding) && _riding.IsOnFloor()
					&& _vitality is not null && IsInstanceValid(_vitality))
				{
					_vitality.ModifyVitality(-_drainRate * dt);
				}
				break;
		}
	}

	private void UpdateBlinking()
	{
		float cycle = _onTime + _offTime;
		float c = (_time + _phase) % cycle;
		bool solid = c < _onTime;

		if (solid)
		{
			bool warning = c > _onTime - BlinkWarnTime;
			float alpha = warning && ((int)(c * 14f) & 1) == 0 ? 0.35f : 1f;
			Modulate = new Color(1f, 1f, 1f, alpha);
		}
		else
		{
			// Faint ghost so the player can see where it will come back.
			Modulate = new Color(1f, 1f, 1f, 0.12f);
		}

		SetSolid(solid);
	}

	private void UpdateCrumbling(float dt)
	{
		switch (_crumbleState)
		{
			case CrumbleState.Idle:
				if (_riding is not null && IsInstanceValid(_riding) && _riding.IsOnFloor())
				{
					_crumbleState = CrumbleState.Shaking;
					_crumbleTimer = _crumbleDelay;
				}

				break;
			case CrumbleState.Shaking:
				_crumbleTimer -= dt;
				Position = _home + new Vector2(Mathf.Sin(_time * 90f) * 2f, 0f);
				if (_crumbleTimer <= 0f)
				{
					_crumbleState = CrumbleState.Gone;
					_crumbleTimer = _respawnTime;
					Position = _home;
					Modulate = new Color(1f, 1f, 1f, 0.1f);
					SetSolid(false);
				}

				break;
			case CrumbleState.Gone:
				_crumbleTimer -= dt;
				if (_crumbleTimer <= 0f)
				{
					_crumbleState = CrumbleState.Idle;
					Modulate = Colors.White;
					SetSolid(true);
				}

				break;
		}
	}

	private void UpdateBouncy(float dt)
	{
		if (_compress > 0f)
		{
			_compress = Mathf.Max(0f, _compress - dt * 6f);
			QueueRedraw();
		}

		if (_riding is null || !IsInstanceValid(_riding) || _bounceCooldown > 0f)
		{
			return;
		}

		Vector2 v = _riding.Velocity;
		if (v.Y >= -20f)
		{
			_riding.Velocity = new Vector2(v.X, -_bounceSpeed);
			_bounceCooldown = BounceCooldown;
			_compress = 1f;
			QueueRedraw();
		}
	}

	private void SetSolid(bool solid)
	{
		if (_solid == solid || _shape is null)
		{
			return;
		}

		_solid = solid;
		_shape.Disabled = !solid;
	}

	// Handlers only record who is on the platform; all state changes happen in _PhysicsProcess.
	private void OnSensorBodyEntered(Node2D body)
	{
		if (body is CharacterBody2D character)
		{
			_riding = character;
			_onPlayerLandedSpecial?.Invoke(_kind);
		}
	}

	private void OnSensorBodyExited(Node2D body)
	{
		if (ReferenceEquals(body, _riding))
		{
			_riding = null;
		}
	}

	public override void _Draw()
	{
		float hw = _width * 0.5f;

		if (_kind == PlatformKind.OneWay)
		{
			var plank = new Rect2(-hw, -Half, _width, OneWayThickness);
			DrawRect(plank, new Color(AccentOneWay, 0.85f));
			Color dash = AccentOneWay.Darkened(0.45f);
			for (float x = -hw + 4f; x < hw - 8f; x += 12f)
			{
				DrawRect(new Rect2(x, -Half + 2f, 6f, 2f), dash);
			}

			return;
		}

		DrawRect(new Rect2(-hw, -Half, _width, PlatformSpec.Height), _body);
		DrawRect(new Rect2(-hw, -Half, _width, 3f), _body.Lightened(0.3f));
		DrawRect(new Rect2(-hw, Half - 3f, _width, 3f), _body.Darkened(0.35f));

		switch (_kind)
		{
			case PlatformKind.MovingHorizontal:
			case PlatformKind.MovingVertical:
			case PlatformKind.Orbit:
				DrawRect(new Rect2(-hw, 1f, _width, 3f), AccentMove);
				break;
			case PlatformKind.Blinking:
				DrawRect(new Rect2(-hw, 1f, _width, 3f), AccentBlink);
				break;
			case PlatformKind.Crumbling:
				DrawRect(new Rect2(-hw, 1f, _width, 3f), AccentCrumble);
				DrawLine(new Vector2(-8f, -Half), new Vector2(-3f, -1f), AccentCrumble.Darkened(0.5f), 1f);
				DrawLine(new Vector2(-3f, -1f), new Vector2(-6f, Half), AccentCrumble.Darkened(0.5f), 1f);
				DrawLine(new Vector2(14f, -Half), new Vector2(10f, 2f), AccentCrumble.Darkened(0.5f), 1f);
				break;
			case PlatformKind.Bouncy:
				DrawBounceSpring(hw);
				break;
			case PlatformKind.Conveyor:
				DrawConveyor(hw);
				break;
			case PlatformKind.Slow:
				DrawSlow(hw);
				break;
			case PlatformKind.SpeedBoost:
				DrawSpeedBoost(hw);
				break;
			case PlatformKind.TimeDrain:
				DrawTimeDrain(hw);
				break;
			case PlatformKind.Ice:
				DrawIce(hw);
				break;
		}
	}

	private void DrawSlow(float hw)
	{
		// Gooey purple sludge cap on top of the platform
		DrawRect(new Rect2(-hw, -Half, _width, 5f), AccentSlow);
		for (float x = -hw + 8f; x < hw - 8f; x += 18f)
		{
			DrawCircle(new Vector2(x, -Half + 5f), 2.5f, AccentSlow.Lightened(0.25f));
		}
	}

	private void DrawSpeedBoost(float hw)
	{
		DrawRect(new Rect2(-hw, -Half, _width, 4f), AccentSpeedBoost);
		float offset = Mathf.PosMod(_scroll * 1.4f, ChevronSpacing);
		for (float x = -hw + offset; x < hw - 5f; x += ChevronSpacing)
		{
			if (x < -hw + 1f)
			{
				continue;
			}

			DrawLine(new Vector2(x, -3f), new Vector2(x + 5f, 0f), AccentSpeedBoost, 2f);
			DrawLine(new Vector2(x + 5f, 0f), new Vector2(x, 3f), AccentSpeedBoost, 2f);
		}
	}

	private void DrawTimeDrain(float hw)
	{
		float pulse = 0.65f + 0.35f * Mathf.Sin(_scroll * 0.18f);
		Color stripe = new Color(AccentTimeDrain, pulse);
		DrawRect(new Rect2(-hw, -Half, _width, 4f), stripe);
		for (float x = -hw + 4f; x < hw - 10f; x += 14f)
		{
			DrawLine(new Vector2(x, -Half + 4f), new Vector2(x + 6f, Half - 2f), stripe, 2f);
		}
	}

	private void DrawIce(float hw)
	{
		DrawRect(new Rect2(-hw, -Half, _width, 5f), AccentIce);
		DrawRect(new Rect2(-hw, -Half, _width, 2f), Colors.White);
		for (float x = -hw + 10f; x < hw - 12f; x += 22f)
		{
			DrawLine(new Vector2(x, -Half + 3f), new Vector2(x + 8f, Half - 3f), new Color(1f, 1f, 1f, 0.45f), 1.5f);
		}
	}

	private void DrawBounceSpring(float hw)
	{
		float rise = 9f * (1f - _compress * 0.65f);
		float padY = -Half - rise - 3f;
		float padHalf = hw * 0.7f;
		DrawRect(new Rect2(-padHalf, padY, padHalf * 2f, 3f), AccentBounce);
		for (float x = -padHalf + 4f; x < padHalf - 4f; x += 8f)
		{
			DrawLine(new Vector2(x, -Half), new Vector2(x + 4f, padY + 3f), AccentBounce.Darkened(0.2f), 1f);
			DrawLine(new Vector2(x + 4f, padY + 3f), new Vector2(x + 8f, -Half), AccentBounce.Darkened(0.2f), 1f);
		}
	}

	private void DrawConveyor(float hw)
	{
		float dir = _conveyorSpeed >= 0f ? 1f : -1f;
		float offset = Mathf.PosMod(_scroll, ChevronSpacing);
		for (float x = -hw + offset; x < hw - 5f; x += ChevronSpacing)
		{
			if (x < -hw + 1f)
			{
				continue;
			}

			DrawLine(new Vector2(x, -3f), new Vector2(x + 4f * dir, 0f), AccentConveyor, 2f);
			DrawLine(new Vector2(x + 4f * dir, 0f), new Vector2(x, 3f), AccentConveyor, 2f);
		}
	}
}
