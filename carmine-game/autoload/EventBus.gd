extends Node

# Segnali Fonte Vitale & Combat
signal vitality_changed(current: float, maximum: float)
signal vitality_depleted
signal enemy_killed(enemy_node: Node2D, global_pos: Vector2, overkill_damage: float)
signal perfect_dodge_performed(global_pos: Vector2)
signal player_damaged(amount: float, source: Node2D)
signal projectile_fired(projectile: Node2D)

# Segnali Struttura Run & Stanze
signal room_cleared
signal perspective_changed(new_mode: StringName) # &"side_scroller" o &"top_down"
signal item_acquired(item_resource: Resource)
