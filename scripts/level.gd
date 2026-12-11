class_name Level
extends Node3D
## Builds the canyon level and acts as the network hub: every gameplay RPC goes
## through this node, which has the same path (/root/Main/Level) on every peer.
## The host is authoritative for enemies, pickups, doors, score and lives.

signal won
signal lost

const SPAWN := Vector3(0, 0.2, 2)
const ROCK := "res://assets/textures/rock.png"
const CLIFF := "res://assets/textures/cliff.png"
const GROUND := "res://assets/textures/ground.png"
const SKY := "res://assets/textures/sky.png"

var local_player: Player
var rocket: Rocket
var pickups: Array[Pickup] = []
var enemies: Array = []
var doors: Array[Door] = []
var ended := false
var clock_offset := 0.0

var _players_root: Node3D
var _rng := RandomNumberGenerator.new()
var _title_cam: Camera3D
var _cine_cam: Camera3D
var _title_t := 0.0
var _state_dirty := false
var _enemy_net_t := 0.0
var _won := false


func build(game: bool) -> void:
	_rng.seed = 2027
	_environment()
	_terrain()
	_decor()
	_entities()
	rocket = Rocket.new()
	rocket.level = self
	rocket.position = Vector3(11, 0, 6)
	var d := SPAWN - rocket.position
	rocket.rotation.y = atan2(-d.x, -d.z)
	add_child(rocket)
	_players_root = Node3D.new()
	_players_root.name = "Players"
	add_child(_players_root)
	if game:
		for id in Net.all_ids():
			_spawn_player(id)
		multiplayer.peer_connected.connect(_spawn_player)
		multiplayer.peer_disconnected.connect(_on_peer_disconnected)
		GameState.changed.connect(_on_state_changed)
	else:
		_title_cam = Camera3D.new()
		_title_cam.far = 700.0
		add_child(_title_cam)
		_title_cam.current = true


func _process(delta: float) -> void:
	if _title_cam:
		_title_t += delta * 0.06
		var center := Vector3(0, 2, -40)
		_title_cam.position = center + Vector3(sin(_title_t) * 22.0, 13.0 + sin(_title_t * 2.3) * 3.0, cos(_title_t) * 34.0)
		_title_cam.look_at(center + Vector3(0, 2, 0))
	if _cine_cam and is_instance_valid(rocket):
		_cine_cam.look_at(rocket.global_position + Vector3(0, 5, 0))
	if _state_dirty:
		_flush_state()


func _physics_process(delta: float) -> void:
	if multiplayer.is_server() and Net.is_online() and not multiplayer.get_peers().is_empty():
		_enemy_net_t -= delta
		if _enemy_net_t <= 0.0:
			_enemy_net_t = 0.05
			var arr := []
			for e in enemies:
				arr.append(e.net_state() if is_instance_valid(e) else null)
			rpc("_rpc_enemies", net_time(), arr)


func net_time() -> float:
	return Time.get_ticks_msec() / 1000.0 + clock_offset


# --- players -----------------------------------------------------------------

func _spawn_player(id: int) -> void:
	if _players_root.has_node(str(id)):
		return
	var p := Player.new()
	p.name = str(id)
	p.peer_id = id
	p.is_local = id == Net.my_id()
	p.color_index = Net.player_index(id)
	p.level = self
	p.position = SPAWN + Vector3(p.color_index * 1.5, 0, 0)
	_players_root.add_child(p)
	if p.is_local:
		local_player = p
		GameState.checkpoint = p.position
		p.died.connect(_on_local_died)
	elif not ended:
		Sfx.play("join")


func _on_peer_disconnected(id: int) -> void:
	var p := _players_root.get_node_or_null(str(id))
	if p:
		GameState.say("P%d left the game." % (p.color_index + 1))
		p.queue_free()


func _on_local_died() -> void:
	request("died")
	if not ended:
		local_player.respawn(GameState.checkpoint)


