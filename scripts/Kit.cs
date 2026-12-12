using System.Collections.Generic;
using Godot;

namespace PogoPatrol;

/// <summary>Shared constants plus drawing and effect helpers for the 2D game.</summary>
public static class Kit
{
	/// <summary>Tile size in pixels.</summary>
	public const int T = 64;

	// Collision layers.
	public const uint WorldLayer = 1;
	public const uint PlayerLayer = 2;
	public const uint EnemyLayer = 4;
	public const uint TriggerLayer = 8;
	public const uint LedgeLayer = 16;

	/// <summary>Cartoon outline colour.</summary>
	public static readonly Color Ink = new(0.09f, 0.05f, 0.07f);

	static readonly Dictionary<string, Texture2D> TexCache = new();
	static SystemFont _font;
	static GradientTexture2D _halo;

	public static Texture2D Tex(string path)
	{
		if (!TexCache.TryGetValue(path, out var t))
		{
			t = GD.Load<Texture2D>(path);
			TexCache[path] = t;
		}
		return t;
	}

	public static SystemFont Font => _font ??= new SystemFont
	{
		FontNames = new[] { "Bahnschrift", "Segoe UI", "Roboto", "Arial", "sans-serif" },
		FontWeight = 700,
	};

	/// <summary>Soft white radial glow; tint it with Modulate and draw it additively.</summary>
	public static GradientTexture2D HaloTex => _halo ??= new GradientTexture2D
	{
		Width = 128,
		Height = 128,
		Fill = GradientTexture2D.FillEnum.Radial,
		FillFrom = new Vector2(0.5f, 0.5f),
		FillTo = new Vector2(0.5f, 0f),
		Gradient = new Gradient
		{
			Offsets = new[] { 0f, 0.35f, 1f },
			Colors = new[] { new Color(1, 1, 1, 0.9f), new Color(1, 1, 1, 0.35f), new Color(1, 1, 1, 0f) },
		},
	};

	static GradientTexture2D _puff;

	/// <summary>Small soft round dot for particles; about 24 px across at scale 1.</summary>
	public static GradientTexture2D Puff => _puff ??= new GradientTexture2D
	{
		Width = 32,
		Height = 32,
		Fill = GradientTexture2D.FillEnum.Radial,
		FillFrom = new Vector2(0.5f, 0.5f),
		FillTo = new Vector2(0.5f, 0f),
		Gradient = new Gradient
		{
			Offsets = new[] { 0f, 0.55f, 1f },
			Colors = new[] { Colors.White, new Color(1, 1, 1, 0.8f), new Color(1, 1, 1, 0f) },
		},
	};

	public static CanvasItemMaterial Additive => new() { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };

	public static Sprite2D Halo(Node parent, Color c, float size, Vector2? pos = null)
	{
		var s = new Sprite2D
		{
			Texture = HaloTex,
			Modulate = c,
			Scale = Vector2.One * size / 128f,
			Position = pos ?? Vector2.Zero,
			Material = Additive,
		};
		parent.AddChild(s);
		return s;
	}

	// --- outlined cartoon shapes (call from _Draw) ------------------------------------

	public static void Circle(CanvasItem ci, Vector2 c, float r, Color fill, float outline = 3f)
	{
		if (outline > 0f)
			ci.DrawCircle(c, r + outline, Ink, true, -1f, true);
		ci.DrawCircle(c, r, fill, true, -1f, true);
	}

	public static void Capsule(CanvasItem ci, Vector2 a, Vector2 b, float r, Color fill, float outline = 3f)
	{
		if (outline > 0f)
		{
			ci.DrawLine(a, b, Ink, 2f * (r + outline), true);
			ci.DrawCircle(a, r + outline, Ink, true, -1f, true);
			ci.DrawCircle(b, r + outline, Ink, true, -1f, true);
		}
		ci.DrawLine(a, b, fill, 2f * r, true);
		ci.DrawCircle(a, r, fill, true, -1f, true);
		ci.DrawCircle(b, r, fill, true, -1f, true);
	}

	public static Vector2[] EllipsePts(Vector2 c, Vector2 radii, int n = 28, float rot = 0f)
	{
		var pts = new Vector2[n];
		for (int i = 0; i < n; i++)
		{
			float a = Mathf.Tau * i / n;
			pts[i] = c + new Vector2(Mathf.Cos(a) * radii.X, Mathf.Sin(a) * radii.Y).Rotated(rot);
		}
		return pts;
	}

