using System;
using System.Collections.Generic;
using CarmineGame.Autoload;
using CarmineGame.Components;
using Godot;

namespace CarmineGame.Combat;

/// <summary>
/// Unified projectile for player and enemy attacks.
/// Uses project physics layers: PlayerProjectile (layer 6) and EnemyProjectile (layer 7).
/// </summary>
public partial class Projectile : Area2D
{
	private const uint WorldLayer = 1u;
	private const uint PlayerBodyLayer = 2u;
	private const uint PlayerHurtboxLayer = 8u;
	private const uint EnemyHurtboxLayer = 16u;
	private const uint PlayerProjectileLayer = 32u;
	private const uint EnemyProjectileLayer = 64u;

	private static readonly StringName GroupEnemies = new("enemies");
	private static readonly StringName GroupEnemyProjectiles = new("enemy_projectiles");
	private static readonly StringName GroupPlayer = new("player");
	private static readonly NodePath VitalityPath = new("VitalityComponent");
	private static readonly NodePath ModulateAlphaPath = new("modulate:a");

	private Vector2 _velocity;
	private float _damage;
	private float _lifetime;
	private bool _isPlayerProjectile;
	private bool _isCrit;
	private int _pierceRemaining;
	private int _bounceRemaining;
	private float _explosionRadius;
	private int _chainCount;
	private float _lifestealVitality;
	private float _homingStrength;
	private float _cryoDuration;
	private float _knockbackScale = 1.0f;
	private float _gravityScale;
	private float _burnDps;
	private float _burnDuration;
	private float _radius;
	private Color _color;
	private bool _destroyed;
	private float _age;

	private readonly HashSet<ulong> _hitEnemyIds = new();
	private Node2D? _homingTarget;
	private PhysicsRayQueryParameters2D? _bounceRayQuery;

