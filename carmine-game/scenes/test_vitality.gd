extends Node2D

func _ready() -> void:
	RunManager.start_new_run()
	EventBus.vitality_changed.connect(func(cur: float, max_v: float):
		$ProgressBar.max_value = max_v
		$ProgressBar.value = cur
	) 
