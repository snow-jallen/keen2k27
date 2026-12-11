class_name Glorb
extends CharacterBody3D
## Hopping jelly alien. Harmless but pushy: it shoves players around and can be
## stunned with a stomp or knocked out with the blaster. The host runs its AI;
## clients mirror the host's state.

const ROAM := 0
const STUNNED := 1
const DEAD := 2
const GRAVITY := 24.0

var idx := -1
var level: Level
var state := ROAM

var _host := true
var _home := Vector3.ZERO
var _hop_t := 0.0
var _stun_t := 0.0
var _dead_t := 0.0
var _squash := 0.0
var _face_yaw := 0.0
var _net_pos := Vector3.ZERO
var _prev_y := 0.0
var _airborne := false
var _clock := 0.0
var _rng := RandomNumberGenerator.new()
var _model: Node3D
var _stars: Node3D
var _body_mat: StandardMaterial3D


func _ready() -> void:
	add_to_group("enemy")
	add_to_group("glorb")
	_host = multiplayer.is_server()
	collision_layer = 4
	collision_mask = (1 | 4) if _host else 0
	var cs := CollisionShape3D.new()
	var s := SphereShape3D.new()
	s.radius = 0.5
	cs.shape = s
	cs.position.y = 0.5
	add_child(cs)
	_home = global_position
	_net_pos = global_position
	_prev_y = global_position.y
	_rng.randomize()
	_hop_t = _rng.randf_range(0.3, 2.0)
	_face_yaw = _rng.randf() * TAU
	_clock = _rng.randf() * 10.0
	_build_model()


func alive() -> bool:
	return state != DEAD


func aim_point() -> Vector3:
	return global_position + Vector3(0, 0.5, 0)


func _physics_process(delta: float) -> void:
	_clock += delta
	if _host:
		_host_process(delta)
	else:
		_puppet_process(delta)
	if state == DEAD:
		_dead_t += delta
		if _dead_t > 5.0:
			queue_free()
	_animate(delta)


func _host_process(delta: float) -> void:
	var on_floor := is_on_floor()
	velocity.y -= GRAVITY * delta
	match state:
		ROAM:
			_hop_t -= delta
			if on_floor:
				velocity.x = move_toward(velocity.x, 0.0, 20.0 * delta)
				velocity.z = move_toward(velocity.z, 0.0, 20.0 * delta)
				if _hop_t <= 0.0:
					_hop()
		STUNNED:
			velocity.x = 0.0
			velocity.z = 0.0
			_stun_t -= delta
			if _stun_t <= 0.0:
				_set_state(ROAM)
		DEAD:
			velocity.x = 0.0
			velocity.z = 0.0
	move_and_slide()
	_airborne = not is_on_floor()
	if global_position.y < -20.0:
		queue_free()


func _hop() -> void:
	var dir := Vector3.ZERO
	var to_home := _home - global_position
	to_home.y = 0.0
	var target := _nearest_player()
	if to_home.length() > 7.0:
		dir = to_home.normalized()
		_hop_t = 1.0
	elif target and target.global_position.distance_to(global_position) < 12.0:
		dir = target.global_position - global_position
		dir.y = 0.0
		_hop_t = _rng.randf_range(0.5, 1.1)
	else:
		var a := _rng.randf() * TAU
		dir = Vector3(sin(a), 0.0, cos(a))
		_hop_t = _rng.randf_range(1.0, 2.5)
	if dir.length() < 0.01:
		dir = Vector3.FORWARD
	dir = dir.normalized()
	velocity = dir * 3.5 + Vector3.UP * 6.5
	_face_yaw = atan2(-dir.x, -dir.z)
	_squash = 1.0


func _nearest_player() -> Node3D:
	var best: Node3D = null
	var best_d := INF
	for p in get_tree().get_nodes_in_group("player"):
		if p.dead or not p.visible:
			continue
		var d: float = p.global_position.distance_to(global_position)
		if d < best_d:
			best_d = d
			best = p
	return best


func _puppet_process(delta: float) -> void:
	if global_position.distance_to(_net_pos) > 6.0:
		global_position = _net_pos
	else:
		global_position = global_position.lerp(_net_pos, 1.0 - exp(-14.0 * delta))
	var vy := (global_position.y - _prev_y) / maxf(delta, 0.001)
	if _airborne and absf(vy) < 0.3:
		_squash = 1.0
	_airborne = absf(vy) > 0.6
	_prev_y = global_position.y


