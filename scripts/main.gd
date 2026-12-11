extends Node
## Top-level flow: title menu, LAN lobby, playing, pause, win and game over.
##
## Debug command-line options (after `--`):
##   --autostart          start a round immediately (solo, or as host with --host)
##   --host               host a LAN game
##   --join=IP            join a LAN game directly
##   --warp=x,y,z --yaw=deg --pogo   place the local player
##   --shot=file.png [--shotdelay=s]  save a screenshot and quit
##   --selftest           scripted solo playthrough; prints SELFTEST PASS/FAIL
##   --nettest            client: grab the red keycard via the host, then report
##   --browse             open the LAN game browser
##   --netlog             print network status every 2 seconds

enum State { TITLE, BROWSE, LOBBY, PLAYING, PAUSED, WIN, GAMEOVER }

var state := State.TITLE
var level: Level
var hud: Hud

var _overlay: CanvasLayer
var _args := {}
var _status := ""
var _blink := 0.0
var _blinkers: Array[Label] = []
var _end_ready := false
var _browse_list: Array = []
var _netlog_t := 0.0


func _ready() -> void:
	process_mode = Node.PROCESS_MODE_ALWAYS
	_setup_input()
	for a in OS.get_cmdline_user_args():
		var kv := a.trim_prefix("--").split("=", true, 1)
		_args[kv[0]] = kv[1] if kv.size() > 1 else "1"
	hud = Hud.new()
	add_child(hud)
	hud.visible = false
	_overlay = CanvasLayer.new()
	_overlay.layer = 10
	add_child(_overlay)
	Net.hosts_changed.connect(func() -> void:
		if state == State.BROWSE:
			_show_browse()
	)
	Net.connected.connect(_on_connected)
	Net.connection_failed.connect(func() -> void: _to_title("Could not connect to that game."))
	Net.server_lost.connect(func() -> void:
		if state != State.TITLE:
			_to_title("The host ended the session.")
	)
	multiplayer.peer_connected.connect(_on_peer_connected)
	multiplayer.peer_disconnected.connect(_on_peer_disconnected)
	_to_title()
	if _args.has("host"):
		_host()
	if _args.has("browse"):
		_browse()
	if _args.has("join"):
		_join(_args["join"])
	elif _args.has("autostart") or _args.has("selftest"):
		_start_from_host.call_deferred()
	if _args.has("shot"):
		_take_shot_later()
	if _args.has("selftest"):
		_selftest()
	if _args.has("nettest"):
		_nettest()


func _setup_input() -> void:
	_action("move_forward", [_key(KEY_W), _key(KEY_UP), _axis(JOY_AXIS_LEFT_Y, -1.0)])
	_action("move_back", [_key(KEY_S), _key(KEY_DOWN), _axis(JOY_AXIS_LEFT_Y, 1.0)])
	_action("move_left", [_key(KEY_A), _key(KEY_LEFT), _axis(JOY_AXIS_LEFT_X, -1.0)])
	_action("move_right", [_key(KEY_D), _key(KEY_RIGHT), _axis(JOY_AXIS_LEFT_X, 1.0)])
	_action("jump", [_key(KEY_SPACE), _joy(JOY_BUTTON_A)])
	_action("pogo", [_key(KEY_SHIFT), _key(KEY_ALT), _joy(JOY_BUTTON_B)])
	var lmb := InputEventMouseButton.new()
	lmb.button_index = MOUSE_BUTTON_LEFT
	_action("fire", [lmb, _key(KEY_CTRL), _key(KEY_F), _joy(JOY_BUTTON_X), _axis(JOY_AXIS_TRIGGER_RIGHT, 1.0)])
	_action("cam_left", [_key(KEY_Q), _joy(JOY_BUTTON_LEFT_SHOULDER)])
	_action("cam_right", [_key(KEY_E), _joy(JOY_BUTTON_RIGHT_SHOULDER)])


func _action(action: String, events: Array) -> void:
	if not InputMap.has_action(action):
		InputMap.add_action(action, 0.25)
	for e in events:
		InputMap.action_add_event(action, e)


func _key(k: Key) -> InputEventKey:
	var e := InputEventKey.new()
	e.physical_keycode = k
	return e


func _joy(b: JoyButton) -> InputEventJoypadButton:
	var e := InputEventJoypadButton.new()
	e.button_index = b
	return e


