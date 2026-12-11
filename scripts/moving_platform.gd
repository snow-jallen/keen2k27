class_name MovingPlatform
extends AnimatableBody3D
## Tech platform that eases back and forth between two points. Motion is driven
## by a shared clock so every peer sees it in roughly the same place.

var level: Level
var point_a := Vector3.ZERO
var point_b := Vector3.ZERO
var period := 6.0
var size := Vector3(3.5, 0.5, 3.5)


func _ready() -> void:
	sync_to_physics = true
	collision_layer = 1
	collision_mask = 0
	var cs := CollisionShape3D.new()
	var b := BoxShape3D.new()
	b.size = size
	cs.shape = b
	add_child(cs)
	var metal := Kit.col(Color(0.33, 0.35, 0.4), 0.45, 0.8)
	var trim := Kit.col(Color(0.95, 0.7, 0.1), 0.4, 0.5)
	Kit.mi(self, Kit.box(size), metal)
	for sx in [-1.0, 1.0]:
		for sz in [-1.0, 1.0]:
			Kit.mi(self, Kit.box(Vector3(0.5, size.y + 0.04, 0.5)), trim, Vector3(sx * (size.x * 0.5 - 0.25), 0, sz * (size.z * 0.5 - 0.25)))
	for sz in [-1.0, 1.0]:
		Kit.mi(self, Kit.box(Vector3(size.x * 0.6, 0.08, 0.1)), Kit.glow(Color(0.3, 1.0, 0.4), 3.0), Vector3(0, -0.1, sz * (size.z * 0.5 + 0.01)))
	global_position = point_a


func _physics_process(_delta: float) -> void:
	var t := level.net_time() if level else Time.get_ticks_msec() / 1000.0
	var k := (1.0 - cos(t / period * TAU)) * 0.5
	global_position = point_a.lerp(point_b, k)