## Host only: a player landed on us.
func stomp() -> void:
	if state == DEAD:
		return
	_set_state(STUNNED)


## Local feedback for the stomping player.
func stomp_feedback() -> void:
	_squash = 1.0
	Sfx.play("stun")


## Host only: hit by a blaster bolt.
func apply_hit() -> void:
	if state == DEAD:
		return
	_set_state(DEAD)
	GameState.add_score(100)


func _set_state(s: int) -> void:
	var old := state
	state = s
	_stars.visible = s == STUNNED
	match s:
		STUNNED:
			_stun_t = 3.0
		DEAD:
			if old != DEAD:
				collision_layer = 0
				_dead_t = 0.0
				_body_mat.albedo_color = Color(0.4, 0.3, 0.45)
				Sfx.play("zap")
				Kit.burst(get_parent(), aim_point(), Color(0.9, 0.4, 1.0), 18, 5.0)
				Kit.float_text(get_parent(), global_position + Vector3(0, 1.4, 0), "+100", Color(1, 0.9, 0.4))


func net_state() -> Array:
	return [global_position, _face_yaw, state]


func apply_net_state(s) -> void:
	if s == null:
		if state != DEAD:
			_set_state(DEAD)
		return
	_net_pos = s[0]
	_face_yaw = s[1]
	if s[2] != state:
		_set_state(s[2])


func _animate(delta: float) -> void:
	_squash = move_toward(_squash, 0.0, delta * 4.0)
	var target := Vector3.ONE
	if state == DEAD:
		target = Vector3(1.35, 0.3, 1.35)
		if _dead_t > 4.0:
			target *= maxf(0.01, 5.0 - _dead_t)
	elif _airborne:
		target = Vector3(0.88, 1.18, 0.88)
	else:
		var w := sin(_clock * 6.0) * 0.04
		target = Vector3(1.0 + w, 1.0 - w, 1.0 + w)
	target += Vector3(_squash * 0.3, -_squash * 0.3, _squash * 0.3)
	_model.scale = _model.scale.lerp(target, 1.0 - exp(-16.0 * delta))
	_model.rotation.y = lerp_angle(_model.rotation.y, _face_yaw, 1.0 - exp(-10.0 * delta))
	if _stars.visible:
		_stars.rotation.y += delta * 5.0


func _build_model() -> void:
	_model = Kit.pivot(self)
	_body_mat = StandardMaterial3D.new()
	_body_mat.albedo_color = Color(0.72, 0.28, 0.9)
	_body_mat.roughness = 0.25
	_body_mat.clearcoat_enabled = true
	_body_mat.rim_enabled = true
	_body_mat.rim = 0.5
	var white := Kit.col(Color(0.97, 0.97, 0.97), 0.3)
	var black := Kit.col(Color(0.03, 0.03, 0.05), 0.2)
	Kit.mi(_model, Kit.sphere(0.55, 0.95), _body_mat, Vector3(0, 0.48, 0))
	Kit.mi(_model, Kit.sphere(0.38, 0.6), Kit.col(Color(0.95, 0.62, 0.95), 0.4), Vector3(0, 0.4, -0.22))
	Kit.mi(_model, Kit.sphere(0.13, 0.08), Kit.col(Color(0.15, 0.02, 0.1)), Vector3(0, 0.52, -0.5), Vector3(0.3, 0, 0))
	for side in [-1.0, 1.0]:
		Kit.mi(_model, Kit.cyl(0.035, 0.045, 0.5), _body_mat, Vector3(side * 0.2, 1.05, -0.05), Vector3(0, 0, -side * 0.35))
		Kit.mi(_model, Kit.sphere(0.14), white, Vector3(side * 0.3, 1.36, -0.05))
		Kit.mi(_model, Kit.sphere(0.065), black, Vector3(side * 0.3, 1.37, -0.17))
		Kit.mi(_model, Kit.sphere(0.16, 0.14), Kit.col(Color(0.45, 0.15, 0.6)), Vector3(side * 0.25, 0.05, -0.12))
	_stars = Kit.pivot(_model, Vector3(0, 1.7, 0))
	for i in 3:
		var a := i * TAU / 3.0
		Kit.mi(_stars, Kit.sphere(0.07), Kit.glow(Color(1, 0.9, 0.2), 3.0), Vector3(cos(a) * 0.35, 0, sin(a) * 0.35))
	_stars.visible = false
