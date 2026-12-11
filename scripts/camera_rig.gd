class_name CameraRig
extends Node3D
## Third-person orbit camera that follows the local player.

var target: Node3D
var yaw := 0.0
var pitch := -0.32
var sensitivity := 0.0025
var camera: Camera3D

var _arm: SpringArm3D


func _ready() -> void:
	top_level = true
	_arm = SpringArm3D.new()
	_arm.spring_length = 7.0
	_arm.collision_mask = 1
	_arm.margin = 0.3
	var s := SphereShape3D.new()
	s.radius = 0.3
	_arm.shape = s
	add_child(_arm)
	camera = Camera3D.new()
	camera.fov = 70.0
	camera.far = 700.0
	_arm.add_child(camera)
	camera.current = true
	snap()


func snap() -> void:
	if target:
		global_position = target.global_position + Vector3(0, 1.6, 0)
	rotation = Vector3(pitch, yaw, 0.0)


func yaw_basis() -> Basis:
	return Basis(Vector3.UP, yaw)


func _unhandled_input(event: InputEvent) -> void:
	if event is InputEventMouseMotion and Input.mouse_mode == Input.MOUSE_MODE_CAPTURED:
		yaw -= event.relative.x * sensitivity
		pitch = clampf(pitch - event.relative.y * sensitivity, -1.25, 0.45)


func _process(delta: float) -> void:
	yaw += Input.get_axis("cam_right", "cam_left") * 2.4 * delta
	var jx := Input.get_joy_axis(0, JOY_AXIS_RIGHT_X)
	var jy := Input.get_joy_axis(0, JOY_AXIS_RIGHT_Y)
	if absf(jx) > 0.15:
		yaw -= jx * 2.6 * delta
	if absf(jy) > 0.15:
		pitch = clampf(pitch - jy * 1.8 * delta, -1.25, 0.45)
	if target:
		var goal := target.global_position + Vector3(0, 1.6, 0)
		global_position = global_position.lerp(goal, 1.0 - exp(-14.0 * delta))
	rotation = Vector3(pitch, yaw, 0.0)
