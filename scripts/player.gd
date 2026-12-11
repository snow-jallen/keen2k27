class_name Player
extends CharacterBody3D
## The hero. The local player runs physics and input; remote players are puppets
## driven by state packets from their owner.

signal died

const WALK_SPEED := 7.5
const POGO_SPEED := 8.5
const GROUND_ACCEL := 45.0
const AIR_ACCEL := 16.0
const GRAVITY := 24.0
const JUMP_VEL := 10.0
const POGO_VEL := 12.0
const SUPER_POGO_VEL := 18.0
const SHOT_SPEED := 30.0
const SUIT_COLORS := [Color(1.0, 0.48, 0.1), Color(0.2, 0.55, 1.0), Color(0.25, 0.85, 0.35), Color(0.95, 0.35, 0.75)]

var peer_id := 1
var is_local := true
var color_index := 0
var level: Level

var pogo := false
var dead := false
var boarded := false
var controls_enabled := true
var invuln := 0.0
var rig: CameraRig

var _coyote := 0.0
var _jump_buffer := 0.0
var _fire_cd := 0.0
var _ctrl_lock := 0.0
var _aim_t := 0.0
var _bump_cd := 0.0
var _walk_phase := 0.0
var _squash := 0.0
var _death_t := 0.0
var _death_vel := Vector3.ZERO
var _death_reported := false
var _net_t := 0.0
var _on_floor := true

# Puppet state received from the network.
var _net_pos := Vector3.ZERO
var _net_yaw := 0.0
var _net_hspeed := 0.0
var _net_aim := false

var _model: Node3D
var _body: Node3D
var _leg_l: Node3D
var _leg_r: Node3D
var _arm_l: Node3D
var _arm_r: Node3D
var _pogo_stick: Node3D
var _spring: Node3D


func _ready() -> void:
	add_to_group("player")
	collision_layer = 2
	collision_mask = (1 | 4) if is_local else 0
	floor_snap_length = 0.35
	floor_max_angle = deg_to_rad(50)
	var cs := CollisionShape3D.new()
	var capsule := CapsuleShape3D.new()
	capsule.radius = 0.4
	capsule.height = 1.6
	cs.shape = capsule
	cs.position.y = 0.8
	add_child(cs)
	_build_model()
	_net_pos = global_position
	if is_local:
		rig = CameraRig.new()
		rig.target = self
		add_child(rig)
	else:
		var tag := Label3D.new()
		tag.text = "P%d" % (color_index + 1)
		tag.billboard = BaseMaterial3D.BILLBOARD_ENABLED
		tag.font_size = 48
		tag.outline_size = 12
		tag.modulate = SUIT_COLORS[color_index % SUIT_COLORS.size()].lightened(0.3)
		tag.pixel_size = 0.01
		tag.position = Vector3(0, 2.35, 0)
		tag.no_depth_test = true
		add_child(tag)