func send_player_state(s: Array) -> void:
	rpc("_rpc_player_state", s)


@rpc("any_peer", "call_remote", "unreliable_ordered", 1)
func _rpc_player_state(s: Array) -> void:
	var id := multiplayer.get_remote_sender_id()
	if _players_root == null:
		return
	if not _players_root.has_node(str(id)):
		_spawn_player(id)
	var p := _players_root.get_node(str(id)) as Player
	if p and not p.is_local:
		p.apply_net_state(s)


# --- shots -------------------------------------------------------------------

## Spawn a bolt locally; `mine` bolts are authoritative and mirrored to peers.
func spawn_shot(pos: Vector3, vel: Vector3, from_player: bool, mine: bool) -> void:
	_make_shot(pos, vel, from_player, mine)
	if mine and Net.is_online():
		rpc("_rpc_shot", pos, vel, from_player)


@rpc("any_peer", "call_remote", "reliable")
func _rpc_shot(pos: Vector3, vel: Vector3, from_player: bool) -> void:
	_make_shot(pos, vel, from_player, false)


func _make_shot(pos: Vector3, vel: Vector3, from_player: bool, authoritative: bool) -> void:
	var s := Projectile.new()
	s.position = pos
	s.velocity = vel
	s.from_player = from_player
	s.authoritative = authoritative
	add_child(s)
	if not from_player:
		var cam := get_viewport().get_camera_3d()
		var dist := pos.distance_to(cam.global_position) if cam else 0.0
		Sfx.play("enemyshoot", clampf(-dist * 0.4, -24.0, 0.0))


# --- requests (any peer -> host) and events (host -> all) ---------------------

func request(what: String, idx := -1) -> void:
	if multiplayer.is_server():
		_handle_request(Net.my_id(), what, idx)
	else:
		rpc_id(1, "_rpc_request", what, idx)


@rpc("any_peer", "call_remote", "reliable")
func _rpc_request(what: String, idx: int) -> void:
	if multiplayer.is_server():
		_handle_request(multiplayer.get_remote_sender_id(), what, idx)


func _handle_request(peer: int, what: String, idx: int) -> void:
	if ended:
		return
	match what:
		"collect":
			if idx >= 0 and idx < pickups.size() and pickups[idx].award():
				_flush_state()
				_broadcast("taken", idx, peer)
		"hit":
			var e = _enemy(idx)
			if e:
				e.apply_hit()
		"stomp":
			var e = _enemy(idx)
			if e is Glorb:
				e.stomp()
		"door":
			if idx >= 0 and idx < doors.size() and not doors[idx].opened and GameState.keys.has(doors[idx].key_color):
				_broadcast("door", idx, peer)
		"board":
			if GameState.parts >= 4 and not _won:
				_won = true
				GameState.add_score(10000)
				_flush_state()
				_broadcast("win", -1, peer)
		"died":
			GameState.lives -= 1
			GameState.changed.emit()
			_flush_state()
			if GameState.lives <= 0:
				_broadcast("lose", -1, peer)


func _enemy(idx: int):
	if idx >= 0 and idx < enemies.size() and is_instance_valid(enemies[idx]):
		return enemies[idx]
	return null


func _broadcast(what: String, idx: int, peer: int) -> void:
	rpc("_rpc_event", what, idx, peer)


@rpc("authority", "call_local", "reliable")
func _rpc_event(what: String, idx: int, peer: int) -> void:
	var me := peer == Net.my_id()
	var who := "You" if me else "P%d" % (Net.player_index(peer) + 1)
	match what:
		"taken":
			pickups[idx].on_taken(me, who)
		"door":
			doors[idx].open()
		"win":
			_on_win(who)
		"lose":
			ended = true
			lost.emit()


