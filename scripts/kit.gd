class_name Kit
extends RefCounted
## Helpers for building materials, meshes and small effects from code.

static var _mat_cache := {}


static func tri(path: String, uv_scale: float, tint := Color.WHITE) -> StandardMaterial3D:
	var key := "tri|%s|%s|%s" % [path, uv_scale, tint]
	if _mat_cache.has(key):
		return _mat_cache[key]
	var m := StandardMaterial3D.new()
	m.albedo_texture = load(path)
	m.albedo_color = tint
	m.uv1_triplanar = true
	m.uv1_world_triplanar = true
	m.uv1_triplanar_sharpness = 4.0
	m.uv1_scale = Vector3.ONE * uv_scale
	m.roughness = 0.95
	m.texture_filter = BaseMaterial3D.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS_ANISOTROPIC
	_mat_cache[key] = m
	return m


static func col(c: Color, rough := 0.6, metal := 0.0) -> StandardMaterial3D:
	var key := "col|%s|%s|%s" % [c, rough, metal]
	if _mat_cache.has(key):
		return _mat_cache[key]
	var m := StandardMaterial3D.new()
	m.albedo_color = c
	m.roughness = rough
	m.metallic = metal
	_mat_cache[key] = m
	return m


static func glow(c: Color, energy := 2.0) -> StandardMaterial3D:
	var key := "glow|%s|%s" % [c, energy]
	if _mat_cache.has(key):
		return _mat_cache[key]
	var m := StandardMaterial3D.new()
	m.albedo_color = c
	m.emission_enabled = true
	m.emission = c
	m.emission_energy_multiplier = energy
	m.roughness = 0.3
	_mat_cache[key] = m
	return m


static func glass(c: Color) -> StandardMaterial3D:
	var key := "glass|%s" % [c]
	if _mat_cache.has(key):
		return _mat_cache[key]
	var m := StandardMaterial3D.new()
	m.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	m.albedo_color = c
	m.roughness = 0.05
	m.metallic = 0.2
	m.metallic_specular = 1.0
	m.rim_enabled = true
	m.rim = 0.6
	_mat_cache[key] = m
	return m


static func beam(c: Color) -> StandardMaterial3D:
	var key := "beam|%s" % [c]
	if _mat_cache.has(key):
		return _mat_cache[key]
	var m := StandardMaterial3D.new()
	m.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	m.blend_mode = BaseMaterial3D.BLEND_MODE_ADD
	m.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	m.cull_mode = BaseMaterial3D.CULL_DISABLED
	m.albedo_color = Color(c, 0.18)
	_mat_cache[key] = m
	return m


static func crystal(c: Color) -> StandardMaterial3D:
	var key := "crystal|%s" % [c]
	if _mat_cache.has(key):
		return _mat_cache[key]
	var m := StandardMaterial3D.new()
	m.albedo_color = c.lightened(0.2)
	m.emission_enabled = true
	m.emission = c
	m.emission_energy_multiplier = 1.6
	m.roughness = 0.08
	m.metallic = 0.3
	_mat_cache[key] = m
	return m


static func mi(parent: Node, mesh: Mesh, mat: Material, pos := Vector3.ZERO, rot := Vector3.ZERO, scl := Vector3.ONE) -> MeshInstance3D:
	var m := MeshInstance3D.new()
	m.mesh = mesh
	m.material_override = mat
	m.position = pos
	m.rotation = rot
	m.scale = scl
	parent.add_child(m)
	return m


static func pivot(parent: Node, pos := Vector3.ZERO, rot := Vector3.ZERO) -> Node3D:
	var n := Node3D.new()
	n.position = pos
	n.rotation = rot
	parent.add_child(n)
	return n


static func sphere(r: float, h := -1.0, seg := 24) -> SphereMesh:
	var m := SphereMesh.new()
	m.radius = r
	m.height = h if h > 0.0 else r * 2.0
	m.radial_segments = seg
	m.rings = maxi(seg / 2, 4)
	return m


static func box(size: Vector3) -> BoxMesh:
	var m := BoxMesh.new()
	m.size = size
	return m


static func cyl(top_r: float, bottom_r: float, h: float, seg := 16) -> CylinderMesh:
	var m := CylinderMesh.new()
	m.top_radius = top_r
	m.bottom_radius = bottom_r
	m.height = h
	m.radial_segments = seg
	m.rings = 1
	return m


static func cap(r: float, h: float) -> CapsuleMesh:
	var m := CapsuleMesh.new()
	m.radius = r
	m.height = maxf(h, r * 2.0)
	m.radial_segments = 16
	m.rings = 6
	return m


static func torus(inner: float, outer: float) -> TorusMesh:
	var m := TorusMesh.new()
	m.inner_radius = inner
	m.outer_radius = outer
	m.rings = 24
	m.ring_segments = 10
	return m


static func light(parent: Node, c: Color, rng := 5.0, energy := 1.5, pos := Vector3.ZERO) -> OmniLight3D:
	var l := OmniLight3D.new()
	l.light_color = c
	l.omni_range = rng
	l.light_energy = energy
	l.position = pos
	parent.add_child(l)
	return l


static func burst(parent: Node, pos: Vector3, c: Color, amount := 20, speed := 6.0, size := 0.07, life := 0.6) -> void:
	if parent == null or not parent.is_inside_tree():
		return
	var p := CPUParticles3D.new()
	p.mesh = sphere(size, -1.0, 6)
	p.material_override = glow(c, 4.0)
	p.amount = amount
	p.one_shot = true
	p.explosiveness = 1.0
	p.lifetime = life
	p.direction = Vector3.UP
	p.spread = 180.0
	p.initial_velocity_min = speed * 0.4
	p.initial_velocity_max = speed
	p.gravity = Vector3(0, -12, 0)
	p.scale_amount_min = 0.5
	p.scale_amount_max = 1.2
	parent.add_child(p)
	p.global_position = pos
	p.emitting = true
	parent.get_tree().create_timer(life + 0.6).timeout.connect(p.queue_free)


static func float_text(parent: Node, pos: Vector3, text: String, c := Color.WHITE, size := 56) -> void:
	if parent == null or not parent.is_inside_tree():
		return
	var l := Label3D.new()
	l.text = text
	l.billboard = BaseMaterial3D.BILLBOARD_ENABLED
	l.font_size = size
	l.outline_size = 14
	l.modulate = c
	l.outline_modulate = Color(0, 0, 0, 0.85)
	l.pixel_size = 0.01
	l.no_depth_test = true
	parent.add_child(l)
	l.global_position = pos
	var tw := l.create_tween()
	tw.set_parallel(true)
	tw.tween_property(l, "global_position", pos + Vector3(0, 1.6, 0), 1.1)
	tw.tween_property(l, "modulate:a", 0.0, 0.7).set_delay(0.4)
	tw.tween_property(l, "outline_modulate:a", 0.0, 0.7).set_delay(0.4)
	tw.chain().tween_callback(l.queue_free)
