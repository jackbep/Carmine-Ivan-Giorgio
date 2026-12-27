using System;
using CarmineGame.Autoload;
using CarmineGame.Resources;
using Godot;

namespace CarmineGame.Visuals;

public enum RigPoseState
{
	Idle,
	Run,
	Jump,
	Fall,
	Crouch,
	Slide,
	Dash,
	WallSlide,
	LedgeGrab
}

/// <summary>
/// High-contrast minimal geometric/procedural character rig with 2-segment articulated limbs,
/// pulsing reactor core, aim-tracking visor + dash micro-trail, multi-segment Verlet cape/scarf,
/// diegetic dash/cooldown/style-rank/stasis indicators, and death dissolve.
/// </summary>
[GlobalClass]
public partial class PlayerVisualRig : Node2D
{
	private const int ScarfNodes = 8;
	private const float ScarfSegmentLen = 5.4f;

	private static readonly Color BodyDarkFill = new("#0b0f18");
	private static readonly Color BodyMidFill = new("#151e30");
	private static readonly Color BodyOutline = new("#eef6ff");
	private static readonly Color CriticalRed = new("#ff3b5c");
	private static readonly Color WarningAmber = new("#ffbe3b");
	private static readonly Color StasisCyan = new("#7cf7ff");

	private readonly Vector2[] _scarfPoints = new Vector2[ScarfNodes];
	private readonly Vector2[] _scarfPrev = new Vector2[ScarfNodes];
	private readonly Vector2[] _scarfDrawBuffer = new Vector2[ScarfNodes];
	private readonly Vector2[] _torsoPoly = new Vector2[4];
	private readonly Vector2[] _headPoly = new Vector2[5];
	private readonly Vector2[] _visorTrail = new Vector2[5];

	private float _time;
	private float _runCycle;
	private float _facing = 1f;
	private float _aimAngle;
	private float _vitalityRatio = 1.0f;
	private float _dashProgress = 1.0f;
	private int _dashCharges = 3;
	private int _maxDashCharges = 3;
	private float _chronoBurstProgress = 1.0f;
	private int _styleRankIndex;
	private bool _isInvulnerable;
	private bool _hasShield;
	private bool _isDead;
	private float _deathDissolve;
	private float _flashTimer;
	private Vector2 _squash = Vector2.One;
	private Vector2 _velocity;
	private RigPoseState _pose = RigPoseState.Idle;

	private Color _accentColor = new("#38f2ff");
	private Color _secondaryColor = new("#e2f6ff");

	public Node2D ArmSocket { get; private set; } = null!;
	public Node2D ShoulderSocket { get; private set; } = null!;
	public Node2D BackSocket { get; private set; } = null!;
	public Node2D HeadSocket { get; private set; } = null!;

	public Color AccentColor => _accentColor;
	public float Facing => _facing;
	public RigPoseState CurrentPose => _pose;

	public override void _Ready()
	{
		EnsureSockets();
		for (int i = 0; i < ScarfNodes; i++)
		{
			_scarfPoints[i] = new Vector2(-i * ScarfSegmentLen, -14f);
			_scarfPrev[i] = _scarfPoints[i];
		}
	}

	public void EnsureSockets()
	{
		if (ArmSocket is not null && IsInstanceValid(ArmSocket))
		{
			return;
		}

		ArmSocket = new Node2D { Name = "ArmSocket", Position = new Vector2(5f, -4f), ZIndex = 2 };
		ShoulderSocket = new Node2D { Name = "ShoulderSocket", Position = new Vector2(-4f, -13f), ZIndex = 3 };
		BackSocket = new Node2D { Name = "BackSocket", Position = new Vector2(-6f, -6f), ZIndex = -1 };
		HeadSocket = new Node2D { Name = "HeadSocket", Position = new Vector2(0f, -20f), ZIndex = 2 };

		AddChild(BackSocket);
		AddChild(ArmSocket);
		AddChild(ShoulderSocket);
		AddChild(HeadSocket);
	}

	public void ApplyArchetypeColors(CharacterArchetype archetype)
	{
		_accentColor = archetype.AccentColor;
		_secondaryColor = archetype.SecondaryColor;
		QueueRedraw();
	}

