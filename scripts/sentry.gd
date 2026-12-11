class_name Sentry
extends CharacterBody3D
## Hovering security drone. Patrols between two points and shoots at any player
## it can see. Takes three blaster hits. Touching it is deadly.

const MAX_HP := 3
const SHOT_SPEED := 16.0
const RANGE := 26.0

var idx := -1
var level: Level
var point_a := Vector3.ZERO
var point_b := Vector3.ZERO
var hp := MAX_HP
var dead := false

var _host := true
var _going_b := true
var _shoot_cd := 2.0
var _flash := 0.0
var _t := 0.0
var _dead_t := 0.0
var _net_pos := Vector3.ZERO
var _net_quat := Quaternion.IDENTITY
var _model: Node3D
var _shell_mat: StandardMaterial3D
var _eye_light: OmniLight3D


func _ready() -> void:
	add_to_group("enemy")
	add_to_group("sentry")
	_host = multiplayer.is_server()
	motion_mode = CharacterBody3D.MOTION_MODE_FLOATING
	collision_layer = 4
	collision_mask = 1 if _host else 0
	var cs := CollisionShape3D.new()
	var s := SphereShape3D.new()
	s.radius = 0.65
	cs.shape = s
	add_child(cs)
	_t = idx * 1.7
	_shoot_cd = 1.5 + (idx % 3) * 0.4
	_net_pos = global_position
	_build_model()


func alive() -> bool:
	return not dead


func aim_point() -> Vector3:
	return global_position


func _physics_process(delta: float) -> void:
	_t += delta
	_flash = maxf(_flash - delta, 0.0)
	_shell_mat.emission_energy_multiplier = _flash * 12.0
	if dead:
		_dead_process(delta)
		return
	if _host:
		_host_process(delta)
	else:
		if global_position.distance_to(_net_pos) > 6.0:
			global_position = _net_pos
		else:
			global_position = global_position.lerp(_net_pos, 1.0 - exp(-14.0 * delta))
		_model.quaternion = _model.quaternion.slerp(_net_quat, 1.0 - exp(-14.0 * delta))


func _host_process(delta: float) -> void:
	var goal := point_b if _going_b else point_a
	var to := goal - global_position
	to.y = 0.0 if absf(to.y) < 0.8 else to.y
	if to.length() < 0.6:
		_going_b = not _going_b
	var v := Vector3.ZERO
	if to.length() > 0.01:
		v = to.normalized() * 3.0
	v.y += cos(_t * 2.0) * 0.6
	velocity = v
	move_and_slide()

	var target := _find_target()
	if target:
		var aim := target.global_position + Vector3(0, 0.9, 0)
		if aim.distance_to(global_position) > 0.1:
			_model.look_at(aim, Vector3.UP)
		_shoot_cd -= delta
		if _shoot_cd <= 0.0:
			_shoot_cd = 1.7
			_shoot(target, aim)
	else:
		_shoot_cd = maxf(_shoot_cd, 0.8)
		if Vector2(v.x, v.z).length() > 0.1:
			var yaw := atan2(-v.x, -v.z)
			_model.rotation = Vector3(lerpf(_model.rotation.x, 0.0, 0.1), lerp_angle(_model.rotation.y, yaw, 0.1), 0.0)


func _find_target() -> Player:
	var best: Player = null
	var best_d := RANGE
	for p in get_tree().get_nodes_in_group("player"):
		if p.dead or not p.visible:
			continue
		var aim: Vector3 = p.global_position + Vector3(0, 0.9, 0)
		var d := aim.distance_to(global_position)
		if d < best_d and _can_see(aim):
			best_d = d
			best = p
	return best


func _can_see(p: Vector3) -> bool:
	var q := PhysicsRayQueryParameters3D.create(global_position, p, 1)
	return get_world_3d().direct_space_state.intersect_ray(q).is_empty()


func _shoot(target: Player, aim: Vector3) -> void:
	var dist := global_position.distance_to(aim)
	var lead := aim + target.velocity * (dist / SHOT_SPEED) * 0.5
	var dir := (lead - global_position).normalized()
	level.spawn_shot(global_position + dir * 0.8, dir * SHOT_SPEED, false, true)


