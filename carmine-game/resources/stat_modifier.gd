class_name StatModifier
extends Resource

enum StatType {
	MAX_VITALITY,
	VITALITY_DECAY_RATE,    # Quanto velocemente scende la Fonte Vitale al secondo
	VITALITY_GAIN_KILL,     # Energia recuperata per kill
	VITALITY_GAIN_DODGE,    # Energia recuperata per schivata perfetta
	MOVE_SPEED,
	SPRINT_MULTIPLIER,
	DASH_COOLDOWN,
	FIRE_RATE,
	BULLET_DAMAGE,
	BULLET_SPEED
}

enum Operation {
	FLAT_ADD,       # Somma piatta (es. +5.0)
	PERCENT_ADD,    # Somma percentuale additiva (es. +0.20 = +20%)
	MULTIPLY,       # Moltiplicatore puro (es. 2.0 = raddoppia, 0.0 = azzera)
	OVERRIDE        # Sovrascrive forzatamente il valore (utile per i Boss speciali)
}

@export var stat: StatType
@export var operation: Operation = Operation.FLAT_ADD
@export var value: float = 0.0
@export var source_id: StringName = &"" # Es. &"item_hourglass" o &"boss_speed_rule"