func _axis(axis: JoyAxis, v: float) -> InputEventJoypadMotion:
	var e := InputEventJoypadMotion.new()
	e.axis = axis
	e.axis_value = v
	return e


# --- flow --------------------------------------------------------------------------

func _new_level(game: bool) -> void:
	if level:
		remove_child(level)
		level.queue_free()
	level = Level.new()
	level.name = "Level"
	level.process_mode = Node.PROCESS_MODE_PAUSABLE
	add_child(level)
	level.build(game)
	if game:
		level.won.connect(_on_won)
		level.lost.connect(_on_lost)


func _to_title(msg := "") -> void:
	state = State.TITLE
	Net.stop_listening()
	Net.leave()
	get_tree().paused = false
	Input.mouse_mode = Input.MOUSE_MODE_VISIBLE
	hud.visible = false
	_new_level(false)
	_status = msg
	_show_title()


func _solo() -> void:
	Net.leave()
	_start_from_host()


func _host() -> void:
	var err := Net.host()
	if err != OK:
		_status = "Could not host a game (is port %d in use?)" % Net.GAME_PORT
		_show_title()
		return
	state = State.LOBBY
	_show_lobby()


func _browse() -> void:
	state = State.BROWSE
	Net.start_listening()
	_show_browse()


func _join(ip: String) -> void:
	Net.stop_listening()
	var err := Net.join(ip)
	if err != OK:
		_to_title("Could not join %s" % ip)
		return
	state = State.LOBBY
	_status = "Connecting to %s ..." % ip
	_show_lobby()


func _on_connected() -> void:
	if state == State.LOBBY:
		_status = "Connected!"
		_show_lobby()


func _on_peer_connected(id: int) -> void:
	if state == State.LOBBY:
		_show_lobby()
	if Net.is_host() and state in [State.PLAYING, State.PAUSED]:
		rpc_id(id, "_rpc_start_game")
		level.send_world_to(id)
		GameState.say("A new player joined!")


func _on_peer_disconnected(_id: int) -> void:
	if state == State.LOBBY:
		_show_lobby()


func _start_from_host() -> void:
	if Net.is_online() and not Net.is_host():
		return
	rpc("_rpc_start_game")


@rpc("authority", "call_local", "reliable")
func _rpc_start_game() -> void:
	_clear_overlay()
	get_tree().paused = false
	GameState.reset(Level.SPAWN)
	_new_level(true)
	hud.player = level.local_player
	hud.visible = true
	hud.start_round()
	state = State.PLAYING
	_end_ready = false
	Input.mouse_mode = Input.MOUSE_MODE_CAPTURED
	Sfx.play("start")
	GameState.say("Your ship, the STAR HOPPER, is missing 4 parts.\nFind them and bring them back to the ship!")
	_apply_debug_args()


func _pause(on: bool) -> void:
	var p := level.local_player
	if on:
		state = State.PAUSED
		if not Net.is_online():
			get_tree().paused = true
		if p:
			p.controls_enabled = false
		Input.mouse_mode = Input.MOUSE_MODE_VISIBLE
		_screen("PAUSED", [
			["[ESC]  resume", 34, Color.WHITE],
			["[Q]  quit to title", 34, Color.WHITE],
		])
	else:
		state = State.PLAYING
		get_tree().paused = false
		if p:
			p.controls_enabled = true
		Input.mouse_mode = Input.MOUSE_MODE_CAPTURED
		_clear_overlay()


func _on_won() -> void:
	state = State.WIN
	_end_ready = false
	_clear_overlay()
	Input.mouse_mode = Input.MOUSE_MODE_VISIBLE
	await get_tree().create_timer(5.0).timeout
	if state != State.WIN:
		return
	_end_ready = true
	_screen("MISSION COMPLETE!", [
		["The STAR HOPPER blasts off for home.", 34, Color(0.6, 0.95, 1)],
		["FINAL SCORE  %s" % Hud._commas(GameState.score), 48, Color(1, 0.95, 0.6)],
		[_end_prompt(), 30, Color.WHITE, true],
	])