	public static void Ellipse(CanvasItem ci, Vector2 c, Vector2 radii, Color fill, float outline = 3f, float rot = 0f) =>
		Poly(ci, EllipsePts(c, radii, 28, rot), fill, outline);

	/// <summary>Filled polygon with an ink outline (points must form a simple polygon).</summary>
	public static void Poly(CanvasItem ci, Vector2[] pts, Color fill, float outline = 3f)
	{
		if (outline > 0f)
		{
			var loop = new Vector2[pts.Length + 1];
			pts.CopyTo(loop, 0);
			loop[^1] = pts[0];
			ci.DrawPolyline(loop, Ink, outline * 2f, true);
		}
		ci.DrawColoredPolygon(pts, fill);
	}

	public static void RoundRect(CanvasItem ci, Rect2 r, float radius, Color fill, float outline = 3f)
	{
		var pts = new List<Vector2>();
		radius = Mathf.Min(radius, Mathf.Min(r.Size.X, r.Size.Y) * 0.5f);
		Vector2[] corners =
		{
			r.Position + new Vector2(r.Size.X - radius, radius),
			r.Position + new Vector2(r.Size.X - radius, r.Size.Y - radius),
			r.Position + new Vector2(radius, r.Size.Y - radius),
			r.Position + new Vector2(radius, radius),
		};
		for (int c = 0; c < 4; c++)
		{
			for (int i = 0; i <= 4; i++)
			{
				float a = -Mathf.Pi / 2f + (c + i / 4f) * Mathf.Pi / 2f;
				pts.Add(corners[c] + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius);
			}
		}
		Poly(ci, pts.ToArray(), fill, outline);
	}

	/// <summary>Two-bone leg/arm: returns the joint for a limb from a to b with segment lengths l1, l2.</summary>
	public static Vector2 Joint(Vector2 a, Vector2 b, float l1, float l2, float bendSign)
	{
		var d = b - a;
		float len = Mathf.Clamp(d.Length(), 0.01f, l1 + l2 - 0.01f);
		float cos = (l1 * l1 + len * len - l2 * l2) / (2f * l1 * len);
		float ang = Mathf.Acos(Mathf.Clamp(cos, -1f, 1f));
		return a + d.Normalized().Rotated(ang * bendSign) * l1;
	}

	// --- effects --------------------------------------------------------------------

	public static void Burst(Node parent, Vector2 pos, Color c, int amount = 20, float speed = 300f, float size = 6f, float life = 0.6f)
	{
		var p = new CpuParticles2D
		{
			Position = pos,
			Emitting = false,
			OneShot = true,
			Explosiveness = 1f,
			Amount = amount,
			Lifetime = life,
			Direction = Vector2.Up,
			Spread = 180f,
			InitialVelocityMin = speed * 0.4f,
			InitialVelocityMax = speed,
			Gravity = new Vector2(0, 700f),
			Texture = Puff,
			ScaleAmountMin = size * 0.5f / 12f,
			ScaleAmountMax = size / 12f,
			Color = c,
			ZIndex = 20,
		};
		var fade = new Gradient();
		fade.SetColor(0, Colors.White);
		fade.SetColor(1, new Color(1, 1, 1, 0));
		p.ColorRamp = fade;
		parent.AddChild(p);
		p.Emitting = true;
		p.GetTree().CreateTimer(life + 0.3f).Timeout += p.QueueFree;
	}

	public static void FloatText(Node parent, Vector2 pos, string text, Color? c = null, int size = 30)
	{
		var l = new Label
		{
			Text = text,
			Position = pos - new Vector2(100, 20),
			Size = new Vector2(200, 40),
			HorizontalAlignment = HorizontalAlignment.Center,
			ZIndex = 30,
			LabelSettings = new LabelSettings
			{
				Font = Font,
				FontSize = size,
				FontColor = c ?? Colors.White,
				OutlineSize = 6,
				OutlineColor = new Color(0, 0, 0, 0.9f),
			},
		};
		parent.AddChild(l);
		var tw = l.CreateTween();
		tw.TweenProperty(l, "position:y", l.Position.Y - 70f, 0.9f).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
		tw.Parallel().TweenProperty(l, "modulate:a", 0f, 0.9f).SetDelay(0.3f);
		tw.TweenCallback(Callable.From(l.QueueFree));
	}
}
