using Godot;

namespace CarmineGame.Combat;

/// <summary>
/// Common damage interface implemented by regular enemies and bosses so projectiles,
/// chain lightning, explosions, and dash shockwaves affect them uniformly.
/// </summary>
public interface IDamageableEnemy
{
	Node2D EnemyNode { get; }
	bool IsAlive { get; }
	float ContactDamage { get; }
	float HealthRatio { get; }
	void TakeDamage(float amount, bool isCrit, Vector2 knockback);
	void ApplySlow(float factor, float duration);
}