func _on_win(who: String) -> void:
	ended = true
	GameState.say("%s boarded the STAR HOPPER - blast off!" % who)
	if local_player:
		local_player.board()
	rocket.launch()
	_cine_cam = Camera3D.new()
	_cine_cam.far = 900.0
	add_child(_cine_cam)
	_cine_cam.global_position = rocket.to_global(Vector3(-7, 3, -20))
	_cine_cam.look_at(rocket.global_position + Vector3(0, 5, 0))
	_cine_cam.current = true
	Sfx.play("win")
	won.emit()


# --- state sync ------------------------------------------------------------------

func _on_state_changed() -> void:
	if multiplayer.is_server():
		_state_dirty = true


func _flush_state() -> void:
	_state_dirty = false
	if Net.is_online():
		rpc("_rpc_state", GameState.to_array())


@rpc("authority", "call_remote", "reliable")
func _rpc_state(a: Array) -> void:
	GameState.apply_array(a)


@rpc("authority", "call_remote", "unreliable_ordered", 2)
func _rpc_enemies(host_time: float, arr: Array) -> void:
	var off := host_time - Time.get_ticks_msec() / 1000.0
	clock_offset = off if absf(off - clock_offset) > 0.5 else lerpf(clock_offset, off, 0.05)
	for i in mini(arr.size(), enemies.size()):
		if is_instance_valid(enemies[i]):
			enemies[i].apply_net_state(arr[i])


## Host: bring a late joiner up to date.
func send_world_to(peer: int) -> void:
	var taken := []
	for p in pickups:
		if p.taken:
			taken.append(p.idx)
	var opened := []
	for d in doors:
		if d.opened:
			opened.append(d.idx)
	rpc_id(peer, "_rpc_world", taken, opened, GameState.to_array())


@rpc("authority", "call_remote", "reliable")
func _rpc_world(taken: Array, opened: Array, state: Array) -> void:
	GameState.apply_array(state)
	for i in taken:
		pickups[i].on_taken(false, "", true)
	for i in opened:
		doors[i].open(true)


# --- world building -----------------------------------------------------------------

func _environment() -> void:
	var env := Environment.new()
	env.background_mode = Environment.BG_SKY
	var sky := Sky.new()
	var pano := PanoramaSkyMaterial.new()
	pano.panorama = load(SKY)
	sky.sky_material = pano
	env.sky = sky
	env.ambient_light_source = Environment.AMBIENT_SOURCE_SKY
	env.ambient_light_energy = 0.75
	env.reflected_light_source = Environment.REFLECTION_SOURCE_SKY
	env.tonemap_mode = Environment.TONE_MAPPER_FILMIC
	env.tonemap_exposure = 1.05
	env.glow_enabled = true
	env.glow_intensity = 0.7
	env.glow_bloom = 0.06
	env.glow_hdr_threshold = 1.1
	env.fog_enabled = true
	env.fog_light_color = Color(0.75, 0.47, 0.38)
	env.fog_density = 0.005
	env.fog_sky_affect = 0.0
	env.ssao_enabled = true
	var we := WorldEnvironment.new()
	we.environment = env
	add_child(we)
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-48, -35, 0)
	sun.light_color = Color(1.0, 0.84, 0.68)
	sun.light_energy = 1.3
	sun.shadow_enabled = true
	sun.directional_shadow_max_distance = 90.0
	add_child(sun)
	var rim := DirectionalLight3D.new()
	rim.rotation_degrees = Vector3(-25, 150, 0)
	rim.light_color = Color(0.55, 0.45, 1.0)
	rim.light_energy = 0.35
	add_child(rim)


func _box(pos: Vector3, size: Vector3, mat: Material, rot := Vector3.ZERO) -> StaticBody3D:
	var b := StaticBody3D.new()
	b.position = pos
	b.rotation = rot
	b.collision_layer = 1
	b.collision_mask = 0
	Kit.mi(b, Kit.box(size), mat)
	var cs := CollisionShape3D.new()
	var sh := BoxShape3D.new()
	sh.size = size
	cs.shape = sh
	b.add_child(cs)
	add_child(b)
	return b


