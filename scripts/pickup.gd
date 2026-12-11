class_name Pickup
extends Area3D
## Candy, blaster charge, keycard or ship part. The local player asks the host to
## collect it; the host awards it once and tells every peer it is gone.

enum Kind { CANDY, AMMO, KEY, PART }

const CANDY_POINTS := [100, 200, 500, 1000, 5000]
const KEY_COLORS := {"red": Color(1, 0.2, 0.15), "yellow": Color(1, 0.85, 0.1), "green": Color(0.2, 1, 0.3)}
const PART_COLORS := [Color(0.3, 1.0, 0.4), Color(0.3, 0.8, 1.0), Color(1.0, 0.55, 0.15), Color(1.0, 0.3, 0.8)]
const GUMDROP_COLORS := [Color(1, 0.25, 0.3), Color(0.3, 0.9, 0.3), Color(1, 0.6, 0.1), Color(0.6, 0.4, 1.0)]

var kind := Kind.CANDY
var tier := 0
var key_color := "red"
var part_index := 0
var idx := -1
var level: Level
var taken := false

var _visual: Node3D
var _t := 0.0
var _requested := 0.0


static func candy(t: int) -> Pickup:
	var p := Pickup.new()
	p.kind = Kind.CANDY
	p.tier = t
	return p


static func ammo() -> Pickup:
	var p := Pickup.new()
	p.kind = Kind.AMMO
	return p


static func key(c: String) -> Pickup:
	var p := Pickup.new()
	p.kind = Kind.KEY
	p.key_color = c
	return p


static func part(i: int) -> Pickup:
	var p := Pickup.new()
	p.kind = Kind.PART
	p.part_index = i
	return p


func _ready() -> void:
	add_to_group("pickup")
	collision_layer = 8
	collision_mask = 2
	var cs := CollisionShape3D.new()
	var s := SphereShape3D.new()
	s.radius = 0.95 if kind in [Kind.KEY, Kind.PART] else 0.75
	cs.shape = s
	add_child(cs)
	_visual = Kit.pivot(self)
	_t = fmod(position.x * 1.3 + position.z * 0.7, TAU)
	match kind:
		Kind.CANDY:
			_build_candy()
		Kind.AMMO:
			_build_ammo()
		Kind.KEY:
			_build_key()
		Kind.PART:
			_build_part()
	body_entered.connect(_on_body)


func _process(delta: float) -> void:
	_t += delta
	_requested = maxf(_requested - delta, 0.0)
	_visual.rotation.y += delta * 2.0
	_visual.position.y = sin(_t * 2.5) * 0.12


func _on_body(b: Node3D) -> void:
	if taken or _requested > 0.0 or not (b is Player) or not b.is_local or b.dead:
		return
	_requested = 1.0
	level.request("collect", idx)


## Host only: apply the team-wide effect. Returns false if already gone.
func award() -> bool:
	if taken:
		return false
	taken = true
	match kind:
		Kind.CANDY:
			GameState.add_score(CANDY_POINTS[tier])
		Kind.KEY:
			GameState.add_key(key_color)
		Kind.PART:
			GameState.add_part(part_index)
	return true


## Every peer: remove it and give local feedback.
func on_taken(by_me: bool, who: String, silent := false) -> void:
	taken = true
	visible = false
	set_deferred("monitoring", false)
	if silent:
		return
	var pos := global_position + Vector3(0, 0.6, 0)
	match kind:
		Kind.CANDY:
			if by_me:
				Sfx.play("candy")
				Kit.float_text(get_parent(), pos, "+%d" % CANDY_POINTS[tier], Color(1, 0.95, 0.5))
			Kit.burst(get_parent(), pos, Color(1, 0.9, 0.4), 10, 3.0)
		Kind.AMMO:
			if by_me:
				GameState.add_ammo(5)
				Sfx.play("ammo")
				Kit.float_text(get_parent(), pos, "+5 CHARGE", Color(0.5, 1, 1))
			Kit.burst(get_parent(), pos, Color(0.4, 1, 1), 12, 3.0)
		Kind.KEY:
			Sfx.play("key")
			GameState.say("%s found the %s keycard!" % [who, key_color.to_upper()])
			Kit.burst(get_parent(), pos, KEY_COLORS[key_color], 24, 5.0)
		Kind.PART:
			Sfx.play("part")
			GameState.say("%s found the %s!  (%d/4 ship parts)" % [who, GameState.PART_NAMES[part_index], GameState.parts])
			Kit.burst(get_parent(), pos, PART_COLORS[part_index], 40, 7.0)


