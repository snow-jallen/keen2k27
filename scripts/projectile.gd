class_name Projectile
extends Node3D
## Blaster bolt. Every peer simulates every bolt for visuals; only the shooter's
## copy of a player bolt damages enemies, and enemy bolts only hurt the local player.

var velocity := Vector3.ZERO
var from_player := true
var authoritative := false

var _life := 2.5
var _color := Color.WHITE


func _ready() -> void:
	_color = Color(0.35, 0.95, 1.0) if from_player else Color(1.0, 0.25, 0.12)
	var core := Kit.mi(self, Kit.sphere(0.13, -1.0, 12), Kit.glow(_color, 6.0))
	core.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var trail := Kit.mi(self, Kit.cap(0.07, 0.9), Kit.glow(_color, 2.5), Vector3(0, 0, 0.4), Vector3(PI / 2, 0, 0))
	trail.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	Kit.light(self, _color, 4.0, 2.0)
	_orient()


func _physics_process(delta: float) -> void:
	_life -= delta
	if _life <= 0.0:
		queue_free()
		return
	var from := global_position
	var to := from + velocity * delta
	var mask := (1 | 4) if from_player else (1 | 2)
	var q := PhysicsRayQueryParameters3D.create(from, to, mask)
	var hit := get_world_3d().direct_space_state.intersect_ray(q)
	if hit.is_empty() and from_player:
		hit = _near_enemy(to)
	if not hit.is_empty():
		_impact(hit["collider"], hit["position"])
		return
	global_position = to
	_orient()


func _orient() -> void:
	if velocity.length_squared() < 0.01 or not is_inside_tree():
		return
	var up := Vector3.UP if absf(velocity.normalized().y) < 0.98 else Vector3.RIGHT
	look_at(global_position + velocity, up)


func _near_enemy(p: Vector3) -> Dictionary:
	for e in get_tree().get_nodes_in_group("enemy"):
		if e.alive() and e.aim_point().distance_to(p) < 0.8:
			return {"collider": e, "position": p}
	return {}


func _impact(c, pos: Vector3) -> void:
	if c != null and is_instance_valid(c):
		if from_player and authoritative and c.is_in_group("enemy") and c.alive():
			c.level.request("hit", c.idx)
		elif not from_player and c is Player:
			c.hit_by_shot(self)
	Kit.burst(get_parent(), pos, _color, 12, 4.0)
	queue_free()
