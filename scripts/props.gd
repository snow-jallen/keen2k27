class_name Props
extends RefCounted
## Builders for small level props that do not need their own script.


## Acid pool: glowing animated surface plus a kill volume for the local player.
static func acid(level: Level, center: Vector3, size: Vector2) -> void:
	var mesh := PlaneMesh.new()
	mesh.size = size
	mesh.subdivide_width = 48
	mesh.subdivide_depth = 36
	var mat := ShaderMaterial.new()
	var sh := Shader.new()
	sh.code = """
shader_type spatial;
uniform vec3 base_col = vec3(0.3, 1.0, 0.15);
void vertex() {
	VERTEX.y += sin(VERTEX.x * 0.8 + TIME * 2.0) * 0.05 + cos(VERTEX.z * 0.6 + TIME * 1.5) * 0.05;
}
void fragment() {
	vec2 uv = UV * 14.0;
	float t = TIME;
	float w = sin(uv.x * 1.7 + t * 1.3) * cos(uv.y * 1.3 - t * 0.9) + 0.5 * sin((uv.x + uv.y) * 2.3 + t * 2.0);
	ALBEDO = base_col * 0.25;
	EMISSION = base_col * (1.0 + 0.6 * w);
	ROUGHNESS = 0.12;
	SPECULAR = 0.8;
}
"""
	mat.shader = sh
	var mi := Kit.mi(level, mesh, mat, center)
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	for i in 3:
		var z := center.z - size.y * 0.5 + size.y * (i + 0.5) / 3.0
		Kit.light(level, Color(0.4, 1.0, 0.2), 14.0, 1.6, Vector3(center.x, center.y + 1.5, z))
	var area := Area3D.new()
	area.collision_layer = 8
	area.collision_mask = 2 | 4
	area.position = center + Vector3(0, -0.6, 0)
	var cs := CollisionShape3D.new()
	var b := BoxShape3D.new()
	b.size = Vector3(size.x, 1.4, size.y)
	cs.shape = b
	area.add_child(cs)
	level.add_child(area)
	area.body_entered.connect(func(body: Node3D) -> void:
		if body is Player and body.is_local:
			body.die(true, "acid")
		elif body is Glorb and level.multiplayer.is_server():
			body.apply_hit()
	)


## Invisible trigger that shows a hint once for the local player.
static func hint(level: Level, center: Vector3, size: Vector3, text: String) -> void:
	var area := Area3D.new()
	area.collision_layer = 8
	area.collision_mask = 2
	area.position = center
	var cs := CollisionShape3D.new()
	var b := BoxShape3D.new()
	b.size = size
	cs.shape = b
	area.add_child(cs)
	level.add_child(area)
	var shown := [false]
	area.body_entered.connect(func(body: Node3D) -> void:
		if not shown[0] and body is Player and body.is_local:
			shown[0] = true
			GameState.say(text)
	)


## Checkpoint gate across the canyon: updates the local player's respawn point.
static func checkpoint(level: Level, pos: Vector3) -> void:
	var area := Area3D.new()
	area.collision_layer = 8
	area.collision_mask = 2
	area.position = pos
	var cs := CollisionShape3D.new()
	var b := BoxShape3D.new()
	b.size = Vector3(48, 8, 2)
	cs.shape = b
	cs.position.y = 3.0
	area.add_child(cs)
	level.add_child(area)
	var metal := Kit.col(Color(0.6, 0.62, 0.68), 0.3, 0.9)
	var flag_mat := StandardMaterial3D.new()
	flag_mat.albedo_color = Color(1, 0.3, 0.2)
	flag_mat.emission_enabled = true
	flag_mat.emission = Color(1, 0.3, 0.2)
	flag_mat.emission_energy_multiplier = 1.0
	for side in [-1.0, 1.0]:
		Kit.mi(area, Kit.cyl(0.08, 0.1, 3.2), metal, Vector3(side * 5.0, 1.6, 0))
		Kit.mi(area, Kit.box(Vector3(1.1, 0.6, 0.05)), flag_mat, Vector3(side * 5.0 + 0.55, 2.85, 0))
		Kit.mi(area, Kit.torus(0.5, 0.7), Kit.glow(Color(0.4, 0.9, 1.0), 1.5), Vector3(side * 5.0, 0.05, 0))
	var reached := [false]
	area.body_entered.connect(func(body: Node3D) -> void:
		if reached[0] or not (body is Player) or not body.is_local:
			return
		reached[0] = true
		GameState.checkpoint = pos + Vector3(0, 0.2, 0)
		flag_mat.albedo_color = Color(0.2, 1, 0.3)
		flag_mat.emission = Color(0.2, 1, 0.3)
		Sfx.play("checkpoint")
		GameState.say("Checkpoint!")
	)
