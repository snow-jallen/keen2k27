using Godot;

namespace PogoPatrol;

/// <summary>Builders for small level props that do not need their own script.</summary>
public static class Props
{
	// Two scrolling layers of the acid texture cut from the gameplay concept, made to glow.
	const string AcidShader = @"
shader_type spatial;
uniform sampler2D tex : source_color, filter_linear_mipmap, repeat_enable;
uniform vec2 tiling = vec2(8.0, 6.0);
void vertex() {
	VERTEX.y += sin(VERTEX.x * 0.8 + TIME * 2.0) * 0.05 + cos(VERTEX.z * 0.6 + TIME * 1.5) * 0.05;
}
void fragment() {
	vec2 uv = UV * tiling;
	float t = TIME;
	vec3 a = texture(tex, uv + vec2(t * 0.020, t * 0.012)).rgb;
	vec3 b = texture(tex, uv * 1.37 + vec2(-t * 0.015, t * 0.021)).rgb;
	vec3 c = mix(a, b, 0.45);
	float pulse = 0.85 + 0.15 * sin(t * 1.7 + uv.x * 0.9 + uv.y * 0.6);
	ALBEDO = c * 0.4;
	EMISSION = c * c * 2.2 * pulse + vec3(0.05, 0.22, 0.0);
	ROUGHNESS = 0.1;
	SPECULAR = 0.8;
}
";

	static Area3D Trigger(Level level, Vector3 pos, Vector3 size, Vector3? offset = null, uint mask = 2)
	{
		var area = new Area3D { CollisionLayer = 8, CollisionMask = mask, Position = pos };
		area.AddChild(new CollisionShape3D
		{
			Shape = new BoxShape3D { Size = size },
			Position = offset ?? Vector3.Zero,
		});
		level.AddChild(area);
		return area;
	}

	/// <summary>Acid pool: glowing animated surface plus a kill volume for the local player.</summary>
	public static void Acid(Level level, Vector3 center, Vector2 size)
	{
		var mesh = new PlaneMesh { Size = size, SubdivideWidth = 48, SubdivideDepth = 36 };
		var mat = new ShaderMaterial { Shader = new Shader { Code = AcidShader } };
		mat.SetShaderParameter("tex", GD.Load<Texture2D>("res://assets/textures/acid.png"));
		mat.SetShaderParameter("tiling", size / 6f);
		var mi = Kit.Mi(level, mesh, mat, center);
		mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		var bubbles = new CpuParticles3D
		{
			Mesh = Kit.Sphere(0.12f, -1f, 8),
			MaterialOverride = Kit.Glow(new Color(0.55f, 1f, 0.3f), 2.5f),
			Amount = 60,
			Lifetime = 1.6f,
			EmissionShape = CpuParticles3D.EmissionShapeEnum.Box,
			EmissionBoxExtents = new Vector3(size.X * 0.5f, 0.05f, size.Y * 0.5f),
			Direction = Vector3.Up,
			Spread = 15f,
			InitialVelocityMin = 0.3f,
			InitialVelocityMax = 0.9f,
			Gravity = new Vector3(0, -0.6f, 0),
			ScaleAmountMin = 0.4f,
			ScaleAmountMax = 1.4f,
			Position = center,
		};
		level.AddChild(bubbles);
		for (int i = 0; i < 3; i++)
		{
			float z = center.Z - size.Y * 0.5f + size.Y * (i + 0.5f) / 3f;
			Kit.Light(level, new Color(0.4f, 1f, 0.2f), 14f, 1.6f, new Vector3(center.X, center.Y + 1.5f, z));
		}
		var area = Trigger(level, center + new Vector3(0, -0.6f, 0), new Vector3(size.X, 1.4f, size.Y), null, 2 | 4);
		area.BodyEntered += body =>
		{
			if (body is Player p && p.IsLocal)
				p.Die(true, "acid");
			else if (body is Glorb g && level.Multiplayer.IsServer())
				g.ApplyHit();
		};
	}

	/// <summary>Invisible trigger that shows a hint once for the local player.</summary>
	public static void Hint(Level level, Vector3 center, Vector3 size, string text)
	{
		bool shown = false;
		Trigger(level, center, size).BodyEntered += body =>
		{
			if (!shown && body is Player p && p.IsLocal)
			{
				shown = true;
				GameState.I.Say(text);
			}
		};
	}

	/// <summary>Checkpoint gate across the canyon: updates the local player's respawn point.</summary>
	public static void Checkpoint(Level level, Vector3 pos)
	{
		var area = Trigger(level, pos, new Vector3(48, 8, 2), new Vector3(0, 3, 0));
		var metal = Kit.Col(new Color(0.6f, 0.62f, 0.68f), 0.3f, 0.9f);
		var flagMat = new StandardMaterial3D
		{
			AlbedoColor = new Color(1f, 0.3f, 0.2f),
			EmissionEnabled = true,
			Emission = new Color(1f, 0.3f, 0.2f),
			EmissionEnergyMultiplier = 1f,
		};
		foreach (float side in new[] { -1f, 1f })
		{
			Kit.Mi(area, Kit.Cyl(0.08f, 0.1f, 3.2f), metal, new Vector3(side * 5f, 1.6f, 0));
			Kit.Mi(area, Kit.Box(new Vector3(1.1f, 0.6f, 0.05f)), flagMat, new Vector3(side * 5f + 0.55f, 2.85f, 0));
			Kit.Mi(area, Kit.Torus(0.5f, 0.7f), Kit.Glow(new Color(0.4f, 0.9f, 1f), 1.5f), new Vector3(side * 5f, 0.05f, 0));
		}
		bool reached = false;
		area.BodyEntered += body =>
		{
			if (reached || body is not Player p || !p.IsLocal)
				return;
			reached = true;
			GameState.I.Checkpoint = pos + new Vector3(0, 0.2f, 0);
			flagMat.AlbedoColor = new Color(0.2f, 1f, 0.3f);
			flagMat.Emission = new Color(0.2f, 1f, 0.3f);
			Sfx.I.Play("checkpoint");
			GameState.I.Say("Checkpoint!");
		};
	}
}