	public void TriggerDamageFlash() => _flashTimer = 0.14f;

	public void TriggerDeathDissolve()
	{
		_isDead = true;
		_deathDissolve = 0f;
	}

	public override void _Process(double delta)
	{
		if (_isDead && _deathDissolve < 1f)
		{
			_deathDissolve = Mathf.Min(1f, _deathDissolve + (float)delta * 2.2f);
			Modulate = new Color(1f, 1f, 1f, 1f - _deathDissolve);
			QueueRedraw();
		}
	}

	public void UpdateRigState(
		float dt,
		RigPoseState pose,
		float facing,
		float aimAngle,
		Vector2 velocity,
		Vector2 squash,
		float vitalityRatio,
		int dashCharges,
		int maxDashCharges,
		float dashChargeProgress,
		float chronoBurstProgress,
		int styleRankIndex,
		bool isInvulnerable,
		bool hasShield)
	{
		EnsureSockets();
		_time += dt;
		_pose = pose;
		_facing = facing >= 0f ? 1f : -1f;
		_aimAngle = aimAngle;
		_velocity = velocity;
		_squash = squash;
		_vitalityRatio = Mathf.Clamp(vitalityRatio, 0f, 1f);
		_dashCharges = dashCharges;
		_maxDashCharges = Math.Max(1, maxDashCharges);
		_dashProgress = Mathf.Clamp(dashChargeProgress, 0f, 1f);
		_chronoBurstProgress = Mathf.Clamp(chronoBurstProgress, 0f, 1f);
		_styleRankIndex = Math.Clamp(styleRankIndex, 0, 5);
		_isInvulnerable = isInvulnerable;
		_hasShield = hasShield;

		if (_flashTimer > 0f)
		{
			_flashTimer = MathF.Max(0f, _flashTimer - dt);
		}

		if (pose == RigPoseState.Run)
		{
			float speedFactor = Mathf.Clamp(MathF.Abs(velocity.X) / 480f, 0.45f, 2.3f);
			_runCycle += dt * 13.5f * speedFactor;
		}
		else if (pose == RigPoseState.Idle)
		{
			_runCycle = Mathf.MoveToward(_runCycle, MathF.Round(_runCycle / MathF.PI) * MathF.PI, dt * 8f);
		}

		UpdateSocketTransforms();
		UpdateScarfPhysics(dt);
		QueueRedraw();
	}

	private void UpdateSocketTransforms()
	{
		float crouchY = _pose is RigPoseState.Crouch or RigPoseState.Slide ? 8f : 0f;
		float leanX = _pose switch
		{
			RigPoseState.Run => _facing * 4.0f,
			RigPoseState.Dash => _facing * 6.5f,
			RigPoseState.Slide => _facing * 5.5f,
			_ => 0f
		};

		float bobY = _pose == RigPoseState.Run
			? -MathF.Abs(MathF.Sin(_runCycle)) * 2.6f
			: (_pose == RigPoseState.Idle ? MathF.Sin(_time * 3.2f) * 1.2f : 0f);

		ArmSocket.Position = new Vector2(_facing * 5f + leanX, -4f + crouchY + bobY);
		ArmSocket.Rotation = _aimAngle;
		ArmSocket.Scale = new Vector2(1f, MathF.Cos(_aimAngle) < 0f ? -1f : 1f);

		ShoulderSocket.Position = new Vector2(-_facing * 5f + leanX * 0.6f, -15f + crouchY + bobY);
		ShoulderSocket.Scale = new Vector2(_facing, 1f);

		BackSocket.Position = new Vector2(-_facing * 6.5f + leanX * 0.5f, -5f + crouchY + bobY);
		BackSocket.Scale = new Vector2(_facing, 1f);
		BackSocket.Rotation = _pose == RigPoseState.Slide ? -_facing * 0.45f : (_pose == RigPoseState.Dash ? -_facing * 0.25f : 0f);

		HeadSocket.Position = new Vector2(leanX, -19.5f + crouchY + bobY);
		HeadSocket.Scale = new Vector2(_facing, 1f);
	}

