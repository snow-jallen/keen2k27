class_name Hud
extends CanvasLayer
## In-game heads-up display: lives, score, keycards, blaster charge, pogo state,
## ship parts and centre-screen messages.

var player: Player

var _font: SystemFont
var _lives: Label
var _score: Label
var _ammo: Label
var _ammo_cells: Array[ColorRect] = []
var _keys := {}
var _parts: Label
var _parts_list: Label
var _pogo_icon: TextureRect
var _pogo_label: Label
var _online: Label
var _msg: Label
var _msg_t := 0.0
var _help: Label
var _help_t := 0.0


func _ready() -> void:
	layer = 5
	_font = SystemFont.new()
	_font.font_names = PackedStringArray(["Bahnschrift", "Segoe UI", "Arial"])
	_font.font_weight = 700
	var root := Control.new()
	root.set_anchors_preset(Control.PRESET_FULL_RECT)
	root.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(root)

	# Top-left: lives, score, keycards.
	var tl := _panel()
	_anchor(tl, false, false)
	root.add_child(tl)
	var tlv := VBoxContainer.new()
	tl.add_child(tlv)
	_lives = label("LIVES x 3", 30)
	_score = label("SCORE 0", 30, Color(1, 0.95, 0.6))
	tlv.add_child(_lives)
	tlv.add_child(_score)
	var kh := HBoxContainer.new()
	kh.add_theme_constant_override("separation", 8)
	kh.add_child(label("KEYCARDS", 20, Color(0.8, 0.9, 1)))
	for c in ["red", "yellow", "green"]:
		var r := ColorRect.new()
		r.custom_minimum_size = Vector2(34, 22)
		r.color = Pickup.KEY_COLORS[c]
		kh.add_child(r)
		_keys[c] = r
	tlv.add_child(kh)

	# Top-right: blaster and pogo.
	var tr := _panel()
	_anchor(tr, true, false)
	root.add_child(tr)
	var trv := VBoxContainer.new()
	tr.add_child(trv)
	var gh := HBoxContainer.new()
	gh.add_theme_constant_override("separation", 10)
	var gun := TextureRect.new()
	gun.texture = load("res://assets/ui/raygun.png")
	gun.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	gun.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	gun.custom_minimum_size = Vector2(84, 52)
	gh.add_child(gun)
	_ammo = label("BLASTER 05", 28)
	gh.add_child(_ammo)
	trv.add_child(gh)
	var cells := HBoxContainer.new()
	cells.add_theme_constant_override("separation", 4)
	for i in 10:
		var r := ColorRect.new()
		r.custom_minimum_size = Vector2(20, 10)
		cells.add_child(r)
		_ammo_cells.append(r)
	trv.add_child(cells)
	var ph := HBoxContainer.new()
	ph.add_theme_constant_override("separation", 10)
	_pogo_icon = TextureRect.new()
	_pogo_icon.texture = load("res://assets/ui/pogo.png")
	_pogo_icon.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	_pogo_icon.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	_pogo_icon.custom_minimum_size = Vector2(36, 52)
	ph.add_child(_pogo_icon)
	_pogo_label = label("POGO  [SHIFT]", 22)
	ph.add_child(_pogo_label)
	trv.add_child(ph)

	# Bottom-right: ship parts.
	var br := _panel()
	_anchor(br, true, true)
	root.add_child(br)
	var brv := VBoxContainer.new()
	br.add_child(brv)
	_parts = label("SHIP PARTS 0/4", 28, Color(0.6, 1, 0.7))
	_parts_list = label("", 16, Color(0.85, 0.9, 1))
	brv.add_child(_parts)
	brv.add_child(_parts_list)

	# Top-centre: online status.
	_online = label("", 20, Color(0.6, 0.9, 1))
	_online.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	_online.set_anchors_preset(Control.PRESET_CENTER_TOP)
	_online.offset_top = 20
	_online.grow_horizontal = Control.GROW_DIRECTION_BOTH
	root.add_child(_online)

	# Centre message.
	_msg = label("", 34)
	_msg.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	_msg.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_msg.anchor_left = 0.15
	_msg.anchor_right = 0.85
	_msg.anchor_top = 0.24
	_msg.anchor_bottom = 0.24
	root.add_child(_msg)

	# Bottom-left: controls help.
	_help = label("WASD move · MOUSE / Q E camera · SPACE jump · SHIFT pogo (hold SPACE = super bounce) · CLICK / F fire · ESC menu", 18, Color(0.9, 0.9, 0.9))
	_help.anchor_top = 1.0
	_help.anchor_bottom = 1.0
	_help.offset_left = 20
	_help.offset_top = -44
	root.add_child(_help)

	GameState.changed.connect(refresh)
	GameState.message.connect(show_message)
	refresh()