func _terrain() -> void:
	var ground := Kit.tri(GROUND, 0.22)
	var cliff := Kit.tri(CLIFF, 0.07)
	var rock := Kit.tri(ROCK, 0.16)

	# Canyon floor, split by the acid river.
	_box(Vector3(0, -3, -25), Vector3(52, 6, 80), ground)       # A: z 15 .. -65
	_box(Vector3(0, -5, -82), Vector3(52, 6, 34), rock)         # acid bed, top -2
	_box(Vector3(0, -3, -124.5), Vector3(52, 6, 51), ground)    # C: -99 .. -150
	_box(Vector3(0, -3, -178), Vector3(52, 6, 56), ground)      # D: -150 .. -206
	_box(Vector3(0, -3, -229), Vector3(52, 6, 46), ground)      # E: -206 .. -252

	# Canyon walls and end caps.
	_box(Vector3(-27, 12, -118), Vector3(6, 30, 274), cliff)
	_box(Vector3(27, 12, -118), Vector3(6, 30, 274), cliff)
	_box(Vector3(0, 12, 17), Vector3(60, 30, 6), cliff)
	_box(Vector3(0, 12, -253), Vector3(60, 30, 6), cliff)

	# Section A: practice steps.
	_box(Vector3(-12, 0.75, -30), Vector3(4, 1.5, 4), rock)
	_box(Vector3(-12, 1.5, -35), Vector3(4, 3, 4), rock)
	_box(Vector3(-12, 2.25, -40), Vector3(4, 4.5, 4), rock)

	# Section B: acid crossing.
	Props.acid(self, Vector3(0, -0.7, -82), Vector2(48, 34))
	for p in [Vector3(-3, 0, -68.5), Vector3(2, 0, -73.5), Vector3(4.5, 0, -79), Vector3(0, 0, -96.5)]:
		_box(Vector3(p.x, -2.5, p.z), Vector3(3, 5, 3), rock)
	_box(Vector3(11, -1.75, -80), Vector3(3, 6.5, 3), rock)     # red key pillar, top 1.5
	_platform(Vector3(4, -0.25, -84), Vector3(0, -0.25, -93), 5.0)

	# Gates between sections.
	_gate(-101.0, "red", cliff)
	_gate(-152.0, "yellow", cliff)
	_gate(-207.0, "green", cliff)

	# Section C: super-bounce tower and the lift mesa.
	_box(Vector3(14, 2.75, -120), Vector3(6, 5.5, 6), rock)
	_box(Vector3(-18, 4, -142), Vector3(10, 8, 8), cliff)
	_platform(Vector3(-10.5, 0.0, -142), Vector3(-10.5, 7.75, -142), 7.0)

	# Section D: floating steps up to the plateau.
	_box(Vector3(6, 1.1, -160), Vector3(3, 1, 3), rock)
	_box(Vector3(10, 2.7, -165), Vector3(3, 1, 3), rock)
	_box(Vector3(6, 4.3, -170), Vector3(3, 1, 3), rock)
	_platform(Vector3(2, 6.15, -175), Vector3(-6, 6.15, -175), 6.0)
	_box(Vector3(-16, 4, -180), Vector3(14, 8, 12), cliff)

	# Section E: final arena.
	_box(Vector3(0, 0.75, -232), Vector3(3, 1.5, 3), rock)
	_box(Vector3(9, 1.2, -240), Vector3(3, 2.4, 3), rock)
	_box(Vector3(16, 2.4, -244), Vector3(8, 4.8, 6), cliff)

	Props.checkpoint(self, Vector3(0, 0, -105))
	Props.checkpoint(self, Vector3(0, 0, -156))
	Props.checkpoint(self, Vector3(0, 0, -211))
	Props.hint(self, Vector3(0, 1, -58), Vector3(48, 4, 3), "ACID AHEAD! Hop across the rock pillars.")
	Props.hint(self, Vector3(14, 1, -113), Vector3(12, 4, 6), "Too tall to jump? Pogo (SHIFT) and HOLD SPACE on the bounce for a SUPER BOUNCE!")
	Props.hint(self, Vector3(-8, 1, -134), Vector3(10, 4, 8), "Ride the lift up the mesa.")
	Props.hint(self, Vector3(4, 1, -158), Vector3(14, 4, 6), "Climb the floating steps to the high plateau.")
	Props.hint(self, Vector3(6, 1, -236), Vector3(10, 4, 8), "Some ledges are too high to jump - try the pogo stick.")