	private void UpdateScarfPhysics(float dt)
	{
		Vector2 anchor = HeadSocket.Position + new Vector2(-_facing * 3.5f, 5f);
		_scarfPoints[0] = anchor;
		_scarfPrev[0] = anchor;

		Vector2 dragForce = new(-_velocity.X * 0.048f - _facing * 26f, -_velocity.Y * 0.025f + 16f);
		float flutter = MathF.Sin(_time * (8f + MathF.Min(14f, _velocity.Length() * 0.016f))) * (6.5f + MathF.Min(12f, _velocity.Length() * 0.01f));

		for (int i = 1; i < ScarfNodes; i++)
		{
			Vector2 cur = _scarfPoints[i];
			Vector2 prev = _scarfPrev[i];
			_scarfPrev[i] = cur;

			Vector2 vel = (cur - prev) * 0.85f;
			Vector2 wave = new(0f, flutter * (i / (float)ScarfNodes) * dt * 8f);
			_scarfPoints[i] = cur + vel + dragForce * dt + wave;
		}

		for (int iter = 0; iter < 3; iter++)
		{
			_scarfPoints[0] = anchor;
			for (int i = 1; i < ScarfNodes; i++)
			{
				Vector2 delta = _scarfPoints[i] - _scarfPoints[i - 1];
				float len = delta.Length();
				if (len > 0.001f)
				{
					_scarfPoints[i] = _scarfPoints[i - 1] + (delta / len) * ScarfSegmentLen;
				}
			}
		}
	}

	public override void _Draw()
	{
		Color visorCol = ResolveVisorColor();
		Color coreAccent = _flashTimer > 0f ? Colors.White : _accentColor;
		Color outlineCol = _flashTimer > 0f ? Colors.White : (_isInvulnerable ? _accentColor.Lightened(0.45f) : BodyOutline);

		// 1) Style Rank Diegetic Aura (C .. SS)
		if (_styleRankIndex >= 1)
		{
			float auraAlpha = 0.07f + _styleRankIndex * 0.04f;
			float auraRadius = 25f + _styleRankIndex * 2.2f + MathF.Sin(_time * 6f) * 1.5f;
			DrawArc(new Vector2(0f, -2f), auraRadius, 0f, Mathf.Tau, 28, new Color(coreAccent, auraAlpha), 1.5f + _styleRankIndex * 0.3f);
			if (_styleRankIndex >= 4)
			{
				float a0 = _time * 3.4f;
				DrawArc(new Vector2(0f, -2f), auraRadius + 4f, a0, a0 + Mathf.Pi * 0.55f, 12, new Color(coreAccent, 0.55f), 1.8f);
				DrawArc(new Vector2(0f, -2f), auraRadius + 4f, a0 + Mathf.Pi, a0 + Mathf.Pi * 1.55f, 12, new Color(coreAccent, 0.55f), 1.8f);
			}
		}

		// 2) Kronos Radial Time Dilation Ring
		if (RunManager.Instance is not null && RunManager.Instance.IsTimeDilationActive)
		{
			float ratio = Mathf.Clamp(RunManager.Instance.TimeDilationRemaining / RunManager.TimeDilationDuration, 0f, 1f);
			DrawArc(new Vector2(0f, -2f), 31f, -Mathf.Pi * 0.5f, -Mathf.Pi * 0.5f + Mathf.Tau * ratio, 32, StasisCyan, 2.4f);
			DrawArc(new Vector2(0f, -2f), 35f, _time * 2.5f, _time * 2.5f + Mathf.Pi, 16, new Color(StasisCyan, 0.4f), 1.4f);
		}

		// 3) Kinetic Shield Hex Indicator
		if (_hasShield)
		{
			DrawArc(new Vector2(0f, -2f), 26f, 0f, Mathf.Tau, 6, new Color("#38f2ff", 0.45f), 1.5f);
		}

		// 4) Diegetic Dash Charge Pips
		DrawDiegeticIndicators(coreAccent);

		// 5) Multi-segment Verlet Cape / Scarf
		for (int i = 0; i < ScarfNodes; i++)
		{
			_scarfDrawBuffer[i] = _scarfPoints[i];
		}
		DrawPolyline(_scarfDrawBuffer, new Color(coreAccent, 0.90f), 4.8f, true);
		DrawPolyline(_scarfDrawBuffer, new Color(Colors.White, 0.42f), 1.4f, true);

		// 6) Squash-and-stretch body transform
		Vector2 pivot = new(0f, 28f);
		DrawSetTransform(pivot - new Vector2(0f, 28f * _squash.Y), 0f, _squash);

		float crouchY = _pose is RigPoseState.Crouch or RigPoseState.Slide ? 8f : 0f;
		float bodyTilt = _pose switch
		{
			RigPoseState.Run => _facing * 0.16f,
			RigPoseState.Dash => _facing * 0.36f,
			RigPoseState.Slide => _facing * 0.48f,
			RigPoseState.Fall => -_facing * 0.08f,
			_ => 0f
		};

		float bobY = _pose == RigPoseState.Run
			? -MathF.Abs(MathF.Sin(_runCycle)) * 2.6f
			: (_pose == RigPoseState.Idle ? MathF.Sin(_time * 3.2f) * 1.1f : 0f);

		Vector2 torsoCenter = new(_facing * (_pose == RigPoseState.Slide ? 3.5f : 0f), -2f + crouchY + bobY);

		// Back Arm (2-segment articulated support arm)
		DrawArticulatedArm(torsoCenter + new Vector2(-_facing * 4f, -6f), isFront: false, coreAccent, outlineCol);

		// Articulated 2-segment Legs (thigh + shin + knee joint)
		DrawLegs(crouchY, bobY, coreAccent, outlineCol);

		// Torso with rim-light & vitality-reactive core
		DrawTorso(torsoCenter, bodyTilt, coreAccent, outlineCol);

		// Front Arm (2-segment articulated aiming arm)
		DrawArticulatedArm(torsoCenter + new Vector2(_facing * 4f, -5f), isFront: true, coreAccent, outlineCol);

		// Head & Expressive Aim-Tracking Visor
		Vector2 headCenter = new(torsoCenter.X + MathF.Sin(bodyTilt) * 14f, -19.5f + crouchY + bobY);
		DrawHeadAndVisor(headCenter, bodyTilt * 0.55f, visorCol, outlineCol);

		DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
	}

