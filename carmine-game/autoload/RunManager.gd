extends Node

enum PerspectiveMode { SIDE_SCROLLER, TOP_DOWN }

var current_perspective: PerspectiveMode = PerspectiveMode.SIDE_SCROLLER
var master_seed: int = 0
var room_rng := RandomNumberGenerator.new()
var loot_rng := RandomNumberGenerator.new()

# Dati persistenti del Player tra una stanza e l'altra
var current_vitality: float = 100.0
var max_vitality: float = 100.0
var acquired_items: Array[Resource] = []
var enemies_killed_count: int = 0

func start_new_run(custom_seed: int = -1) -> void:
	master_seed = custom_seed if custom_seed != -1 else randi()
	room_rng.seed = master_seed
	loot_rng.seed = master_seed + 1337
	
	current_perspective = PerspectiveMode.SIDE_SCROLLER
	max_vitality = 100.0
	current_vitality = max_vitality
	acquired_items.clear()
	enemies_killed_count = 0

func set_perspective(mode: PerspectiveMode) -> void:
	if current_perspective == mode:
		return
	current_perspective = mode
	var mode_name := &"side_scroller" if mode == PerspectiveMode.SIDE_SCROLLER else &"top_down"
	EventBus.perspective_changed.emit(mode_name)