func start_round() -> void:
	_help_t = 16.0
	_msg_t = 0.0
	refresh()


func label(text: String, size: int, c := Color.WHITE) -> Label:
	var l := Label.new()
	l.text = text
	l.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var ls := LabelSettings.new()
	ls.font = _font
	ls.font_size = size
	ls.font_color = c
	ls.outline_size = 7
	ls.outline_color = Color(0, 0, 0, 0.85)
	ls.shadow_size = 3
	ls.shadow_color = Color(0, 0, 0, 0.45)
	ls.shadow_offset = Vector2(2, 2)
	l.label_settings = ls
	return l


func _panel() -> PanelContainer:
	var p := PanelContainer.new()
	p.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var sb := StyleBoxFlat.new()
	sb.bg_color = Color(0.05, 0.08, 0.16, 0.72)
	sb.border_color = Color(0.3, 0.8, 1.0, 0.8)
	sb.set_border_width_all(2)
	sb.set_corner_radius_all(10)
	sb.set_content_margin_all(14)
	sb.skew = Vector2(-0.08, 0)
	p.add_theme_stylebox_override("panel", sb)
	return p


func _anchor(c: Control, right: bool, bottom: bool) -> void:
	var m := 20.0
	c.anchor_left = 1.0 if right else 0.0
	c.anchor_right = c.anchor_left
	c.anchor_top = 1.0 if bottom else 0.0
	c.anchor_bottom = c.anchor_top
	c.grow_horizontal = Control.GROW_DIRECTION_BEGIN if right else Control.GROW_DIRECTION_END
	c.grow_vertical = Control.GROW_DIRECTION_BEGIN if bottom else Control.GROW_DIRECTION_END
	c.offset_left = -m if right else m
	c.offset_right = c.offset_left
	c.offset_top = -m if bottom else m
	c.offset_bottom = c.offset_top


func refresh() -> void:
	if _lives == null:
		return
	_lives.text = "LIVES x %d" % maxi(GameState.lives, 0)
	_score.text = "SCORE %s" % _commas(GameState.score)
	_ammo.text = "BLASTER %02d" % GameState.ammo
	for i in _ammo_cells.size():
		_ammo_cells[i].color = Color(0.3, 0.9, 1.0) if i < GameState.ammo else Color(0.15, 0.2, 0.3, 0.8)
	for c in _keys:
		_keys[c].modulate = Color(1, 1, 1, 1) if GameState.keys.has(c) else Color(1, 1, 1, 0.15)
	_parts.text = "SHIP PARTS %d/4" % GameState.parts
	var lines := []
	for i in GameState.PART_NAMES.size():
		lines.append(("[x] " if GameState.parts_found[i] else "[ ] ") + GameState.PART_NAMES[i])
	_parts_list.text = "\n".join(lines)


func show_message(text: String) -> void:
	_msg.text = text
	_msg_t = 4.0


func _process(delta: float) -> void:
	_msg_t -= delta
	_msg.modulate.a = clampf(_msg_t, 0.0, 1.0)
	_help_t -= delta
	_help.modulate.a = clampf(_help_t / 2.0, 0.0, 1.0)
	var pogo := player != null and is_instance_valid(player) and player.pogo
	_pogo_icon.modulate = Color(1, 1, 1, 1) if pogo else Color(1, 1, 1, 0.3)
	_pogo_label.modulate = Color(1, 0.9, 0.3) if pogo else Color(1, 1, 1, 0.5)
	_pogo_label.text = "POGO ON" if pogo else "POGO  [SHIFT]"
	if Net.is_online():
		var n := Net.all_ids().size()
		_online.text = "LAN %s · %d player%s · you are P%d" % ["HOST" if Net.is_host() else "CLIENT", n, "" if n == 1 else "s", Net.player_index(Net.my_id()) + 1]
	else:
		_online.text = ""


static func _commas(n: int) -> String:
	var s := str(n)
	var out := ""
	while s.length() > 3:
		out = "," + s.substr(s.length() - 3) + out
		s = s.substr(0, s.length() - 3)
	return s + out