	private void DrawDiegeticIndicators(Color accent)
	{
		float startAngle = Mathf.Pi * 0.68f;
		float arcSpan = Mathf.Pi * 0.64f;

		for (int i = 0; i < _maxDashCharges; i++)
		{
			float t = _maxDashCharges > 1 ? i / (float)(_maxDashCharges - 1) : 0.5f;
			float a = startAngle + (t - 0.5f) * arcSpan + Mathf.Pi * 0.5f;
			Vector2 pipPos = new Vector2(-_facing * 14f, 6f) + Vector2.FromAngle(a) * 10f;
			if (i < _dashCharges)
			{
				DrawCircle(pipPos, 2.5f, accent);
				DrawCircle(pipPos, 1.0f, Colors.White);
			}
			else
			{
				DrawCircle(pipPos, 2.2f, new Color(accent, 0.22f));
				if (i == _dashCharges && _dashProgress > 0.02f)
				{
					DrawArc(pipPos, 3.0f, -Mathf.Pi * 0.5f, -Mathf.Pi * 0.5f + Mathf.Tau * _dashProgress, 10, accent, 1.2f);
				}
			}
		}

		if (_chronoBurstProgress < 0.99f)
		{
			DrawArc(new Vector2(0f, 24f), 13.5f, 0f, Mathf.Tau * _chronoBurstProgress, 18, new Color("#38f2ff", 0.35f), 1.4f);
		}
	}

	private void DrawArticulatedArm(Vector2 shoulderPos, bool isFront, Color accent, Color outline)
	{
		float swing = _pose == RigPoseState.Run ? MathF.Sin(_runCycle + (isFront ? MathF.PI : 0f)) * 0.55f : 0f;
		float targetAngle = isFront ? _aimAngle : (_facing > 0 ? 0.55f + swing : MathF.PI - 0.55f - swing);
		Vector2 dir = Vector2.FromAngle(targetAngle);
		Vector2 elbow = shoulderPos + dir * 6.5f + new Vector2(0f, isFront ? 1.5f : 2.5f);
		Vector2 hand = shoulderPos + dir * 13.0f;

		Color fill = isFront ? BodyDarkFill : BodyMidFill;
		Color rim = isFront ? outline : new Color(outline, 0.5f);

		DrawLine(shoulderPos, elbow, fill, 3.8f);
		DrawLine(elbow, hand, fill, 3.2f);
		DrawLine(shoulderPos, elbow, rim, 1.4f);
		DrawLine(elbow, hand, rim, 1.4f);
		DrawCircle(elbow, 1.8f, accent);
		if (isFront) DrawCircle(hand, 1.8f, rim);
	}