func _on_lost() -> void:
	state = State.GAMEOVER
	_end_ready = false
	if level.local_player:
		level.local_player.controls_enabled = false
	Input.mouse_mode = Input.MOUSE_MODE_VISIBLE
	await get_tree().create_timer(1.5).timeout
	if state != State.GAMEOVER:
		return
	_end_ready = true
	_screen("GAME OVER", [
		["FINAL SCORE  %s" % Hud._commas(GameState.score), 44, Color(1, 0.95, 0.6)],
		[_end_prompt(), 30, Color.WHITE, true],
	], Color(1, 0.35, 0.25))


func _end_prompt() -> String:
	if not Net.is_online():
		return "[ENTER]  back to title"
	if Net.is_host():
		return "[ENTER]  play again with everyone     [ESC]  quit to title"
	return "Waiting for the host to start another round...     [ESC]  leave"


# --- input ---------------------------------------------------------------------------

func _unhandled_input(event: InputEvent) -> void:
	if event is InputEventJoypadButton and event.pressed and event.button_index == JOY_BUTTON_START:
		_menu_key(KEY_ESCAPE if state in [State.PLAYING, State.PAUSED] else KEY_ENTER)
		return
	if event is InputEventKey and event.pressed and not event.echo:
		_menu_key(event.physical_keycode)
	elif state == State.PLAYING and event is InputEventMouseButton and event.pressed and Input.mouse_mode != Input.MOUSE_MODE_CAPTURED:
		Input.mouse_mode = Input.MOUSE_MODE_CAPTURED


func _menu_key(k: Key) -> void:
	var enter := k == KEY_ENTER or k == KEY_KP_ENTER
	match state:
		State.TITLE:
			if k == KEY_1 or k == KEY_KP_1 or enter:
				Sfx.play("menu")
				_solo()
			elif k == KEY_2 or k == KEY_KP_2 or k == KEY_H:
				Sfx.play("menu")
				_host()
			elif k == KEY_3 or k == KEY_KP_3 or k == KEY_J:
				Sfx.play("menu")
				_browse()
		State.BROWSE:
			if k == KEY_ESCAPE:
				_to_title()
			elif k == KEY_L:
				_join("127.0.0.1")
			elif k >= KEY_1 and k <= KEY_9:
				var i: int = k - KEY_1
				if i < _browse_list.size():
					_join(_browse_list[i])
		State.LOBBY:
			if k == KEY_ESCAPE:
				_to_title()
			elif enter and Net.is_host():
				_start_from_host()
		State.PLAYING:
			if k == KEY_ESCAPE:
				_pause(true)
		State.PAUSED:
			if k == KEY_ESCAPE or enter:
				_pause(false)
			elif k == KEY_Q:
				_to_title()
		State.WIN, State.GAMEOVER:
			if not _end_ready:
				return
			if k == KEY_ESCAPE:
				_to_title()
			elif enter:
				if not Net.is_online():
					_to_title()
				elif Net.is_host():
					_start_from_host()


# --- screens ---------------------------------------------------------------------------

func _clear_overlay() -> void:
	for c in _overlay.get_children():
		c.queue_free()
	_blinkers.clear()


## Each line is [text, size, color] with an optional 4th "blink" flag.
func _screen(title: String, lines: Array, title_color := Color(1, 0.78, 0.2)) -> void:
	_clear_overlay()
	var root := Control.new()
	root.set_anchors_preset(Control.PRESET_FULL_RECT)
	root.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_overlay.add_child(root)
	var shade := ColorRect.new()
	shade.set_anchors_preset(Control.PRESET_FULL_RECT)
	shade.color = Color(0.02, 0.02, 0.08, 0.45)
	shade.mouse_filter = Control.MOUSE_FILTER_IGNORE
	root.add_child(shade)
	var v := VBoxContainer.new()
	v.set_anchors_preset(Control.PRESET_FULL_RECT)
	v.alignment = BoxContainer.ALIGNMENT_CENTER
	v.add_theme_constant_override("separation", 12)
	v.mouse_filter = Control.MOUSE_FILTER_IGNORE
	root.add_child(v)
	var t := hud.label(title, 110, title_color)
	t.label_settings.outline_size = 24
	t.label_settings.outline_color = Color(0.35, 0.08, 0.02)
	t.label_settings.shadow_size = 8
	t.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	v.add_child(t)
	for line in lines:
		if line[0] == "":
			var spacer := Control.new()
			spacer.custom_minimum_size = Vector2(0, line[1])
			v.add_child(spacer)
			continue
		var l := hud.label(line[0], line[1], line[2])
		l.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		v.add_child(l)
		if line.size() > 3 and line[3]:
			_blinkers.append(l)


