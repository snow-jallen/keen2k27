using System;
using System.Collections.Generic;
using Godot;

namespace PogoPatrol;

/// <summary>Helpers for building materials, meshes and small effects from code.</summary>
public static class Kit
{
	static readonly Dictionary<string, StandardMaterial3D> MatCache = new();

	static StandardMaterial3D Cached(string key, Func<StandardMaterial3D> make)
	{
		if (!MatCache.TryGetValue(key, out var m))
		{
			m = make();
			MatCache[key] = m;
		}
		return m;
	}

	public static StandardMaterial3D Tri(string path, float uvScale, Color? tint = null) =>
		Cached($"tri|{path}|{uvScale}|{tint}", () => new StandardMaterial3D
		{
			AlbedoTexture = GD.Load<Texture2D>(path),
			AlbedoColor = tint ?? Colors.White,
			Uv1Triplanar = true,
			Uv1WorldTriplanar = true,
			Uv1TriplanarSharpness = 4f,
			Uv1Scale = Vector3.One * uvScale,
			Roughness = 0.95f,
			TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
		});

	public static StandardMaterial3D Col(Color c, float rough = 0.6f, float metal = 0f) =>
		Cached($"col|{c}|{rough}|{metal}", () => new StandardMaterial3D
		{
			AlbedoColor = c,
			Roughness = rough,
			Metallic = metal,
		});

	public static StandardMaterial3D Glow(Color c, float energy = 2f) =>
		Cached($"glow|{c}|{energy}", () => new StandardMaterial3D
		{
			AlbedoColor = c,
			EmissionEnabled = true,
			Emission = c,
			EmissionEnergyMultiplier = energy,
			Roughness = 0.3f,
		});

	public static StandardMaterial3D Glass(Color c) =>
		Cached($"glass|{c}", () => new StandardMaterial3D
		{
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			AlbedoColor = c,
			Roughness = 0.05f,
			Metallic = 0.2f,
			MetallicSpecular = 1f,
			RimEnabled = true,
			Rim = 0.6f,
		});

	public static StandardMaterial3D Beam(Color c) =>
		Cached($"beam|{c}", () => new StandardMaterial3D
		{
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			BlendMode = BaseMaterial3D.BlendModeEnum.Add,
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			CullMode = BaseMaterial3D.CullModeEnum.Disabled,
			AlbedoColor = new Color(c, 0.18f),
		});

	public static StandardMaterial3D Crystal(Color c) =>
		Cached($"crystal|{c}", () => new StandardMaterial3D
		{
			AlbedoColor = c.Lightened(0.2f),
			EmissionEnabled = true,
			Emission = c,
			EmissionEnergyMultiplier = 1.6f,
			Roughness = 0.08f,
			Metallic = 0.3f,
		});

	public static MeshInstance3D Mi(Node parent, Mesh mesh, Material mat, Vector3? pos = null, Vector3? rot = null, Vector3? scl = null)
	{
		var m = new MeshInstance3D
		{
			Mesh = mesh,
			MaterialOverride = mat,
			Position = pos ?? Vector3.Zero,
			Rotation = rot ?? Vector3.Zero,
			Scale = scl ?? Vector3.One,
		};
		parent.AddChild(m);
		return m;
	}

	public static Node3D Pivot(Node parent, Vector3? pos = null, Vector3? rot = null)
	{
		var n = new Node3D { Position = pos ?? Vector3.Zero, Rotation = rot ?? Vector3.Zero };
		parent.AddChild(n);
		return n;
	}

	public static SphereMesh Sphere(float r, float h = -1f, int seg = 24) => new()
	{
		Radius = r,
		Height = h > 0f ? h : r * 2f,
		RadialSegments = seg,
		Rings = Math.Max(seg / 2, 4),
	};

	public static BoxMesh Box(Vector3 size) => new() { Size = size };

	public static CylinderMesh Cyl(float topR, float bottomR, float h, int seg = 16) => new()
	{
		TopRadius = topR,
		BottomRadius = bottomR,
		Height = h,
		RadialSegments = seg,
		Rings = 1,
	};

	public static CapsuleMesh Cap(float r, float h) => new()
	{
		Radius = r,
		Height = Mathf.Max(h, r * 2f),
		RadialSegments = 16,
		Rings = 6,
	};

	public static TorusMesh Torus(float inner, float outer) => new()
	{
		InnerRadius = inner,
		OuterRadius = outer,
		Rings = 24,
		RingSegments = 10,
	};

	public static OmniLight3D Light(Node parent, Color c, float range = 5f, float energy = 1.5f, Vector3? pos = null)
	{
		var l = new OmniLight3D { LightColor = c, OmniRange = range, LightEnergy = energy, Position = pos ?? Vector3.Zero };
		parent.AddChild(l);
		return l;
	}

	public static void Burst(Node parent, Vector3 pos, Color c, int amount = 20, float speed = 6f, float size = 0.07f, float life = 0.6f)
	{
		if (parent == null || !parent.IsInsideTree())
			return;
		var p = new CpuParticles3D
		{
			Mesh = Sphere(size, -1f, 6),
			MaterialOverride = Glow(c, 4f),
			Amount = amount,
			OneShot = true,
			Explosiveness = 1f,
			Lifetime = life,
			Direction = Vector3.Up,
			Spread = 180f,
			InitialVelocityMin = speed * 0.4f,
			InitialVelocityMax = speed,
			Gravity = new Vector3(0, -12, 0),
			ScaleAmountMin = 0.5f,
			ScaleAmountMax = 1.2f,
		};
		parent.AddChild(p);
		p.GlobalPosition = pos;
		p.Emitting = true;
		parent.GetTree().CreateTimer(life + 0.6f).Timeout += p.QueueFree;
	}

	public static void FloatText(Node parent, Vector3 pos, string text, Color? c = null, int size = 56)
	{
		if (parent == null || !parent.IsInsideTree())
			return;
		var l = new Label3D
		{
			Text = text,
			Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
			FontSize = size,
			OutlineSize = 14,
			Modulate = c ?? Colors.White,
			OutlineModulate = new Color(0, 0, 0, 0.85f),
			PixelSize = 0.01f,
			NoDepthTest = true,
		};
		parent.AddChild(l);
		l.GlobalPosition = pos;
		var tw = l.CreateTween().SetParallel(true);
		tw.TweenProperty(l, "global_position", pos + new Vector3(0, 1.6f, 0), 1.1);
		tw.TweenProperty(l, "modulate:a", 0f, 0.7).SetDelay(0.4);
		tw.TweenProperty(l, "outline_modulate:a", 0f, 0.7).SetDelay(0.4);
		tw.Chain().TweenCallback(Callable.From(l.QueueFree));
	}
}
