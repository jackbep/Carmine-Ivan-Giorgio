using Godot;
using System;

public partial class CharacterBody2d : CharacterBody2D
{
	public const float Speed = 300.0f;
	public const float JumpVelocity = -400.0f;

	private float _surfaceSpeedMultiplier = 1.0f;
	private float _surfaceAccelMultiplier = 1.0f;
	private float _surfaceTimer;
	private float _boostMultiplier = 1.0f;
	private float _boostTimer;

	/// <summary>
	/// Applies a short-lived surface movement modifier (e.g. mud slow or ice low-friction).
	/// Refreshed each physics frame while standing on the platform.
	/// </summary>
	public void ApplySurfaceModifier(float speedMultiplier, float accelMultiplier, float duration = 0.12f)
	{
		_surfaceSpeedMultiplier = speedMultiplier;
		_surfaceAccelMultiplier = accelMultiplier;
		_surfaceTimer = duration;
	}

	/// <summary>
	/// Applies a lingering speed boost (e.g. from a SpeedBoost pad).
	/// </summary>
	public void ApplySpeedBoost(float multiplier, float duration)
	{
		if (multiplier >= _boostMultiplier)
		{
			_boostMultiplier = multiplier;
		}
		if (duration > _boostTimer)
		{
			_boostTimer = duration;
		}
	}

	/// <summary>Resets all temporary movement modifiers (e.g. on respawn or level start).</summary>
	public void ResetMovementModifiers()
	{
		_surfaceSpeedMultiplier = 1.0f;
		_surfaceAccelMultiplier = 1.0f;
		_surfaceTimer = 0.0f;
		_boostMultiplier = 1.0f;
		_boostTimer = 0.0f;
	}

	public override void _PhysicsProcess(double delta)
	{
		float dt = (float)delta;

		if (_surfaceTimer > 0.0f)
		{
			_surfaceTimer -= dt;
			if (_surfaceTimer <= 0.0f)
			{
				_surfaceSpeedMultiplier = 1.0f;
				_surfaceAccelMultiplier = 1.0f;
			}
		}

		if (_boostTimer > 0.0f)
		{
			_boostTimer -= dt;
			if (_boostTimer <= 0.0f)
			{
				_boostMultiplier = 1.0f;
			}
		}

		Vector2 velocity = Velocity;

		if (!IsOnFloor())
		{
			velocity += GetGravity() * dt;
		}

		//jump.
		if (Input.IsActionPressed("jump") && IsOnFloor())
		{
			velocity.Y = JumpVelocity;
		}

		//movement
		float effectiveSpeed = Speed * _surfaceSpeedMultiplier * _boostMultiplier;
		float directionX = Input.GetAxis("move_left", "move_right");
		if (Mathf.Abs(directionX) > 0.01f)
		{
			float targetX = directionX * effectiveSpeed;
			if (_surfaceAccelMultiplier < 0.99f)
			{
				velocity.X = Mathf.MoveToward(velocity.X, targetX, effectiveSpeed * _surfaceAccelMultiplier * dt * 10.0f);
			}
			else
			{
				velocity.X = targetX;
			}
		}
		else
		{
			float decel = _surfaceAccelMultiplier < 0.99f
				? effectiveSpeed * _surfaceAccelMultiplier * dt * 8.0f
				: effectiveSpeed;
			velocity.X = Mathf.MoveToward(Velocity.X, 0, decel);
		}

		//dash
		if (Input.IsActionJustPressed("dash"))
		{
			Vector2 direction = Input.GetVector("move_left", "move_right", "move_up", "move_down");
			Position += direction * 200f;
		}

		Velocity = velocity;
		MoveAndSlide();
	}
}