func _physics_process(delta: float) -> void:
	if not is_local:
		_puppet_process(delta)
		return
	_net_t -= delta
	if _net_t <= 0.0 and Net.is_online() and level:
		_net_t = 1.0 / 30.0
		level.send_player_state(_net_state())
	if boarded:
		return
	if dead:
		_death_process(delta)
		return
	invuln = maxf(invuln - delta, 0.0)
	_fire_cd -= delta
	_ctrl_lock -= delta
	_aim_t -= delta
	_bump_cd -= delta

	var input := Vector2.ZERO
	if controls_enabled:
		input = Input.get_vector("move_left", "move_right", "move_forward", "move_back")
		if Input.is_action_just_pressed("pogo"):
			pogo = not pogo
			Sfx.play("toggle")
		if Input.is_action_just_pressed("fire"):
			fire()
	var yb := rig.yaw_basis()
	var dir := yb.x * input.x + yb.z * input.y
	dir.y = 0.0
	if dir.length() > 1.0:
		dir = dir.normalized()

	var on_floor := is_on_floor()
	var hv := Vector3(velocity.x, 0.0, velocity.z)
	if _ctrl_lock <= 0.0:
		var speed := POGO_SPEED if pogo else WALK_SPEED
		var accel := GROUND_ACCEL if (on_floor and not pogo) else AIR_ACCEL
		hv = hv.move_toward(dir * speed, accel * delta)

	if on_floor:
		_coyote = 0.12
	else:
		_coyote -= delta
	if controls_enabled and Input.is_action_just_pressed("jump"):
		_jump_buffer = 0.15
	else:
		_jump_buffer -= delta

	var vy := velocity.y
	if pogo:
		if on_floor and vy <= 0.5:
			var super_bounce := controls_enabled and Input.is_action_pressed("jump")
			vy = SUPER_POGO_VEL if super_bounce else POGO_VEL
			_squash = 1.0
			Sfx.play("superpogo" if super_bounce else "pogo", -2.0)
	else:
		if _jump_buffer > 0.0 and _coyote > 0.0:
			vy = JUMP_VEL
			_jump_buffer = 0.0
			_coyote = 0.0
			Sfx.play("jump")
		elif vy > 0.0 and _ctrl_lock <= 0.0 and not Input.is_action_pressed("jump"):
			vy -= GRAVITY * 1.2 * delta  # release early for a short hop
	vy -= GRAVITY * delta

	velocity = Vector3(hv.x, vy, hv.z)
	move_and_slide()
	_on_floor = is_on_floor()
	_check_contacts()
	if global_position.y < -12.0:
		die(true, "fell")
	if _aim_t <= 0.0 and dir.length() > 0.1:
		_model.rotation.y = lerp_angle(_model.rotation.y, atan2(-dir.x, -dir.z), 1.0 - exp(-14.0 * delta))
	_animate(delta, Vector2(velocity.x, velocity.z).length(), _on_floor, _aim_t > 0.0)
	_model.visible = invuln <= 0.0 or fmod(invuln, 0.2) < 0.12


func _check_contacts() -> void:
	for i in get_slide_collision_count():
		var c := get_slide_collision(i)
		var other = c.get_collider()
		if other == null:
			continue
		if other.is_in_group("glorb") and other.alive() and c.get_normal().y > 0.5:
			level.request("stomp", other.idx)
			other.stomp_feedback()
			velocity.y = POGO_VEL if pogo else 8.0
	var chest := global_position + Vector3(0, 0.9, 0)
	for s in get_tree().get_nodes_in_group("sentry"):
		if s.alive() and s.global_position.distance_to(chest) < 1.25:
			die(false, "sentry contact")
			return
	if _bump_cd > 0.0:
		return
	for g in get_tree().get_nodes_in_group("glorb"):
		if g.state != Glorb.ROAM:
			continue
		var d: Vector3 = global_position - g.global_position
		if d.y < 0.75 and d.y > -1.0 and Vector2(d.x, d.z).length() < 1.15:
			var push := Vector3(d.x, 0, d.z).normalized() * 9.0 + Vector3.UP * 4.5
			knockback(push)
			_bump_cd = 0.6
			Sfx.play("boing")
			return


func fire() -> void:
	if _fire_cd > 0.0 or dead:
		return
	_fire_cd = 0.22
	if not GameState.use_ammo():
		Sfx.play("empty")
		GameState.say("Blaster empty! Grab a blaster charge pack.")
		return
	var aim := _aim_direction()
	_model.rotation.y = atan2(-aim.x, -aim.z)
	_aim_t = 0.4
	var origin := global_position + Vector3(0, 1.05 + (0.45 if pogo else 0.0), 0) + Vector3(aim.x, 0, aim.z).normalized() * 0.6
	level.spawn_shot(origin, aim * SHOT_SPEED, true, true)
	Sfx.play("shoot")


func facing() -> Vector3:
	var y := _model.rotation.y
	return Vector3(-sin(y), 0.0, -cos(y))


func face_towards(p: Vector3) -> void:
	var d := p - global_position
	_model.rotation.y = atan2(-d.x, -d.z)


