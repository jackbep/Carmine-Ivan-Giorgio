class_name VitalityComponent
extends Node

@export var stat_sheet: StatSheet
@export var is_player: bool = true

var current_vitality: float = 100.0
var is_decay_paused: bool = false
var is_invulnerable: bool = false
var no_hit_timer: float = 0.0

# Soglia secondi senza subire danni per attivare il bonus "Flusso Intatto" (-25% decadimento)
const NO_HIT_THRESHOLD: float = 6.0

func _ready() -> void:
	if is_player:
		current_vitality = RunManager.current_vitality
		EventBus.enemy_killed.connect(_on_enemy_killed)
		EventBus.perfect_dodge_performed.connect(_on_perfect_dodge)
		EventBus.room_cleared.connect(_on_room_cleared)
		_emit_sync()

func _process(delta: float) -> void:
	if not is_player or is_decay_paused or current_vitality <= 0.0:
		return

	no_hit_timer += delta
	var decay_rate: float = stat_sheet.get_stat(StatModifier.StatType.VITALITY_DECAY_RATE)
	
	# Bonus No-Hit: se non prendi colpi da almeno 6 secondi, la vita scende 25% più lentamente
	if no_hit_timer >= NO_HIT_THRESHOLD:
		decay_rate *= 0.75

	modify_vitality(-decay_rate * delta)

func modify_vitality(amount: float) -> void:
	var max_vit: float = stat_sheet.get_stat(StatModifier.StatType.MAX_VITALITY)
	current_vitality = clampf(current_vitality + amount, 0.0, max_vit)
	
	if is_player:
		RunManager.current_vitality = current_vitality
		RunManager.max_vitality = max_vit
		_emit_sync()

	if current_vitality <= 0.0:
		if is_player:
			EventBus.vitality_depleted.emit()

func take_damage(amount: float, source: Node2D = null) -> void:
	if is_invulnerable or current_vitality <= 0.0:
		return
	
	no_hit_timer = 0.0 # Azzera la streak No-Hit
	modify_vitality(-amount)
	if is_player:
		EventBus.player_damaged.emit(amount, source)

# --- TRIGGER DI RICARICA AUTOMATICI ---

func _on_enemy_killed(_enemy: Node2D, _pos: Vector2, _overkill: float) -> void:
	var gain: float = stat_sheet.get_stat(StatModifier.StatType.VITALITY_GAIN_KILL)
	modify_vitality(gain)

func _on_perfect_dodge(_pos: Vector2) -> void:
	var gain: float = stat_sheet.get_stat(StatModifier.StatType.VITALITY_GAIN_DODGE)
	modify_vitality(gain)

func _on_room_cleared() -> void:
	is_decay_paused = true # Blocca il timer a stanza pulita mentre scegli la porta
	modify_vitality(15.0)   # Ricarica bonus di completamento stanza

func _emit_sync() -> void:
	var max_vit: float = stat_sheet.get_stat(StatModifier.StatType.MAX_VITALITY)
	EventBus.vitality_changed.emit(current_vitality, max_vit)
