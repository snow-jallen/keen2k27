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
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			AlbedoColor = new Color(c.Lightened(0.35f), 0.82f),
			EmissionEnabled = true,
			Emission = c,
			EmissionEnergyMultiplier = 1.4f,
			Roughness = 0.05f,
			Metallic = 0.15f,
			MetallicSpecular = 1f,
			RimEnabled = true,
			Rim = 0.8f,
			RimTint = 0.6f,
		});

	/// <summary>Plain (non-tiling) texture, e.g. the platform deck.</summary>
	public static StandardMaterial3D Tex(string path, float rough = 0.5f, float metal = 0f) =>
		Cached($"tex|{path}|{rough}|{metal}", () => new StandardMaterial3D
		{
			AlbedoTexture = GD.Load<Texture2D>(path),
			Roughness = rough,
			Metallic = metal,
			TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
		});

	/// <summary>Additive camera-facing glow quad.</summary>
	public static MeshInstance3D Halo(Node parent, Color c, float size, Vector3? pos = null)
	{
		var mat = Cached($"halo|{c}", () => new StandardMaterial3D
		{
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			BlendMode = BaseMaterial3D.BlendModeEnum.Add,
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
			AlbedoTexture = HaloTex(),
			AlbedoColor = c,
		});
		var m = Mi(parent, new QuadMesh { Size = Vector2.One * size }, mat, pos);
		m.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		return m;
	}

	static GradientTexture2D _haloTex;

	static GradientTexture2D HaloTex()
	{
		if (_haloTex != null)
			return _haloTex;
		var g = new Gradient();
		g.SetColor(0, new Color(1, 1, 1, 1));
		g.SetColor(1, new Color(1, 1, 1, 0));
		g.AddPoint(0.25f, new Color(1, 1, 1, 0.55f));
		_haloTex = new GradientTexture2D
		{
			Gradient = g,
			Fill = GradientTexture2D.FillEnum.Radial,
			FillFrom = new Vector2(0.5f, 0.5f),
			FillTo = new Vector2(1f, 0.5f),
			Width = 128,
			Height = 128,
		};
		return _haloTex;
	}

	// --- procedural rock ----------------------------------------------------------------

	static readonly Dictionary<string, ArrayMesh> MeshCache = new();

	static int Seg(float len) => Math.Clamp((int)(len / 0.8f), 2, 32);

	/// <summary>
	/// Box with rounded, lumpy edges. Every vertex is moved by a function of its own
	/// position only, so the split vertices along the box edges stay together.
	/// Tops stay almost flat so they remain good to stand on.
	/// </summary>
	public static ArrayMesh RockMesh(Vector3 size, int seed, float lump = 0.14f)
	{
		string key = $"rock|{size}|{seed}|{lump}";
		if (MeshCache.TryGetValue(key, out var cached))
			return cached;
		var h = size * 0.5f;
		float minS = Mathf.Min(size.X, Mathf.Min(size.Y, size.Z));
		float r = Mathf.Min(minS * 0.2f, 0.7f);
		float amp = Mathf.Min(minS * lump, 0.7f);
		var noise = new FastNoiseLite { Seed = seed, Frequency = 0.3f, FractalOctaves = 3 };
		var box = new BoxMesh { Size = size, SubdivideWidth = Seg(size.X), SubdivideHeight = Seg(size.Y), SubdivideDepth = Seg(size.Z) };
		var arrays = box.GetMeshArrays();
		var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
		var inset = Vector3.One * r;
		for (int i = 0; i < verts.Length; i++)
		{
			var p = verts[i];
			var inner = p.Clamp(-h + inset, h - inset);
			var dir = (p - inner).Normalized();
			float n = noise.GetNoise3D(p.X, p.Y, p.Z);
			float k = dir.Y > 0.6f ? 0.12f : 1f;
			// mostly push inwards so the visual stays inside the collision box
			verts[i] = inner + dir * (r + (n - 0.35f) * amp * k);
		}
		var mesh = BuildMesh(verts, arrays[(int)Mesh.ArrayType.Index].AsInt32Array());
		MeshCache[key] = mesh;
		return mesh;
	}

	/// <summary>
	/// Cliff face in the YZ plane, facing +X, with horizontal ledges and bulges.
	/// x offsets lie in [0, depth]: the face only ever bulges forwards from its base plane.
	/// </summary>
	public static ArrayMesh CliffMesh(float length, float height, int seed, float depth = 1.6f)
	{
		string key = $"cliff|{length}|{height}|{seed}|{depth}";
		if (MeshCache.TryGetValue(key, out var cached))
			return cached;
		var big = new FastNoiseLite { Seed = seed, Frequency = 0.045f, FractalOctaves = 3 };
		var fine = new FastNoiseLite { Seed = seed + 7, Frequency = 0.25f, FractalOctaves = 2 };
		var strata = new FastNoiseLite { Seed = seed + 13, Frequency = 0.08f };
		int nz = Mathf.CeilToInt(length / 1.0f), ny = Mathf.CeilToInt(height / 0.6f);
		var verts = new Vector3[(nz + 1) * (ny + 1)];
		for (int j = 0; j <= ny; j++)
		{
			float y = height * j / ny;
			float band = Mathf.Floor(y / 2.6f);
			for (int i = 0; i <= nz; i++)
			{
				float z = -length * 0.5f + length * i / nz;
				// each stratum sticks out by its own amount, with a sharp step between bands
				float ledge = strata.GetNoise2D(z, band * 17f) * 0.5f + 0.5f;
				float frac = y / 2.6f - band;
				float lip = Mathf.SmoothStep(0.0f, 0.18f, frac) * Mathf.SmoothStep(1.0f, 0.82f, frac);
				float d = (big.GetNoise2D(z, y * 0.6f) * 0.5f + 0.5f) * 0.55f + ledge * 0.35f * lip + fine.GetNoise2D(z, y) * 0.1f;
				float foot = Mathf.Clamp(1f - y / 3f, 0f, 1f) * 0.25f; // slight scree at the base
				verts[j * (nz + 1) + i] = new Vector3(Mathf.Clamp(d + foot, 0f, 1f) * depth, y, z);
			}
		}
		var idx = new int[nz * ny * 6];
		int t = 0;
		for (int j = 0; j < ny; j++)
		{
			for (int i = 0; i < nz; i++)
			{
				int a = j * (nz + 1) + i, b = a + 1, c = a + nz + 1, d = c + 1;
				idx[t++] = a; idx[t++] = b; idx[t++] = c;
				idx[t++] = b; idx[t++] = d; idx[t++] = c;
			}
		}
		var mesh = BuildMesh(verts, idx);
		MeshCache[key] = mesh;
		return mesh;
	}

	/// <summary>Indexed triangle mesh with area-weighted smooth normals.</summary>
	static ArrayMesh BuildMesh(Vector3[] verts, int[] idx)
	{
		var normals = new Vector3[verts.Length];
		for (int t = 0; t < idx.Length; t += 3)
		{
			var a = verts[idx[t]];
			var n = (verts[idx[t + 2]] - a).Cross(verts[idx[t + 1]] - a);
			normals[idx[t]] += n;
			normals[idx[t + 1]] += n;
			normals[idx[t + 2]] += n;
		}
		for (int i = 0; i < normals.Length; i++)
			normals[i] = normals[i].Normalized();
		var arr = new Godot.Collections.Array();
		arr.Resize((int)Mesh.ArrayType.Max);
		arr[(int)Mesh.ArrayType.Vertex] = verts;
		arr[(int)Mesh.ArrayType.Normal] = normals;
		arr[(int)Mesh.ArrayType.Index] = idx;
		var mesh = new ArrayMesh();
		mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
		return mesh;
	}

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