func _aim_direction() -> Vector3:
	var fwd := facing()
	var origin := global_position + Vector3(0, 1.1, 0)
	var best = null
	var best_score := cos(deg_to_rad(30.0))
	for e in get_tree().get_nodes_in_group("enemy"):
		if not e.alive():
			continue
		var to: Vector3 = e.aim_point() - origin
		var d := to.length()
		if d > 32.0 or d < 0.1:
			continue
		var s := Vector3(to.x, 0, to.z).normalized().dot(fwd)
		if s > best_score:
			best_score = s
			best = e
	if best != null:
		return (best.aim_point() - origin).normalized()
	return fwd


func knockback(v: Vector3) -> void:
	if dead or boarded:
		return
	velocity = v
	_ctrl_lock = 0.35


func hit_by_shot(_shot) -> void:
	if is_local:
		die(false, "shot")


func die(force := false, reason := "hit") -> void:
	if not is_local or dead or boarded or (invuln > 0.0 and not force):
		return
	print("Player %d died (%s) at %s" % [peer_id, reason, global_position.snapped(Vector3.ONE * 0.1)])
	dead = true
	pogo = false
	_death_t = 0.0
	_death_reported = false
	_death_vel = Vector3(randf_range(-2, 2), 9.0, randf_range(-2, 2))
	velocity = Vector3.ZERO
	collision_layer = 0
	Sfx.play("death")


func _death_process(delta: float) -> void:
	_death_t += delta
	_animate_death(delta)
	if _death_t > 1.6 and not _death_reported:
		_death_reported = true
		died.emit()


func _animate_death(delta: float) -> void:
	_model.visible = true
	_model.position += _death_vel * delta
	_death_vel.y -= 20.0 * delta
	_model.rotation.z += 9.0 * delta
	_model.rotation.x += 4.0 * delta


func respawn(pos: Vector3) -> void:
	global_position = pos
	velocity = Vector3.ZERO
	dead = false
	collision_layer = 2
	_reset_model_pose()
	invuln = 2.0
	if rig:
		rig.snap()


func board() -> void:
	boarded = true
	controls_enabled = false
	visible = false
	collision_layer = 0


func _reset_model_pose() -> void:
	_model.position = Vector3.ZERO
	_model.rotation = Vector3(0, _model.rotation.y, 0)
	_model.visible = true


# --- networking ----------------------------------------------------------------

func _net_state() -> Array:
	return [global_position, _model.rotation.y, pogo, dead, Vector2(velocity.x, velocity.z).length(), _on_floor, _aim_t > 0.0, boarded or not visible]


func apply_net_state(s: Array) -> void:
	_net_pos = s[0]
	_net_yaw = s[1]
	pogo = s[2]
	var was_dead := dead
	dead = s[3]
	_net_hspeed = s[4]
	_on_floor = s[5]
	_net_aim = s[6]
	visible = not s[7]
	if dead and not was_dead:
		_death_vel = Vector3(0, 9.0, 0)
	elif was_dead and not dead:
		_reset_model_pose()
		global_position = _net_pos


func _puppet_process(delta: float) -> void:
	if global_position.distance_to(_net_pos) > 8.0:
		global_position = _net_pos
	else:
		global_position = global_position.lerp(_net_pos, 1.0 - exp(-16.0 * delta))
	if dead:
		_animate_death(delta)
		return
	_model.rotation.y = lerp_angle(_model.rotation.y, _net_yaw, 1.0 - exp(-16.0 * delta))
	_animate(delta, _net_hspeed, _on_floor, _net_aim)


# --- visuals ---------------------------------------------------------------------

