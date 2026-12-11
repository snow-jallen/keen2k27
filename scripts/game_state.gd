extends Node
## Run state. Score, lives, keycards and ship parts are team-wide and owned by the
## host (mirrored to clients); ammo and checkpoint are per-player and stay local.

signal changed
signal message(text: String)

const PART_NAMES := ["Power Cell", "Nav Chip", "Thruster Coil", "Fuel Canister"]
const EXTRA_LIFE_EVERY := 20000
const START_LIVES := 3
const START_AMMO := 5

var score := 0
var lives := START_LIVES
var ammo := START_AMMO
var keys := {}
var parts_found := [false, false, false, false]
var checkpoint := Vector3.ZERO
var _next_life := EXTRA_LIFE_EVERY

var parts: int:
	get:
		return parts_found.count(true)


func reset(spawn: Vector3) -> void:
	score = 0
	lives = START_LIVES
	ammo = START_AMMO
	keys = {}
	parts_found = [false, false, false, false]
	checkpoint = spawn
	_next_life = EXTRA_LIFE_EVERY
	changed.emit()


func add_score(points: int) -> void:
	score += points
	while score >= _next_life:
		_next_life += EXTRA_LIFE_EVERY
		lives += 1
		Sfx.play("life")
		say("EXTRA LIFE!")
	changed.emit()


func add_ammo(n: int) -> void:
	ammo = mini(ammo + n, 99)
	changed.emit()


func use_ammo() -> bool:
	if ammo <= 0:
		return false
	ammo -= 1
	changed.emit()
	return true


func add_key(color: String) -> void:
	keys[color] = true
	changed.emit()


func add_part(i: int) -> void:
	parts_found[i] = true
	changed.emit()


func missing_parts() -> Array:
	var out := []
	for i in PART_NAMES.size():
		if not parts_found[i]:
			out.append(PART_NAMES[i])
	return out


func say(text: String) -> void:
	message.emit(text)


## Team state as sent from host to clients.
func to_array() -> Array:
	return [score, lives, keys.keys(), parts_found.duplicate()]


func apply_array(a: Array) -> void:
	score = a[0]
	lives = a[1]
	keys = {}
	for k in a[2]:
		keys[k] = true
	parts_found = a[3].duplicate()
	changed.emit()