	private void DrawLegs(float crouchY, float bobY, Color accent, Color outline)
	{
		Vector2 hip = new(0f, 8f + crouchY * 0.7f + bobY);
		Vector2 leftFoot, rightFoot, leftKnee, rightKnee;

		switch (_pose)
		{
			case RigPoseState.Run:
			{
				float s1 = MathF.Sin(_runCycle);
				float c1 = MathF.Cos(_runCycle);
				leftFoot = new Vector2(s1 * 12f, 27f - MathF.Max(0f, c1) * 7.5f);
				rightFoot = new Vector2(-s1 * 12f, 27f - MathF.Max(0f, -c1) * 7.5f);
				leftKnee = (hip + leftFoot) * 0.5f + new Vector2(_facing * 4.2f, -2.5f);
				rightKnee = (hip + rightFoot) * 0.5f + new Vector2(_facing * 4.2f, -2.5f);
				break;
			}
			case RigPoseState.Jump:
				leftFoot = new Vector2(_facing * 5f, 21f);
				rightFoot = new Vector2(-_facing * 5f, 25f);
				leftKnee = new Vector2(_facing * 8f, 14f);
				rightKnee = new Vector2(-_facing * 2f, 17f);
				break;
			case RigPoseState.Fall:
				leftFoot = new Vector2(_facing * 3.5f, 26f);
				rightFoot = new Vector2(-_facing * 5.5f, 23f);
				leftKnee = new Vector2(_facing * 5.5f, 17f);
				rightKnee = new Vector2(-_facing * 3f, 15.5f);
				break;
			case RigPoseState.Crouch:
				leftFoot = new Vector2(_facing * 6.5f, 27f);
				rightFoot = new Vector2(-_facing * 6.5f, 27f);
				leftKnee = new Vector2(_facing * 9.5f, 18.5f);
				rightKnee = new Vector2(-_facing * 2.5f, 18.5f);
				break;
			case RigPoseState.Slide:
				leftFoot = new Vector2(_facing * 18f, 26f);
				rightFoot = new Vector2(-_facing * 8.5f, 27f);
				leftKnee = new Vector2(_facing * 9.5f, 21f);
				rightKnee = new Vector2(-_facing * 4f, 22f);
				break;
			case RigPoseState.Dash:
				leftFoot = new Vector2(-_facing * 13f, 21f);
				rightFoot = new Vector2(-_facing * 6.5f, 25f);
				leftKnee = new Vector2(-_facing * 5f, 15f);
				rightKnee = new Vector2(-_facing * 1f, 17f);
				break;
			default:
				leftFoot = new Vector2(_facing * 4.5f, 27f);
				rightFoot = new Vector2(-_facing * 4.5f, 27f);
				leftKnee = (hip + leftFoot) * 0.5f + new Vector2(_facing * 1.8f, 0f);
				rightKnee = (hip + rightFoot) * 0.5f + new Vector2(_facing * 1.8f, 0f);
				break;
		}

		// Back leg (thigh + knee + shin)
		DrawLine(hip, rightKnee, BodyMidFill, 4.6f);
		DrawLine(rightKnee, rightFoot, BodyMidFill, 3.8f);
		DrawLine(hip, rightKnee, new Color(outline, 0.52f), 1.4f);
		DrawLine(rightKnee, rightFoot, new Color(outline, 0.52f), 1.4f);
		DrawCircle(rightKnee, 1.8f, new Color(accent, 0.65f));

		// Front leg (thigh + knee + shin + boot accent)
		DrawLine(hip, leftKnee, BodyDarkFill, 5.2f);
		DrawLine(leftKnee, leftFoot, BodyDarkFill, 4.2f);
		DrawLine(hip, leftKnee, outline, 1.7f);
		DrawLine(leftKnee, leftFoot, outline, 1.7f);
		DrawCircle(leftKnee, 2.0f, accent);
		DrawCircle(leftFoot, 2.2f, accent);
	}

