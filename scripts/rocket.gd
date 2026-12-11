class_name Rocket
extends Node3D
## The team's ship, the STAR HOPPER. Bring all four parts back and step aboard.

var level: Level
var launched := false

var _flame: Node3D
var _exhaust: CPUParticles3D
var _msg_cd := 0.0


func _ready() -> void:
	var hull := Kit.col(Color(0.86, 0.87, 0.9), 0.35, 0.6)
	var red := Kit.col(Color(0.85, 0.18, 0.12), 0.45, 0.2)
	var teal := Kit.col(Color(0.1, 0.65, 0.65), 0.4, 0.3)
	var dark := Kit.col(Color(0.2, 0.2, 0.24), 0.5, 0.7)
	Kit.mi(self, Kit.cyl(1.3, 1.45, 6.5, 28), hull, Vector3(0, 5.0, 0))
	Kit.mi(self, Kit.cyl(0.0, 1.3, 2.8, 28), red, Vector3(0, 9.65, 0))
	Kit.mi(self, Kit.cyl(1.47, 1.47, 0.35, 28), red, Vector3(0, 3.0, 0))
	Kit.mi(self, Kit.cyl(1.36, 1.36, 0.25, 28), teal, Vector3(0, 7.4, 0))
	for y in [6.6, 5.4]:
		Kit.mi(self, Kit.sphere(0.32), Kit.glow(Color(0.4, 0.9, 1.0), 1.5), Vector3(0, y, -1.28))
		Kit.mi(self, Kit.torus(0.3, 0.4), dark, Vector3(0, y, -1.3), Vector3(PI / 2, 0, 0))
	Kit.mi(self, Kit.box(Vector3(1.0, 1.7, 0.12)), dark, Vector3(0, 2.6, -1.4))
	Kit.mi(self, Kit.box(Vector3(1.1, 0.12, 3.0)), Kit.col(Color(0.6, 0.6, 0.65), 0.4, 0.8), Vector3(0, 1.0, -2.7), Vector3(-0.62, 0, 0))
	for i in 4:
		var p := Kit.pivot(self, Vector3.ZERO, Vector3(0, i * TAU / 4.0 + PI / 4.0, 0))
		Kit.mi(p, Kit.box(Vector3(0.15, 2.6, 1.5)), red, Vector3(0, 2.7, 1.9), Vector3(0.2, 0, 0))
		Kit.mi(p, Kit.cyl(0.08, 0.12, 2.3), dark, Vector3(0, 1.0, 1.55), Vector3(0.45, 0, 0))
		Kit.mi(p, Kit.cyl(0.3, 0.3, 0.08), dark, Vector3(0, 0.04, 2.05))
	Kit.mi(self, Kit.cyl(0.7, 1.1, 1.0), dark, Vector3(0, 1.25, 0))
	var name_tag := Label3D.new()
	name_tag.text = "STAR HOPPER"
	name_tag.font_size = 72
	name_tag.outline_size = 8
	name_tag.modulate = Color(0.75, 0.12, 0.1)
	name_tag.outline_modulate = Color(1, 1, 1)
	name_tag.pixel_size = 0.007
	name_tag.position = Vector3(0, 4.3, -1.47)
	name_tag.rotation.y = PI
	add_child(name_tag)

	_flame = Kit.pivot(self)
	var f := Kit.mi(_flame, Kit.cyl(0.9, 0.0, 3.5), Kit.glow(Color(1, 0.6, 0.15), 6.0), Vector3(0, -1.0, 0))
	f.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	Kit.light(_flame, Color(1, 0.6, 0.2), 20.0, 4.0, Vector3(0, -1.5, 0))
	_flame.visible = false
	_exhaust = CPUParticles3D.new()
	_exhaust.mesh = Kit.sphere(0.35, -1.0, 8)
	_exhaust.material_override = Kit.col(Color(0.8, 0.75, 0.7), 1.0)
	_exhaust.amount = 80
	_exhaust.lifetime = 2.0
	_exhaust.direction = Vector3.DOWN
	_exhaust.spread = 25.0
	_exhaust.initial_velocity_min = 6.0
	_exhaust.initial_velocity_max = 10.0
	_exhaust.gravity = Vector3(0, 1.0, 0)
	_exhaust.scale_amount_min = 1.0
	_exhaust.scale_amount_max = 3.0
	_exhaust.local_coords = false
	_exhaust.position = Vector3(0, 0.5, 0)
	_exhaust.emitting = false
	add_child(_exhaust)

	var body := StaticBody3D.new()
	body.collision_layer = 1
	var cs := CollisionShape3D.new()
	var shape := CylinderShape3D.new()
	shape.radius = 1.5
	shape.height = 9.0
	cs.shape = shape
	cs.position.y = 5.5
	body.add_child(cs)
	add_child(body)

	var trig := Area3D.new()
	trig.collision_layer = 8
	trig.collision_mask = 2
	var tcs := CollisionShape3D.new()
	var tb := BoxShape3D.new()
	tb.size = Vector3(7, 3, 7)
	tcs.shape = tb
	tcs.position = Vector3(0, 1.5, -1.0)
	trig.add_child(tcs)
	add_child(trig)
	trig.body_entered.connect(_on_body)


func _process(delta: float) -> void:
	_msg_cd -= delta
	if launched:
		_flame.scale = Vector3.ONE * randf_range(0.85, 1.15)


func _on_body(b: Node3D) -> void:
	if launched or not (b is Player) or not b.is_local or b.dead:
		return
	if GameState.parts >= 4:
		level.request("board")
	elif _msg_cd <= 0.0:
		_msg_cd = 3.0
		Sfx.play("denied")
		var missing := GameState.missing_parts()
		GameState.say("The STAR HOPPER still needs %d part%s: %s" % [missing.size(), "" if missing.size() == 1 else "s", ", ".join(missing)])


func launch() -> void:
	launched = true
	_flame.visible = true
	_exhaust.emitting = true
	Sfx.play("launch")
	var tw := create_tween()
	tw.tween_interval(1.2)
	tw.tween_property(self, "position:y", position.y + 160.0, 5.5).set_trans(Tween.TRANS_QUAD).set_ease(Tween.EASE_IN)