	public void Setup(
		Vector2 position,
		Vector2 velocity,
		float damage,
		bool isPlayerProjectile,
		Color color,
		float radius = 5f,
		float lifetime = 2.4f,
		bool isCrit = false,
		int pierceCount = 0,
		int bounceCount = 0,
		float explosionRadius = 0f,
		int chainCount = 0,
		float lifestealVitality = 0f,
		float homingStrength = 0f,
		Node2D? homingTarget = null,
		float cryoDuration = 0f,
		float knockbackScale = 1.0f,
		float gravityScale = 0f,
		float burnDps = 0f,
		float burnDuration = 0f)
	{
		Position = position;
		_velocity = velocity;
		_damage = damage;
		_isPlayerProjectile = isPlayerProjectile;
		_color = color;
		_radius = radius;
		_lifetime = lifetime;
		_isCrit = isCrit;
		_pierceRemaining = pierceCount;
		_bounceRemaining = bounceCount;
		_explosionRadius = explosionRadius;
		_chainCount = chainCount;
		_lifestealVitality = lifestealVitality;
		_homingStrength = homingStrength;
		_homingTarget = homingTarget;
		_cryoDuration = cryoDuration;
		_knockbackScale = knockbackScale;
		_gravityScale = gravityScale;
		_burnDps = burnDps;
		_burnDuration = burnDuration;

		if (isPlayerProjectile)
		{
			CollisionLayer = PlayerProjectileLayer;
			CollisionMask = WorldLayer | EnemyHurtboxLayer;
		}
		else
		{
			CollisionLayer = EnemyProjectileLayer;
			CollisionMask = WorldLayer | PlayerBodyLayer | PlayerHurtboxLayer;
			AddToGroup(GroupEnemyProjectiles);
		}

		Monitorable = false;
		AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = radius } });
		BodyEntered += OnBodyEntered;
		AreaEntered += OnAreaEntered;
	}

	public override void _ExitTree()
	{
		BodyEntered -= OnBodyEntered;
		AreaEntered -= OnAreaEntered;
		_homingTarget = null;
		_hitEnemyIds.Clear();
	}

	public override void _PhysicsProcess(double delta)
	{
		if (_destroyed)
		{
			return;
		}

		float worldScale = _isPlayerProjectile ? 1.0f : (RunManager.Instance?.WorldTimeScale ?? 1.0f);
		float dt = (float)delta * worldScale;
		_age += dt;
		if (_age >= _lifetime)
		{
			Destroy();
			return;
		}

		if (_homingStrength > 0f)
		{
			if (_homingTarget is null || !IsInstanceValid(_homingTarget))
			{
				_homingTarget = _isPlayerProjectile ? FindNearestEnemy(GlobalPosition, 480f) : null;
			}

			if (_homingTarget is not null && IsInstanceValid(_homingTarget))
			{
				float speed = _velocity.Length();
				Vector2 desiredDir = (_homingTarget.GlobalPosition - GlobalPosition).Normalized();
				Vector2 currentDir = speed > 0.01f ? _velocity / speed : desiredDir;
				Vector2 nextDir = currentDir.Lerp(desiredDir, Mathf.Clamp(dt * _homingStrength, 0f, 1f)).Normalized();
				_velocity = nextDir * speed;
			}
		}

		if (_gravityScale > 0f)
		{
			_velocity.Y += 980f * _gravityScale * dt;
		}

		GlobalPosition += _velocity * dt;
		Rotation = _velocity.Angle();
	}

	/// <summary>
	/// Deflects an enemy projectile back as a supercharged player projectile.
	/// </summary>
	public bool DeflectByPlayer(Vector2 newDirection, float speedMultiplier = 1.65f, float damageMultiplier = 2.4f)
	{
		if (_destroyed || _isPlayerProjectile)
		{
			return false;
		}

		_isPlayerProjectile = true;
		_isCrit = true;
		_damage = MathF.Max(18f, _damage * damageMultiplier);
		float spd = MathF.Max(520f, _velocity.Length() * speedMultiplier);
		_velocity = newDirection.Normalized() * spd;
		_color = new Color("#4ef29b");
		_lifetime = MathF.Max(_lifetime, _age + 2.0f);
		_hitEnemyIds.Clear();

		RemoveFromGroup(GroupEnemyProjectiles);
		CollisionLayer = PlayerProjectileLayer;
		CollisionMask = WorldLayer | EnemyHurtboxLayer;
		QueueRedraw();
		SpawnImpactSpark(GlobalPosition, new Color("#4ef29b"), 8);
		return true;
	}

	private void OnAreaEntered(Area2D area)
	{
		if (_destroyed)
		{
			return;
		}

		if (_isPlayerProjectile)
		{
			if (area.GetParent() is IDamageableEnemy enemy && enemy.IsAlive)
			{
				HitEnemy(enemy);
			}
		}
		else
		{
			if (area.GetParent() is CharacterBody2d player)
			{
				HandlePlayerHit(player);
			}
		}
	}

	private void OnBodyEntered(Node2D body)
	{
		if (_destroyed)
		{
			return;
		}

		if (!_isPlayerProjectile && body is CharacterBody2d player)
		{
			HandlePlayerHit(player);
			return;
		}

		if (_isPlayerProjectile && body is IDamageableEnemy enemy && enemy.IsAlive)
		{
			HitEnemy(enemy);
			return;
		}

		if (body is StaticBody2D or AnimatableBody2D)
		{
			if (_isPlayerProjectile && _bounceRemaining > 0)
			{
				_bounceRemaining--;
				BounceOffWorld();
				return;
			}

			SpawnImpactSpark(GlobalPosition, _color, 4);
			Destroy();
		}
	}

	private void HitEnemy(IDamageableEnemy enemy)
	{
		ulong id = enemy.EnemyNode.GetInstanceId();
		if (!_hitEnemyIds.Add(id))
		{
			return;
		}

		float dmg = _damage;
		if (RunManager.Instance is not null && RunManager.Instance.HasRelic("executioner_edge") && enemy.HealthRatio <= 0.42f)
		{
			dmg *= 1.45f;
		}

		Vector2 knock = _velocity.Normalized() * (140f * _knockbackScale);
		enemy.TakeDamage(dmg, _isCrit, knock);
		if (_cryoDuration > 0f)
		{
			enemy.ApplySlow(0.55f, _cryoDuration);
		}
		SoundManager.Instance?.PlayHit(_isCrit);

		if (_lifestealVitality > 0f && RunManager.Instance is not null)
		{
			Node? player = GetTree()?.GetFirstNodeInGroup(GroupPlayer);
			VitalityComponent? vit = player?.GetNodeOrNull<VitalityComponent>(VitalityPath);
			vit?.ModifyVitality(_lifestealVitality);
		}

		if (_explosionRadius > 0f)
		{
			TriggerExplosion(GlobalPosition, _explosionRadius, _damage * 0.65f, id);
		}

		if (_chainCount > 0)
		{
			TriggerChainLightning(enemy.EnemyNode.GlobalPosition, _chainCount, _damage * 0.55f, id);
		}

		SpawnImpactSpark(GlobalPosition, _isCrit ? new Color("#ffe047") : _color, _isCrit ? 8 : 5);

		if (_pierceRemaining > 0)
		{
			_pierceRemaining--;
			_damage *= 0.88f;
			return;
		}

		Destroy();
	}

	private void HandlePlayerHit(CharacterBody2d player)
	{
		if (player.IsInvulnerable)
		{
			player.NotifyPerfectDodge(GlobalPosition, GetInstanceId());
			return;
		}

		VitalityComponent? vit = player.GetNodeOrNull<VitalityComponent>(VitalityPath);
		if (vit is not null && IsInstanceValid(vit))
		{
			if (player.TryConsumeKineticShield())
			{
				SpawnImpactSpark(GlobalPosition, new Color("#38f2ff"), 10);
				Destroy();
				return;
			}

			vit.TakeDamage(_damage, this);
			SoundManager.Instance?.PlayDamage();
			EventBus.Instance?.EmitWorldPopup(player.GlobalPosition + new Vector2(0f, -26f), $"-{_damage:0}s", new Color("#ff3b5c"));
		}

		SpawnImpactSpark(GlobalPosition, _color, 6);
		Destroy();
	}

	private void BounceOffWorld()
	{
		PhysicsDirectSpaceState2D? space = GetWorld2D()?.DirectSpaceState;
		if (space is not null)
		{
			Vector2 dir = _velocity.Normalized();
			_bounceRayQuery ??= new PhysicsRayQueryParameters2D { CollisionMask = WorldLayer };
			_bounceRayQuery.From = GlobalPosition - dir * 10f;
			_bounceRayQuery.To = GlobalPosition + dir * 18f;
			var hit = space.IntersectRay(_bounceRayQuery);
			if (hit.TryGetValue("normal", out Variant normalVar))
			{
				Vector2 n = (Vector2)normalVar;
				if (n.LengthSquared() > 0.01f)
				{
					_velocity = _velocity.Bounce(n.Normalized());
					GlobalPosition += n.Normalized() * 4f;
					SpawnImpactSpark(GlobalPosition, _color, 3);
					return;
				}
			}
		}

		_velocity = new Vector2(_velocity.X, -_velocity.Y);
	}

	private void TriggerExplosion(Vector2 center, float radius, float aoeDamage, ulong directHitId)
	{
		SoundManager.Instance?.PlayExplosion();
		var enemies = GetTree()?.GetNodesInGroup(GroupEnemies);
		if (enemies is not null)
		{
			float rSq = radius * radius;
			foreach (Node node in enemies)
			{
				if (node is IDamageableEnemy enemy && enemy.IsAlive && enemy.EnemyNode.GetInstanceId() != directHitId)
				{
					if (enemy.EnemyNode.GlobalPosition.DistanceSquaredTo(center) <= rSq)
					{
						Vector2 push = (enemy.EnemyNode.GlobalPosition - center).Normalized() * 190f;
						enemy.TakeDamage(aoeDamage, false, push);
					}
				}
			}
		}

		Node? parent = GetParent();
		if (parent is not null)
		{
			var ring = new Node2D { Position = center, ZIndex = 8 };
			float progress = 0f;
			ring.Draw += () =>
			{
				float r = Mathf.Lerp(8f, radius, progress);
				ring.DrawArc(Vector2.Zero, r, 0f, Mathf.Tau, 24, new Color("#ff7a38", 1f - progress), 3f);
				ring.DrawCircle(Vector2.Zero, r * 0.45f, new Color("#ffbe3b", 0.35f * (1f - progress)));
			};
			parent.AddChild(ring);
			Tween tw = ring.CreateTween();
			tw.TweenMethod(Callable.From<float>(v =>
			{
				progress = v;
				ring.QueueRedraw();
			}), 0f, 1f, 0.22f);
			tw.TweenCallback(Callable.From(ring.QueueFree));
		}
	}

	private void TriggerChainLightning(Vector2 origin, int maxChains, float chainDamage, ulong skipId)
	{
		var enemies = GetTree()?.GetNodesInGroup(GroupEnemies);
		if (enemies is null)
		{
			return;
		}

		Node? parent = GetParent();
		Vector2 prevPos = origin;
		int chained = 0;
		const float maxRangeSq = 280f * 280f;

		foreach (Node node in enemies)
		{
			if (chained >= maxChains)
			{
				break;
			}

			if (node is IDamageableEnemy enemy && enemy.IsAlive && enemy.EnemyNode.GetInstanceId() != skipId)
			{
				if (enemy.EnemyNode.GlobalPosition.DistanceSquaredTo(prevPos) <= maxRangeSq)
				{
					enemy.TakeDamage(chainDamage, false, Vector2.Zero);
					if (parent is not null)
					{
						var arc = new Line2D
						{
							Width = 2.5f,
							DefaultColor = new Color("#7cf7ff"),
							ZIndex = 9
						};
						Vector2 mid = (prevPos + enemy.EnemyNode.GlobalPosition) * 0.5f + new Vector2((float)GD.RandRange(-16, 16), (float)GD.RandRange(-16, 16));
						arc.AddPoint(prevPos);
						arc.AddPoint(mid);
						arc.AddPoint(enemy.EnemyNode.GlobalPosition);
						parent.AddChild(arc);
						Tween tw = arc.CreateTween();
						tw.TweenProperty(arc, ModulateAlphaPath, 0f, 0.16f);
						tw.TweenCallback(Callable.From(arc.QueueFree));
					}

					prevPos = enemy.EnemyNode.GlobalPosition;
					chained++;
				}
			}
		}
	}

	private Node2D? FindNearestEnemy(Vector2 from, float maxRange)
	{
		var enemies = GetTree()?.GetNodesInGroup(GroupEnemies);
		if (enemies is null)
		{
			return null;
		}

		Node2D? best = null;
		float bestSq = maxRange * maxRange;
		foreach (Node node in enemies)
		{
			if (node is IDamageableEnemy enemy && enemy.IsAlive)
			{
				float dSq = enemy.EnemyNode.GlobalPosition.DistanceSquaredTo(from);
				if (dSq < bestSq)
				{
					bestSq = dSq;
					best = enemy.EnemyNode;
				}
			}
		}

		return best;
	}

	private void SpawnImpactSpark(Vector2 pos, Color col, int amount)
	{
		Node? parent = GetParent();
		if (parent is null || !IsInstanceValid(parent))
		{
			return;
		}

		var spark = new CpuParticles2D
		{
			Position = pos,
			Emitting = true,
			OneShot = true,
			Explosiveness = 1f,
			Amount = amount,
			Lifetime = 0.22f,
			Spread = 180f,
			InitialVelocityMin = 60f,
			InitialVelocityMax = 150f,
			ScaleAmountMin = 2f,
			ScaleAmountMax = 3.5f,
			Color = col,
			ZIndex = 7
		};
		parent.AddChild(spark);
		spark.Finished += spark.QueueFree;
	}

	public void Vaporize()
	{
		if (_destroyed)
		{
			return;
		}

		SpawnImpactSpark(GlobalPosition, new Color("#38f2ff"), 4);
		Destroy();
	}

	private void Destroy()
	{
		if (_destroyed)
		{
			return;
		}

		_destroyed = true;
		QueueFree();
	}

	public override void _Draw()
	{
		Color core = _isCrit ? new Color("#fff6a8") : Colors.White;
		DrawCircle(Vector2.Zero, _radius * 1.45f, new Color(_color, 0.25f));
		DrawCircle(Vector2.Zero, _radius, _color);
		DrawCircle(Vector2.Zero, _radius * 0.48f, core);
		DrawLine(new Vector2(-_radius * 2.2f, 0f), Vector2.Zero, new Color(_color, 0.55f), _radius * 0.8f);
	}
}