	private void DrawTorso(Vector2 center, float tilt, Color accent, Color outline)
	{
		float cos = MathF.Cos(tilt);
		float sin = MathF.Sin(tilt);
		Vector2 Rot(float x, float y) => center + new Vector2(x * cos - y * sin, x * sin + y * cos);

		_torsoPoly[0] = Rot(-7.2f, -10.5f);
		_torsoPoly[1] = Rot(7.2f, -10.5f);
		_torsoPoly[2] = Rot(5.2f, 10f);
		_torsoPoly[3] = Rot(-5.2f, 10f);

		DrawColoredPolygon(_torsoPoly, BodyDarkFill);
		DrawPolyline(_torsoPoly, outline, 1.9f, true);
		DrawLine(_torsoPoly[3], _torsoPoly[0], outline, 1.9f);

		// Rim-light accent along front chest edge
		DrawLine(Rot(_facing * 6.4f, -9f), Rot(_facing * 4.6f, 8f), new Color(accent, 0.65f), 1.6f);

		// Pulsing reactor core (pulses faster at <25% vitality)
		float pulseSpeed = _vitalityRatio <= 0.25f ? 14f : 4.2f;
		float corePulse = 0.65f + 0.35f * MathF.Sin(_time * pulseSpeed);
		Vector2 corePos = Rot(_facing * 1.8f, -2f);
		DrawCircle(corePos, 3.8f, new Color(accent, 0.28f * corePulse));
		DrawCircle(corePos, 2.1f, _vitalityRatio <= 0.25f ? CriticalRed : accent);
		DrawCircle(corePos, 1.0f, Colors.White);
	}

	private void DrawHeadAndVisor(Vector2 center, float tilt, Color visorCol, Color outline)
	{
		float cos = MathF.Cos(tilt);
		float sin = MathF.Sin(tilt);
		Vector2 Rot(float x, float y) => center + new Vector2(x * cos - y * sin, x * sin + y * cos);

		_headPoly[0] = Rot(-6.8f, -7.2f);
		_headPoly[1] = Rot(6.2f, -7.2f);
		_headPoly[2] = Rot(8.0f, -1.0f);
		_headPoly[3] = Rot(6.8f, 5.0f);
		_headPoly[4] = Rot(-6.0f, 5.5f);

		DrawColoredPolygon(_headPoly, BodyMidFill);
		DrawPolyline(_headPoly, outline, 1.9f, true);
		DrawLine(_headPoly[4], _headPoly[0], outline, 1.9f);

		// Aim-tracking visor tilt
		float aimPitch = Mathf.Clamp(MathF.Sin(_aimAngle) * 2.2f, -2.2f, 2.2f);
		Vector2 visorStart = Rot(_facing * 0.5f, -1.8f);
		Vector2 visorEnd = Rot(_facing * 7.6f, -1.2f + aimPitch);

		// Micro-trail on dash
		if (_pose == RigPoseState.Dash)
		{
			for (int i = 0; i < _visorTrail.Length; i++)
			{
				_visorTrail[i] = visorStart - new Vector2(_facing * i * 4.5f, 0f);
			}
			DrawPolyline(_visorTrail, new Color(visorCol, 0.45f), 2.2f, true);
		}

		DrawLine(visorStart, visorEnd, new Color(visorCol, 0.38f), 5.8f);
		DrawLine(visorStart, visorEnd, visorCol, 2.5f);
		DrawCircle(visorEnd, 1.4f, Colors.White);
	}

	private Color ResolveVisorColor()
	{
		if (_flashTimer > 0f) return Colors.White;
		if (_vitalityRatio <= 0.25f)
		{
			float pulse = 0.5f + 0.5f * MathF.Sin(_time * 12f);
			return CriticalRed.Lerp(Colors.White, pulse * 0.35f);
		}
		if (_vitalityRatio <= 0.50f) return WarningAmber;
		return _accentColor;
	}
}