func _show_title() -> void:
	_screen("POGO PATROL", [
		["2K27  ·  CANYON OF THE GLORBS", 34, Color(0.5, 0.9, 1)],
		["", 24, Color.WHITE],
		["[1]  SOLO GAME", 38, Color.WHITE, true],
		["[2]  HOST LAN GAME", 38, Color.WHITE],
		["[3]  JOIN LAN GAME", 38, Color.WHITE],
		["", 24, Color.WHITE],
		["Recover the 4 lost parts of your ship, the STAR HOPPER, and blast off!", 22, Color(0.9, 0.9, 0.9)],
		["WASD move · Mouse / Q E camera · SPACE jump · SHIFT pogo · CLICK / F fire · ESC menu", 20, Color(0.8, 0.85, 0.9)],
		["", 10, Color.WHITE],
		[_status if _status != "" else " ", 24, Color(1, 0.55, 0.45)],
	])


func _show_browse() -> void:
	_browse_list = Net.hosts.keys()
	_browse_list.sort()
	var lines := [["Searching the LAN for games...", 30, Color(0.6, 0.9, 1), true], ["", 16, Color.WHITE]]
	if _browse_list.is_empty():
		lines.append(["No games found yet. Ask a friend to pick HOST LAN GAME.", 24, Color(0.85, 0.85, 0.85)])
	for i in mini(_browse_list.size(), 9):
		var ip: String = _browse_list[i]
		var h: Dictionary = Net.hosts[ip]
		lines.append(["[%d]  %s   %s   %d/%d players" % [i + 1, h["name"], ip, h["players"], Net.MAX_PLAYERS], 32, Color.WHITE])
	if Net.listen_error != "":
		lines.append([Net.listen_error, 22, Color(1, 0.55, 0.45)])
	lines.append(["", 16, Color.WHITE])
	lines.append(["[L]  join a game on this PC (localhost)        [ESC]  back", 24, Color(0.85, 0.85, 0.85)])
	_screen("JOIN LAN GAME", lines)


func _show_lobby() -> void:
	var n := Net.all_ids().size()
	if Net.is_host():
		var addrs := ", ".join(Net.lan_addresses())
		_screen("HOSTING", [
			["Players connected: %d / %d" % [n, Net.MAX_PLAYERS], 40, Color(0.6, 1, 0.7)],
			["Others on your network can pick JOIN LAN GAME to find you.", 24, Color(0.9, 0.9, 0.9)],
			["Your LAN address: %s  (UDP port %d)" % [addrs if addrs != "" else "unknown", Net.GAME_PORT], 22, Color(0.8, 0.85, 0.9)],
			["", 16, Color.WHITE],
			["[ENTER]  start the game        [ESC]  cancel", 30, Color.WHITE, true],
		])
	else:
		var waiting := Net.is_online() and multiplayer.multiplayer_peer.get_connection_status() == MultiplayerPeer.CONNECTION_CONNECTED
		_screen("JOINING", [
			[_status, 30, Color(0.6, 0.9, 1)],
			["Waiting for the host to start... (%d players)" % n if waiting else "", 30, Color.WHITE, true],
			["", 16, Color.WHITE],
			["[ESC]  cancel", 26, Color(0.85, 0.85, 0.85)],
		])


func _process(delta: float) -> void:
	_blink += delta
	for l in _blinkers:
		if is_instance_valid(l):
			l.modulate.a = 0.35 + 0.65 * absf(sin(_blink * 3.0))
	if _args.has("netlog"):
		_netlog_t -= delta
		if _netlog_t <= 0.0:
			_netlog_t = 2.0
			_print_netlog()


# --- debug helpers ---------------------------------------------------------------------

func _apply_debug_args() -> void:
	var p := level.local_player
	if p == null:
		return
	if _args.has("warp"):
		var c: PackedStringArray = _args["warp"].split(",")
		p.global_position = Vector3(float(c[0]), float(c[1]), float(c[2]))
	if _args.has("yaw"):
		p.rig.yaw = deg_to_rad(float(_args["yaw"]))
	if _args.has("pogo"):
		p.pogo = true
	p.rig.snap()