func _build_candy() -> void:
	var v := _visual
	match tier:
		0:
			var c: Color = GUMDROP_COLORS[int(absf(position.x * 7.0 + position.z * 3.0)) % GUMDROP_COLORS.size()]
			Kit.mi(v, Kit.cyl(0.1, 0.24, 0.3), Kit.col(c, 0.2), Vector3(0, 0, 0))
			Kit.mi(v, Kit.sphere(0.1), Kit.col(c, 0.2), Vector3(0, 0.15, 0))
		1:
			Kit.mi(v, Kit.cyl(0.16, 0.16, 0.42), Kit.col(Color(0.9, 0.12, 0.12), 0.3, 0.4))
			Kit.mi(v, Kit.cyl(0.165, 0.165, 0.1), Kit.col(Color(0.95, 0.95, 0.95), 0.3))
			for y in [-0.21, 0.21]:
				Kit.mi(v, Kit.cyl(0.14, 0.14, 0.03), Kit.col(Color(0.75, 0.77, 0.8), 0.2, 0.9), Vector3(0, y, 0))
		2:
			var disc := Kit.pivot(v, Vector3(0, 0.15, 0), Vector3(PI / 2, 0, 0))
			Kit.mi(disc, Kit.cyl(0.28, 0.28, 0.08), Kit.col(Color(1, 0.35, 0.6), 0.3))
			Kit.mi(disc, Kit.torus(0.1, 0.15), Kit.col(Color(1, 1, 1), 0.3), Vector3.ZERO, Vector3.ZERO, Vector3(1, 0.7, 1))
			Kit.mi(disc, Kit.torus(0.19, 0.24), Kit.col(Color(1, 0.9, 0.2), 0.3), Vector3.ZERO, Vector3.ZERO, Vector3(1, 0.7, 1))
			Kit.mi(v, Kit.cyl(0.025, 0.025, 0.5), Kit.col(Color(0.95, 0.95, 0.9)), Vector3(0, -0.3, 0))
		3:
			var d := Kit.pivot(v, Vector3.ZERO, Vector3(-1.0, 0, 0))
			Kit.mi(d, Kit.torus(0.12, 0.32), Kit.col(Color(0.8, 0.5, 0.2), 0.7))
			Kit.mi(d, Kit.torus(0.13, 0.31), Kit.col(Color(1, 0.45, 0.75), 0.3), Vector3(0, 0.04, 0), Vector3.ZERO, Vector3(1, 0.7, 1))
		_:
			var gold := Kit.glow(Color(1, 0.8, 0.2), 1.5)
			Kit.mi(v, Kit.cyl(0.0, 0.38, 0.45, 5), gold, Vector3(0, 0.225, 0))
			Kit.mi(v, Kit.cyl(0.38, 0.0, 0.45, 5), gold, Vector3(0, -0.225, 0))
			Kit.light(v, Color(1, 0.8, 0.3), 4.0, 1.5)