func _gate(z: float, color: String, mat: Material) -> void:
	_box(Vector3(-14, 12, z), Vector3(22, 30, 2), mat)
	_box(Vector3(14, 12, z), Vector3(22, 30, 2), mat)
	_box(Vector3(0, 16.25, z), Vector3(6, 21.5, 2), mat)
	var d := Door.new()
	d.key_color = color
	d.idx = doors.size()
	d.level = self
	d.name = "Door%d" % d.idx
	d.position = Vector3(0, 2.75, z)
	doors.append(d)
	add_child(d)


func _platform(a: Vector3, b: Vector3, period: float) -> void:
	var p := MovingPlatform.new()
	p.level = self
	p.point_a = a
	p.point_b = b
	p.period = period
	p.position = a
	add_child(p)


func _decor() -> void:
	var purple := Color(0.7, 0.3, 1.0)
	var cyan := Color(0.3, 0.8, 1.0)
	var spots := [
		[Vector3(-21, 0, -5), purple], [Vector3(20, 0, -22), cyan], [Vector3(-20, 0, -48), purple],
		[Vector3(21, 0, -60), purple], [Vector3(-22, -0.6, -75), cyan], [Vector3(22, -0.6, -92), purple],
		[Vector3(-21, 0, -110), purple], [Vector3(20, 0, -135), cyan], [Vector3(21, 0, -160), purple],
		[Vector3(-21, 8, -186), cyan], [Vector3(-20, 0, -215), purple], [Vector3(20, 0, -226), cyan],
		[Vector3(-18, 0, -248), purple],
	]
	for s in spots:
		_crystals(s[0], s[1])
	for i in 18:
		var side := -1.0 if i % 2 == 0 else 1.0
		var z := _rng.randf_range(10.0, -248.0)
		if z < -63.0 and z > -100.0:
			continue
		_mushrooms(Vector3(side * _rng.randf_range(18.0, 23.0), 0, z))
	var rock := Kit.tri(ROCK, 0.2)
	for i in 34:
		var side := -1.0 if i % 2 == 0 else 1.0
		var z := _rng.randf_range(10.0, -248.0)
		if (z < -62.0 and z > -101.0) or absf(z + 152.0) < 4.0 or absf(z + 207.0) < 4.0:
			continue
		var r := _rng.randf_range(0.8, 2.0)
		var b := StaticBody3D.new()
		b.position = Vector3(side * _rng.randf_range(17.0, 23.5), r * 0.35, z)
		b.rotation = Vector3(_rng.randf() * TAU, _rng.randf() * TAU, 0)
		Kit.mi(b, Kit.sphere(r, r * 1.5, 10), rock, Vector3.ZERO, Vector3.ZERO, Vector3(1.0, 0.8, 1.15))
		var cs := CollisionShape3D.new()
		var sh := SphereShape3D.new()
		sh.radius = r * 0.75
		cs.shape = sh
		b.add_child(cs)
		add_child(b)
	# Rusty pipes running along the canyon walls.
	var pipe := Kit.col(Color(0.42, 0.36, 0.33), 0.55, 0.8)
	var flange := Kit.col(Color(0.3, 0.27, 0.26), 0.5, 0.85)
	for side in [-1.0, 1.0]:
		for y in [6.5, 10.0]:
			Kit.mi(self, Kit.cyl(0.45, 0.45, 262.0, 12), pipe, Vector3(side * 23.8, y, -118), Vector3(PI / 2, 0, 0))
			for k in 33:
				Kit.mi(self, Kit.cyl(0.6, 0.6, 0.3, 12), flange, Vector3(side * 23.8, y, 12.0 - k * 8.0), Vector3(PI / 2, 0, 0))
		for k in 7:
			var z := 5.0 - k * 38.0
			Kit.mi(self, Kit.cyl(0.4, 0.4, 6.5, 12), pipe, Vector3(side * 23.6, 3.25, z))