func _animate(delta: float, hspeed: float, on_floor: bool, aiming: bool) -> void:
	_squash = move_toward(_squash, 0.0, delta * 4.0)
	_pogo_stick.visible = pogo
	var k := 1.0 - exp(-14.0 * delta)
	var leg_l := 0.0
	var leg_r := 0.0
	var arm_l := 0.0
	var arm_r := 0.0
	var body_y := 0.0
	if pogo:
		body_y = 0.55 - _squash * 0.2
		_spring.scale.y = 1.0 - _squash * 0.5
		leg_l = -0.15
		leg_r = -0.15
		arm_l = 0.9
		arm_r = 0.9
	elif on_floor:
		var amt := clampf(hspeed / WALK_SPEED, 0.0, 1.0)
		_walk_phase += hspeed * delta * 1.7
		var swing := sin(_walk_phase) * amt * 0.8
		leg_l = swing
		leg_r = -swing
		arm_l = -swing * 0.7
		arm_r = swing * 0.7
		body_y = absf(cos(_walk_phase)) * 0.06 * amt
	else:
		leg_l = 0.6
		leg_r = -0.4
		arm_l = 2.4
		arm_r = 0.5
	if aiming:
		arm_r = 1.5
	_body.position.y = lerpf(_body.position.y, body_y, k)
	_leg_l.rotation.x = lerpf(_leg_l.rotation.x, leg_l, k)
	_leg_r.rotation.x = lerpf(_leg_r.rotation.x, leg_r, k)
	_arm_l.rotation.x = lerpf(_arm_l.rotation.x, arm_l, k)
	_arm_r.rotation.x = lerpf(_arm_r.rotation.x, arm_r, k)


