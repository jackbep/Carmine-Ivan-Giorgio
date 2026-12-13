class_name StatSheet
extends Node

signal stat_changed(stat: StatModifier.StatType, new_value: float)

# Valori base configurabili dall'Ispettore per ogni personaggio o nemico
@export var base_stats: Dictionary = {
	StatModifier.StatType.MAX_VITALITY: 100.0,
	StatModifier.StatType.VITALITY_DECAY_RATE: 3.5, # Perde 3.5 unità al secondo di base
	StatModifier.StatType.VITALITY_GAIN_KILL: 12.0,
	StatModifier.StatType.VITALITY_GAIN_DODGE: 18.0,
	StatModifier.StatType.MOVE_SPEED: 200.0,
	StatModifier.StatType.SPRINT_MULTIPLIER: 1.4,
	StatModifier.StatType.DASH_COOLDOWN: 0.65,
	StatModifier.StatType.FIRE_RATE: 4.0, # Colpi al secondo
	StatModifier.StatType.BULLET_DAMAGE: 10.0,
	StatModifier.StatType.BULLET_SPEED: 450.0
}

var _modifiers: Array[StatModifier] = []
var _cached_values: Dictionary = {}

func _ready() -> void:
	recalculate_all()

func add_modifier(mod: StatModifier) -> void:
	_modifiers.append(mod)
	_recalculate_stat(mod.stat)

func remove_modifiers_by_source(source_id: StringName) -> void:
	var affected_stats: Array[StatModifier.StatType] = []
	for i in range(_modifiers.size() - 1, -1, -1):
		if _modifiers[i].source_id == source_id:
			var st := _modifiers[i].stat
			if not affected_stats.has(st):
				affected_stats.append(st)
			_modifiers.remove_at(i)
	for st in affected_stats:
		_recalculate_stat(st)

func get_stat(stat: StatModifier.StatType) -> float:
	if not _cached_values.has(stat):
		_recalculate_stat(stat)
	return _cached_values[stat]

func recalculate_all() -> void:
	for stat in base_stats.keys():
		_recalculate_stat(stat)

func _recalculate_stat(stat: StatModifier.StatType) -> void:
	var base: float = base_stats.get(stat, 0.0)
	var flat_sum: float = 0.0
	var percent_sum: float = 0.0
	var multiplier: float = 1.0
	var has_override: bool = false
	var override_val: float = 0.0

	for mod in _modifiers:
		if mod.stat != stat:
			continue
		match mod.operation:
			StatModifier.Operation.FLAT_ADD:
				flat_sum += mod.value
			StatModifier.Operation.PERCENT_ADD:
				percent_sum += mod.value
			StatModifier.Operation.MULTIPLY:
				multiplier *= mod.value
			StatModifier.Operation.OVERRIDE:
				has_override = true
				override_val = mod.value

	var final_value: float = override_val if has_override else ((base + flat_sum) * (1.0 + percent_sum) * multiplier)
	final_value = maxf(0.0, final_value) # Evita valori negativi assurdi

	var old_value: float = _cached_values.get(stat, -1.0)
	_cached_values[stat] = final_value
	if not is_equal_approx(old_value, final_value):
		stat_changed.emit(stat, final_value)