func _crystals(pos: Vector3, c: Color) -> void:
	var n := Kit.pivot(self, pos)
	var mat := Kit.crystal(c)
	for i in _rng.randi_range(3, 6):
		var h := _rng.randf_range(0.8, 2.8)
		var r := _rng.randf_range(0.18, 0.42)
		var p := Kit.pivot(n, Vector3(_rng.randf_range(-0.6, 0.6), 0, _rng.randf_range(-0.6, 0.6)), Vector3(_rng.randf_range(-0.5, 0.5), _rng.randf() * TAU, _rng.randf_range(-0.5, 0.5)))
		Kit.mi(p, Kit.cyl(r, r, h, 6), mat, Vector3(0, h * 0.5, 0))
		Kit.mi(p, Kit.cyl(0.0, r, h * 0.3, 6), mat, Vector3(0, h + h * 0.15, 0))
	Kit.light(n, c, 7.0, 1.4, Vector3(0, 1.5, 0))


func _mushrooms(pos: Vector3) -> void:
	var n := Kit.pivot(self, pos)
	var stalk := Kit.col(Color(0.9, 0.85, 0.7), 0.7)
	var capm := Kit.glow(Color(1.0, 0.75, 0.3), 0.9)
	for i in _rng.randi_range(2, 5):
		var h := _rng.randf_range(0.4, 1.4)
		var off := Vector3(_rng.randf_range(-0.8, 0.8), 0, _rng.randf_range(-0.8, 0.8))
		Kit.mi(n, Kit.cyl(0.05, 0.08, h, 8), stalk, off + Vector3(0, h * 0.5, 0))
		Kit.mi(n, Kit.sphere(h * 0.35, h * 0.3, 12), capm, off + Vector3(0, h, 0))


