class_name Door
extends StaticBody3D
## Keycard force-field door. Opens for everyone once any player brings the
## matching team keycard to it.

var key_color := "red"
var idx := -1
var level: Level
var opened := false

var _panel: MeshInstance3D
var _shape: CollisionShape3D
var _mat: StandardMaterial3D
var _msg_cd := 0.0
var _t := 0.0


func _ready() -> void:
	collision_layer = 1
	collision_mask = 0
	var c: Color = Pickup.KEY_COLORS[key_color]
	_shape = CollisionShape3D.new()
	var b := BoxShape3D.new()
	b.size = Vector3(6, 5.5, 1)
	_shape.shape = b
	add_child(_shape)
	_mat = StandardMaterial3D.new()
	_mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	_mat.albedo_color = Color(c, 0.5)
	_mat.emission_enabled = true
	_mat.emission = c
	_mat.emission_energy_multiplier = 2.0
	_mat.cull_mode = BaseMaterial3D.CULL_DISABLED
	_panel = Kit.mi(self, Kit.box(Vector3(6, 5.5, 0.3)), _mat)
	_panel.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var metal := Kit.col(Color(0.35, 0.37, 0.42), 0.35, 0.85)
	var trim := Kit.col(Color(0.95, 0.7, 0.1), 0.4, 0.5)
	for side in [-1.0, 1.0]:
		Kit.mi(self, Kit.box(Vector3(0.5, 5.6, 1.4)), metal, Vector3(side * 3.2, 0, 0))
		Kit.mi(self, Kit.box(Vector3(0.52, 0.3, 1.42)), trim, Vector3(side * 3.2, 1.5, 0))
		Kit.mi(self, Kit.box(Vector3(0.52, 0.3, 1.42)), trim, Vector3(side * 3.2, -1.5, 0))
	Kit.mi(self, Kit.box(Vector3(6.9, 0.5, 1.4)), metal, Vector3(0, 2.95, 0))
	Kit.light(self, c, 7.0, 1.5, Vector3(0, 0, 1.5))
	Kit.light(self, c, 7.0, 1.5, Vector3(0, 0, -1.5))
	var trig := Area3D.new()
	trig.collision_layer = 8
	trig.collision_mask = 2
	var tcs := CollisionShape3D.new()
	var tb := BoxShape3D.new()
	tb.size = Vector3(8, 6, 6)
	tcs.shape = tb
	trig.add_child(tcs)
	add_child(trig)
	trig.body_entered.connect(_on_body)


func _process(delta: float) -> void:
	_msg_cd -= delta
	_t += delta
	if not opened:
		_mat.emission_energy_multiplier = 1.6 + sin(_t * 3.0) * 0.5


func _on_body(b: Node3D) -> void:
	if opened or not (b is Player) or not b.is_local:
		return
	if GameState.keys.has(key_color):
		level.request("door", idx)
	elif _msg_cd <= 0.0:
		_msg_cd = 2.0
		Sfx.play("denied")
		GameState.say("This door needs the %s keycard." % key_color.to_upper())


func open(silent := false) -> void:
	if opened:
		return
	opened = true
	_shape.set_deferred("disabled", true)
	if silent:
		_panel.visible = false
		return
	Sfx.play("door")
	GameState.say("%s door opened!" % key_color.to_upper())
	var tw := create_tween().set_parallel(true)
	tw.tween_property(_panel, "scale:y", 0.02, 0.8)
	tw.tween_property(_panel, "position:y", -2.7, 0.8)
	tw.chain().tween_callback(func() -> void: _panel.visible = false)