## Host only: hit by a blaster bolt.
func apply_hit() -> void:
	if dead:
		return
	hp -= 1
	_on_hp_changed()
	if hp <= 0:
		GameState.add_score(1000)


func _on_hp_changed() -> void:
	_flash = 0.2
	Sfx.play("clank", _volume())
	Kit.burst(get_parent(), global_position, Color(1, 0.8, 0.3), 10, 5.0)
	if hp <= 0 and not dead:
		dead = true
		collision_layer = 0
		_eye_light.visible = false
		velocity = Vector3(0, 2.5, 0)
		Sfx.play("explode", _volume())
		Kit.burst(get_parent(), global_position, Color(1, 0.5, 0.1), 40, 9.0, 0.1, 0.9)
		Kit.float_text(get_parent(), global_position + Vector3(0, 1.0, 0), "+1000", Color(1, 0.9, 0.4), 72)


func _dead_process(delta: float) -> void:
	_dead_t += delta
	velocity.y -= 18.0 * delta
	global_position += velocity * delta
	_model.rotate_z(6.0 * delta)
	if _dead_t > 2.2:
		Kit.burst(get_parent(), global_position, Color(1, 0.5, 0.1), 20, 6.0)
		queue_free()


func _volume() -> float:
	var cam := get_viewport().get_camera_3d()
	if cam == null:
		return 0.0
	return clampf(-global_position.distance_to(cam.global_position) * 0.4, -24.0, 0.0)


func net_state() -> Array:
	return [global_position, _model.quaternion, hp]


func apply_net_state(s) -> void:
	if s == null:
		if not dead:
			hp = 0
			_on_hp_changed()
		return
	_net_pos = s[0]
	_net_quat = s[1]
	if s[2] < hp:
		hp = s[2]
		_on_hp_changed()


func _build_model() -> void:
	_model = Kit.pivot(self)
	_shell_mat = StandardMaterial3D.new()
	_shell_mat.albedo_color = Color(0.32, 0.34, 0.4)
	_shell_mat.metallic = 0.85
	_shell_mat.roughness = 0.3
	_shell_mat.emission_enabled = true
	_shell_mat.emission = Color(1, 1, 1)
	_shell_mat.emission_energy_multiplier = 0.0
	var dark := Kit.col(Color(0.12, 0.12, 0.15), 0.4, 0.6)
	var metal := Kit.col(Color(0.7, 0.72, 0.78), 0.25, 0.9)
	Kit.mi(_model, Kit.sphere(0.6), _shell_mat)
	Kit.mi(_model, Kit.torus(0.56, 0.7), Kit.col(Color(0.95, 0.7, 0.1), 0.4, 0.5))
	Kit.mi(_model, Kit.torus(0.14, 0.26), dark, Vector3(0, 0.05, -0.55), Vector3(PI / 2, 0, 0))
	Kit.mi(_model, Kit.sphere(0.17), Kit.glow(Color(1, 0.15, 0.1), 5.0), Vector3(0, 0.05, -0.52))
	for side in [-1.0, 1.0]:
		Kit.mi(_model, Kit.box(Vector3(0.08, 0.55, 0.7)), dark, Vector3(side * 0.72, 0, 0.1), Vector3(0, 0, side * 0.35))
	Kit.mi(_model, Kit.cyl(0.02, 0.02, 0.4), metal, Vector3(0, 0.75, 0.1))
	Kit.mi(_model, Kit.sphere(0.05), Kit.glow(Color(1, 0.2, 0.2), 4.0), Vector3(0, 0.97, 0.1))
	_eye_light = Kit.light(_model, Color(1, 0.2, 0.1), 4.0, 1.5, Vector3(0, 0, -0.9))
	Kit.mi(self, Kit.cyl(0.18, 0.26, 0.22), dark, Vector3(0, -0.65, 0))
	var flame := Kit.mi(self, Kit.cyl(0.18, 0.0, 0.55), Kit.glow(Color(1, 0.55, 0.1), 4.0), Vector3(0, -1.0, 0))
	flame.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