func _take_shot_later() -> void:
	await get_tree().create_timer(float(_args.get("shotdelay", "5"))).timeout
	await RenderingServer.frame_post_draw
	var img := get_viewport().get_texture().get_image()
	img.save_png(_args["shot"])
	print("SHOT saved ", _args["shot"])
	if not _args.has("selftest") and not _args.has("nettest"):
		get_tree().quit()


func _print_netlog() -> void:
	var players := []
	if level and level.has_node("Players"):
		for p in level.get_node("Players").get_children():
			players.append("%s%s@%s" % [p.name, "*" if p.is_local else "", p.global_position.snapped(Vector3.ONE * 0.1)])
	print("NETLOG me=%d host=%s state=%s players=%s keys=%s score=%d lives=%d lan_hosts=%s" % [Net.my_id(), Net.is_host(), State.keys()[state], players, GameState.keys.keys(), GameState.score, GameState.lives, Net.hosts.keys()])


func _wait(t: float) -> void:
	await get_tree().create_timer(t).timeout


func _selftest() -> void:
	await _wait(1.5)
	var fails := []
	var p := level.local_player
	p.invuln = 9999.0

	# Blaster knocks out a glorb.
	var g: Glorb = level.enemies[0]
	p.global_position = g.global_position + Vector3(0, 0.2, 4)
	p.velocity = Vector3.ZERO
	await _wait(0.1)
	p.face_towards(g.global_position)
	p.fire()
	await _wait(0.8)
	if is_instance_valid(g) and g.alive():
		fails.append("blaster did not knock out a glorb")

	# Three hits take down a sentry.
	var s: Sentry = null
	for e in level.enemies:
		if e is Sentry:
			s = e
			break
	for i in 3:
		level.request("hit", s.idx)
	await _wait(0.3)
	if s.alive():
		fails.append("sentry survived three hits")

	# Collect every keycard and ship part.
	for pk in level.pickups:
		if pk.kind == Pickup.Kind.KEY or pk.kind == Pickup.Kind.PART:
			p.global_position = pk.global_position - Vector3(0, 0.5, 0)
			p.velocity = Vector3.ZERO
			await _wait(0.25)
			if not pk.taken:
				fails.append("could not collect %s" % pk.name)
	if GameState.parts != 4 or GameState.keys.size() != 3:
		fails.append("team state wrong: parts=%d keys=%s" % [GameState.parts, GameState.keys.keys()])

	# Doors open with the keycards.
	for d in level.doors:
		p.global_position = d.global_position + Vector3(0, -2.5, 3.0)
		p.velocity = Vector3.ZERO
		await _wait(0.4)
		if not d.opened:
			fails.append("%s door did not open" % d.key_color)

	# Dying costs a life and respawns at the checkpoint.
	var lives := GameState.lives
	p.die(true)
	await _wait(2.2)
	if GameState.lives != lives - 1 or p.dead:
		fails.append("death/respawn failed (lives %d -> %d, dead=%s)" % [lives, GameState.lives, p.dead])
	p.invuln = 9999.0

	# Board the ship to win.
	p.global_position = level.rocket.to_global(Vector3(0, 0.2, -3))
	p.velocity = Vector3.ZERO
	await _wait(0.6)
	if state != State.WIN:
		fails.append("boarding the rocket did not win")

	print("SELFTEST " + ("PASS" if fails.is_empty() else "FAIL: " + "; ".join(fails)))
	if not _args.has("shot"):
		get_tree().quit(0 if fails.is_empty() else 1)


func _nettest() -> void:
	# Wait until the round has started on this client.
	for i in 60:
		if state == State.PLAYING:
			break
		await _wait(0.25)
	await _wait(1.5)
	var p := level.local_player
	if p == null:
		print("NETTEST FAIL: no round started")
		get_tree().quit(1)
		return
	p.invuln = 9999.0
	var key: Pickup = null
	for pk in level.pickups:
		if pk.kind == Pickup.Kind.KEY and pk.key_color == "red":
			key = pk
	p.global_position = key.global_position - Vector3(0, 0.5, 0)
	p.velocity = Vector3.ZERO
	await _wait(1.5)
	var ok := key.taken and GameState.keys.has("red")
	print("NETTEST " + ("PASS" if ok else "FAIL") + ": red key taken=%s team keys=%s peers=%s" % [key.taken, GameState.keys.keys(), Net.all_ids()])
	if not _args.has("shot"):
		get_tree().quit(0 if ok else 1)