func _entities() -> void:
	# Section A
	_candy_line(Vector3(0, 0.8, -6), Vector3(0, 0.8, -20), 5, 0)
	_pickup(Pickup.candy(1), Vector3(-12, 2.3, -30))
	_pickup(Pickup.candy(1), Vector3(-12, 3.8, -35))
	_pickup(Pickup.candy(3), Vector3(-12, 5.3, -40))
	for p in [Vector3(10, 0.8, -45), Vector3(12, 0.8, -47), Vector3(14, 0.8, -45)]:
		_pickup(Pickup.candy(2), p)
	_pickup(Pickup.candy(0), Vector3(-18, 0.8, -10))
	_pickup(Pickup.candy(1), Vector3(18, 0.8, -20))
	_pickup(Pickup.ammo(), Vector3(3, 0.9, -8))
	_pickup(Pickup.ammo(), Vector3(-15, 0.9, -55))
	_glorb(Vector3(-6, 0.1, -15))
	_glorb(Vector3(8, 0.1, -28))
	_glorb(Vector3(-4, 0.1, -50))
	_glorb(Vector3(14, 0.1, -8))

	# Section B: acid
	_pickup(Pickup.candy(1), Vector3(-3, 0.9, -68.5))
	_pickup(Pickup.candy(1), Vector3(2, 0.9, -73.5))
	_pickup(Pickup.candy(2), Vector3(4.5, 0.9, -79))
	_pickup(Pickup.candy(0), Vector3(-0.5, 2.2, -71))
	_pickup(Pickup.candy(0), Vector3(3.3, 2.2, -76.3))
	_pickup(Pickup.key("red"), Vector3(11, 2.4, -80))
	_sentry(Vector3(-9, 5, -84), Vector3(9, 5, -84))

	# Section C
	_candy_line(Vector3(0, 0.8, -110), Vector3(0, 0.8, -118), 3, 0)
	_pickup(Pickup.part(0), Vector3(14, 6.5, -120))
	_pickup(Pickup.candy(2), Vector3(12.5, 6.3, -122))
	_pickup(Pickup.ammo(), Vector3(0, 0.9, -122))
	_pickup(Pickup.key("yellow"), Vector3(-19, 9.0, -142))
	_pickup(Pickup.candy(3), Vector3(-21, 8.9, -140))
	_pickup(Pickup.candy(2), Vector3(-16, 8.9, -144))
	_pickup(Pickup.ammo(), Vector3(-20, 8.9, -144.5))
	_glorb(Vector3(5, 0.1, -112))
	_glorb(Vector3(-6, 0.1, -128))
	_glorb(Vector3(9, 0.1, -142))
	_sentry(Vector3(-8, 4.5, -118), Vector3(6, 4.5, -132))

	# Section D
	_pickup(Pickup.candy(1), Vector3(6, 2.4, -160))
	_pickup(Pickup.candy(1), Vector3(10, 4.0, -165))
	_pickup(Pickup.candy(2), Vector3(6, 5.6, -170))
	_pickup(Pickup.part(1), Vector3(-17, 8.8, -181))
	_pickup(Pickup.key("green"), Vector3(-12, 9.0, -184))
	_pickup(Pickup.candy(4), Vector3(-20, 8.9, -177))
	_pickup(Pickup.ammo(), Vector3(-15, 8.9, -177))
	_pickup(Pickup.ammo(), Vector3(12, 0.9, -190))
	_glorb(Vector3(-5, 0.1, -162))
	_glorb(Vector3(12, 0.1, -195))
	_glorb(Vector3(0, 0.1, -190))
	_sentry(Vector3(10, 6.5, -182), Vector3(-2, 6.5, -196))

	# Section E
	_candy_line(Vector3(-10, 0.8, -216), Vector3(10, 0.8, -216), 5, 1)
	_pickup(Pickup.part(2), Vector3(0, 2.4, -232))
	_pickup(Pickup.part(3), Vector3(17, 5.6, -244))
	_pickup(Pickup.candy(4), Vector3(19, 5.6, -246))
	_pickup(Pickup.ammo(), Vector3(5, 0.9, -212))
	_pickup(Pickup.ammo(), Vector3(-12, 0.9, -238))
	_glorb(Vector3(-10, 0.1, -220))
	_glorb(Vector3(10, 0.1, -224))
	_glorb(Vector3(-4, 0.1, -244))
	_sentry(Vector3(-12, 5, -226), Vector3(12, 5, -226))
	_sentry(Vector3(0, 7.5, -242), Vector3(0, 7.5, -216))


func _pickup(p: Pickup, pos: Vector3) -> void:
	p.position = pos
	p.idx = pickups.size()
	p.level = self
	p.name = "Pickup%d" % p.idx
	pickups.append(p)
	add_child(p)


func _candy_line(a: Vector3, b: Vector3, n: int, tier: int) -> void:
	for i in n:
		_pickup(Pickup.candy(tier), a.lerp(b, float(i) / maxf(n - 1, 1)))


func _glorb(pos: Vector3) -> void:
	var g := Glorb.new()
	g.position = pos
	g.idx = enemies.size()
	g.level = self
	g.name = "Enemy%d" % g.idx
	enemies.append(g)
	add_child(g)


func _sentry(a: Vector3, b: Vector3) -> void:
	var s := Sentry.new()
	s.position = a
	s.point_a = a
	s.point_b = b
	s.idx = enemies.size()
	s.level = self
	s.name = "Enemy%d" % s.idx
	enemies.append(s)
	add_child(s)