func _build_model() -> void:
	_model = Node3D.new()
	add_child(_model)
	var root := Kit.pivot(_model)
	root.scale = Vector3.ONE * 0.85
	_body = Kit.pivot(root)
	var suit := Kit.col(SUIT_COLORS[color_index % SUIT_COLORS.size()], 0.55)
	var white := Kit.col(Color(0.95, 0.95, 0.92), 0.4)
	var dark := Kit.col(Color(0.2, 0.22, 0.27), 0.5, 0.3)
	var skin := Kit.col(Color(0.96, 0.76, 0.6), 0.7)
	var metal := Kit.col(Color(0.7, 0.72, 0.78), 0.25, 0.9)

	# Torso, chest plate, belt and jetpack.
	Kit.mi(_body, Kit.cap(0.3, 0.85), suit, Vector3(0, 1.02, 0))
	Kit.mi(_body, Kit.box(Vector3(0.38, 0.26, 0.08)), white, Vector3(0, 1.12, -0.26))
	Kit.mi(_body, Kit.sphere(0.06), Kit.glow(Color(0.2, 0.9, 1.0), 3.0), Vector3(0, 1.12, -0.31))
	Kit.mi(_body, Kit.cyl(0.31, 0.31, 0.1), dark, Vector3(0, 0.76, 0))
	Kit.mi(_body, Kit.box(Vector3(0.12, 0.1, 0.06)), Kit.col(Color(1, 0.85, 0.2), 0.3, 0.8), Vector3(0, 0.76, -0.3))
	Kit.mi(_body, Kit.box(Vector3(0.42, 0.48, 0.22)), metal, Vector3(0, 1.08, 0.3))
	for sx in [-0.12, 0.12]:
		Kit.mi(_body, Kit.cyl(0.06, 0.08, 0.16), dark, Vector3(sx, 0.78, 0.33))

	# Head inside a glass bubble helmet with an antenna.
	Kit.mi(_body, Kit.sphere(0.24), skin, Vector3(0, 1.62, 0))
	Kit.mi(_body, Kit.sphere(0.235, 0.3), Kit.col(Color(0.85, 0.3, 0.1), 0.8), Vector3(0, 1.75, 0.03))
	for sx in [-0.085, 0.085]:
		Kit.mi(_body, Kit.sphere(0.065), white, Vector3(sx, 1.65, -0.19))
		Kit.mi(_body, Kit.sphere(0.035), Kit.col(Color(0.05, 0.05, 0.1), 0.2), Vector3(sx, 1.65, -0.245))
	Kit.mi(_body, Kit.box(Vector3(0.12, 0.025, 0.02)), Kit.col(Color(0.5, 0.15, 0.15)), Vector3(0, 1.53, -0.225))
	var helmet := Kit.mi(_body, Kit.sphere(0.37), Kit.glass(Color(0.6, 0.9, 1.0, 0.18)), Vector3(0, 1.64, 0))
	helmet.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	Kit.mi(_body, Kit.torus(0.22, 0.33), white, Vector3(0, 1.32, 0))
	Kit.mi(_body, Kit.cyl(0.015, 0.015, 0.25), metal, Vector3(0.12, 2.08, 0.05))
	Kit.mi(_body, Kit.sphere(0.05), Kit.glow(Color(1, 0.2, 0.2), 4.0), Vector3(0.12, 2.22, 0.05))

	# Limbs on pivots so they can swing.
	_arm_l = _limb(_body, Vector3(-0.38, 1.28, 0), suit, white, 0.09, 0.5)
	_arm_r = _limb(_body, Vector3(0.38, 1.28, 0), suit, white, 0.09, 0.5)
	var gun := Kit.pivot(_arm_r, Vector3(0, -0.6, -0.06))
	Kit.mi(gun, Kit.box(Vector3(0.09, 0.32, 0.12)), Kit.col(Color(0.1, 0.7, 0.65), 0.35, 0.4), Vector3(0, -0.08, 0))
	Kit.mi(gun, Kit.cyl(0.035, 0.035, 0.12), metal, Vector3(0, -0.28, 0))
	Kit.mi(gun, Kit.sphere(0.04), Kit.glow(Color(0.3, 1.0, 1.0), 3.0), Vector3(0, -0.35, 0))
	_leg_l = _leg(_body, Vector3(-0.14, 0.72, 0), suit, dark)
	_leg_r = _leg(_body, Vector3(0.14, 0.72, 0), suit, dark)

	# Pogo stick, shown only in pogo mode.
	_pogo_stick = Kit.pivot(root)
	Kit.mi(_pogo_stick, Kit.cyl(0.035, 0.035, 1.3), metal, Vector3(0, 0.85, -0.32))
	Kit.mi(_pogo_stick, Kit.cyl(0.03, 0.03, 0.65), metal, Vector3(0, 1.5, -0.32), Vector3(0, 0, PI / 2))
	for sx in [-0.28, 0.28]:
		Kit.mi(_pogo_stick, Kit.cyl(0.045, 0.045, 0.14), dark, Vector3(sx, 1.5, -0.32), Vector3(0, 0, PI / 2))
	Kit.mi(_pogo_stick, Kit.box(Vector3(0.62, 0.05, 0.3)), dark, Vector3(0, 0.52, -0.12))
	_spring = Kit.pivot(_pogo_stick, Vector3(0, 0.08, -0.32))
	for i in 6:
		Kit.mi(_spring, Kit.torus(0.04, 0.075), Kit.col(Color(0.9, 0.2, 0.2), 0.3, 0.6), Vector3(0, 0.05 + i * 0.07, 0))
	Kit.mi(_pogo_stick, Kit.cyl(0.06, 0.07, 0.12), dark, Vector3(0, 0.06, -0.32))
	_pogo_stick.visible = false


func _limb(parent: Node3D, pos: Vector3, mat: Material, end_mat: Material, r: float, length: float) -> Node3D:
	var p := Kit.pivot(parent, pos)
	Kit.mi(p, Kit.cap(r, length), mat, Vector3(0, -length * 0.5 + r * 0.5, 0))
	Kit.mi(p, Kit.sphere(r * 1.25), end_mat, Vector3(0, -length, 0))
	return p


func _leg(parent: Node3D, pos: Vector3, mat: Material, boot_mat: Material) -> Node3D:
	var p := Kit.pivot(parent, pos)
	Kit.mi(p, Kit.cap(0.11, 0.6), mat, Vector3(0, -0.3, 0))
	Kit.mi(p, Kit.box(Vector3(0.2, 0.16, 0.32)), boot_mat, Vector3(0, -0.64, -0.05))
	return p