func _build_ammo() -> void:
	var spr := Sprite3D.new()
	var tex: Texture2D = load("res://assets/ui/raygun.png")
	spr.texture = tex
	spr.pixel_size = 1.0 / tex.get_width()
	spr.billboard = BaseMaterial3D.BILLBOARD_ENABLED
	spr.alpha_cut = SpriteBase3D.ALPHA_CUT_DISCARD
	spr.shaded = false
	spr.texture_filter = BaseMaterial3D.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS
	spr.position.y = 0.1
	add_child(spr)
	Kit.mi(_visual, Kit.torus(0.42, 0.5), Kit.glow(Color(0.3, 0.9, 1.0), 2.5), Vector3(0, -0.45, 0))
	spr.reparent(_visual)


func _build_key() -> void:
	var c: Color = KEY_COLORS[key_color]
	Kit.mi(_visual, Kit.box(Vector3(0.6, 0.4, 0.05)), Kit.glow(c, 1.3))
	Kit.mi(_visual, Kit.box(Vector3(0.56, 0.07, 0.06)), Kit.col(Color(0.1, 0.1, 0.1)), Vector3(0, 0.1, 0))
	Kit.mi(_visual, Kit.box(Vector3(0.12, 0.1, 0.07)), Kit.col(Color(1, 0.85, 0.3), 0.2, 1.0), Vector3(-0.16, -0.06, 0))
	Kit.light(self, c, 5.0, 2.0, Vector3(0, 0.3, 0))
	_beacon(c, 6.0)


func _build_part() -> void:
	var c: Color = PART_COLORS[part_index]
	var v := Kit.pivot(_visual)
	v.scale = Vector3.ONE * 1.3
	var metal := Kit.col(Color(0.75, 0.77, 0.82), 0.25, 0.9)
	var dark := Kit.col(Color(0.15, 0.15, 0.18), 0.4, 0.6)
	match part_index:
		0:  # Power Cell
			Kit.mi(v, Kit.cyl(0.2, 0.2, 0.55), metal)
			Kit.mi(v, Kit.cyl(0.21, 0.21, 0.18), Kit.glow(c, 3.0))
			Kit.mi(v, Kit.cyl(0.08, 0.08, 0.12), dark, Vector3(0, 0.33, 0))
		1:  # Nav Chip
			var chip := Kit.pivot(v, Vector3.ZERO, Vector3(PI / 2, 0, 0))
			Kit.mi(chip, Kit.box(Vector3(0.55, 0.06, 0.55)), Kit.col(Color(0.1, 0.35, 0.15), 0.5))
			Kit.mi(chip, Kit.box(Vector3(0.25, 0.08, 0.25)), Kit.glow(c, 3.0))
			for i in 5:
				for s in [-1.0, 1.0]:
					Kit.mi(chip, Kit.box(Vector3(0.04, 0.03, 0.1)), Kit.col(Color(1, 0.8, 0.3), 0.2, 1.0), Vector3(-0.2 + i * 0.1, 0, s * 0.3))
		2:  # Thruster Coil
			for i in 4:
				Kit.mi(v, Kit.torus(0.14, 0.24), Kit.col(Color(0.85, 0.45, 0.2), 0.3, 0.9), Vector3(0, -0.2 + i * 0.13, 0))
			Kit.mi(v, Kit.cyl(0.1, 0.1, 0.6), Kit.glow(c, 3.0))
		_:  # Fuel Canister
			Kit.mi(v, Kit.cap(0.2, 0.7), Kit.col(Color(0.9, 0.9, 0.95), 0.3, 0.5))
			for y in [-0.12, 0.12]:
				Kit.mi(v, Kit.cyl(0.205, 0.205, 0.06), Kit.glow(c, 3.0), Vector3(0, y, 0))
			Kit.mi(v, Kit.cyl(0.05, 0.05, 0.15), dark, Vector3(0, 0.4, 0))
	Kit.light(self, c, 6.0, 2.5, Vector3(0, 0.4, 0))
	_beacon(c, 14.0)


func _beacon(c: Color, height: float) -> void:
	var b := Kit.mi(self, Kit.cyl(0.45, 0.45, height, 16), Kit.beam(c), Vector3(0, height * 0.5, 0))
	b.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
