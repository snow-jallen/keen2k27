using System.Collections.Generic;
using Godot;

namespace PogoPatrol;

/// <summary>
/// Draws the tile grid with the painted rock textures (world-space UVs so the rock
/// never repeats on a tile boundary), rounds off outer corners, shades rock darker
/// the deeper it is, and builds the merged collision shapes.
/// </summary>
public partial class Terrain : Node2D
{
	const int T = Kit.T;
	const float RockScale = 1f / 440f; // UV per pixel: the rock texture at about 1:1
	const float CaveScale = 1f / 700f;
	const float Chamfer = 16f;

	public LevelMap Map;
	/// <summary>Columns this chunk draws; the level is split into chunks so off-screen ones are culled.</summary>
	public int X0, X1 = LevelMap.W;
	/// <summary>Only one chunk builds the collision for the whole map.</summary>
	public bool Collide;
	public int[,] DepthMap;

	int[,] _depth;

	/// <summary>
	/// Samples the painted texture with a random offset per texture-sized cell and blends
	/// neighbouring cells smoothly, so the rock never shows an obvious repeat.
	/// </summary>
	static ShaderMaterial _noTile;
	static ShaderMaterial NoTile => _noTile ??= new ShaderMaterial
	{
		Shader = new Shader
		{
			Code = @"
shader_type canvas_item;
varying vec4 tint;
vec4 hash4(vec2 p) {
	return fract(sin(vec4(1.0 + dot(p, vec2(37.0, 17.0)), 2.0 + dot(p, vec2(11.0, 47.0)),
		3.0 + dot(p, vec2(41.0, 29.0)), 4.0 + dot(p, vec2(23.0, 31.0)))) * 103.0);
}
void vertex() { tint = COLOR; }
void fragment() {
	vec2 p = floor(UV);
	vec2 f = fract(UV);
	vec2 dx = dFdx(UV);
	vec2 dy = dFdy(UV);
	vec4 sum = vec4(0.0);
	float w1 = 0.0;
	float w2 = 0.0;
	for (int j = -1; j <= 1; j++)
	for (int i = -1; i <= 1; i++) {
		vec2 g = vec2(float(i), float(j));
		vec4 o = hash4(p + g);
		vec2 r = g - f + o.xy;
		float w = exp(-4.0 * dot(r, r));
		sum += w * textureGrad(TEXTURE, UV + o.zw, dx, dy);
		w1 += w;
		w2 += w * w;
	}
	vec4 avg = sum / w1;
	// Keep the contrast that plain averaging would wash out.
	vec4 mean = vec4(0.52, 0.32, 0.26, 1.0);
	vec4 sharp = mean + (sum - w1 * mean) / sqrt(w2);
	vec4 c = mix(avg, sharp, 0.65);
	COLOR = vec4(c.rgb, avg.a) * tint;
}",
		},
	};

	public override void _Ready()
	{
		TextureRepeat = TextureRepeatEnum.Enabled;
		Material = NoTile;
		AddChild(new Overlay { Terrain = this, TextureRepeat = TextureRepeatEnum.Enabled });
		_depth = DepthMap ?? ComputeDepth(Map);
		if (Collide)
			BuildCollision();
	}

	/// <summary>Distance in tiles from each rock tile to the nearest open tile.</summary>
	public static int[,] ComputeDepth(LevelMap map)
	{
		var depth = new int[LevelMap.W, LevelMap.H];
		var q = new Queue<Vector2I>();
		for (int x = 0; x < LevelMap.W; x++)
			for (int y = 0; y < LevelMap.H; y++)
			{
				depth[x, y] = map.Solid(x, y) ? 99 : 0;
				if (!map.Solid(x, y))
					q.Enqueue(new Vector2I(x, y));
			}
		Vector2I[] dirs = { Vector2I.Left, Vector2I.Right, Vector2I.Up, Vector2I.Down };
		while (q.Count > 0)
		{
			var c = q.Dequeue();
			foreach (var d in dirs)
			{
				var n = c + d;
				if (n.X < 0 || n.Y < 0 || n.X >= LevelMap.W || n.Y >= LevelMap.H)
					continue;
				if (depth[n.X, n.Y] > depth[c.X, c.Y] + 1)
				{
					depth[n.X, n.Y] = depth[c.X, c.Y] + 1;
					q.Enqueue(n);
				}
			}
		}
		return depth;
	}

	float Depth(int x, int y) =>
		x < 0 || y < 0 || x >= LevelMap.W || y >= LevelMap.H ? 6f : Mathf.Min(_depth[x, y], 6);

	/// <summary>Brightness at a tile corner, averaged over the four tiles that share it.</summary>
	Color CornerShade(int cx, int cy)
	{
		float d = (Depth(cx - 1, cy - 1) + Depth(cx, cy - 1) + Depth(cx - 1, cy) + Depth(cx, cy)) / 4f;
		float k = Mathf.Lerp(1.12f, 0.5f, Mathf.Clamp((d - 0.5f) / 5f, 0f, 1f));
		return new Color(k, k * 0.97f, k * 0.97f);
	}

	public override void _Draw()
	{
		var rock = Kit.Tex("res://assets/textures/rock2d.png");
		var cliff = Kit.Tex("res://assets/textures/cliff.png");
		var ground = Kit.Tex("res://assets/textures/ground.png");

		// Cave walls behind carved tunnels.
		for (int x = X0; x < X1; x++)
			for (int y = 0; y < LevelMap.H; y++)
			{
				if (!Map.Cave[x, y] || Map.Solid(x, y))
					continue;
				var r = new Rect2(x * T, y * T, T, T);
				var pts = new[] { r.Position, r.Position + new Vector2(T, 0), r.End, r.Position + new Vector2(0, T) };
				var cols = new Color[4];
				for (int i = 0; i < 4; i++)
				{
					// Darker towards the open middle of the cave, lighter near its walls.
					var p = pts[i];
					int cx = Mathf.RoundToInt(p.X / T), cy = Mathf.RoundToInt(p.Y / T);
					bool nearWall = Map.Solid(cx - 1, cy - 1) || Map.Solid(cx, cy - 1) || Map.Solid(cx - 1, cy) || Map.Solid(cx, cy);
					float k = nearWall ? 0.5f : 0.34f;
					cols[i] = new Color(k, k * 0.82f, k * 0.86f);
				}
				DrawPolygon(pts, cols, Uvs(pts, CaveScale), cliff);
			}

		// Rock.
		for (int x = X0; x < X1; x++)
			for (int y = 0; y < LevelMap.H; y++)
			{
				if (!Map.Solid(x, y))
					continue;
				var pts = CellOutline(x, y);
				var cols = new Color[pts.Length];
				for (int i = 0; i < pts.Length; i++)
					cols[i] = CornerShade(Mathf.RoundToInt(pts[i].X / T), Mathf.RoundToInt(pts[i].Y / T));
				DrawPolygon(pts, cols, Uvs(pts, RockScale), rock);
			}

		// Sunlit crust on top of exposed rock, then dark edges for readability.
		for (int x = X0; x < X1; x++)
			for (int y = 0; y < LevelMap.H; y++)
			{
				if (!Map.Solid(x, y))
					continue;
				bool top = !Map.Solid(x, y - 1);
				if (top)
					DrawCrust(x, y, ground);
				DrawEdges(x, y);
			}

	}

	/// <summary>Ledges and spikes are drawn by a plain child so the no-tiling shader leaves them alone.</summary>
	partial class Overlay : Node2D
	{
		public Terrain Terrain;

		public override void _Draw()
		{
			Terrain.DrawLedges(this);
			Terrain.DrawSpikes(this);
		}
	}

	static Vector2[] Uvs(Vector2[] pts, float scale)
	{
		var uv = new Vector2[pts.Length];
		for (int i = 0; i < pts.Length; i++)
			uv[i] = pts[i] * scale;
		return uv;
	}

	/// <summary>The tile's square with outer corners cut where two sides are exposed.</summary>
	Vector2[] CellOutline(int x, int y)
	{
		bool up = !Map.Solid(x, y - 1), down = !Map.Solid(x, y + 1), left = !Map.Solid(x - 1, y), right = !Map.Solid(x + 1, y);
		var o = new Vector2(x * T, y * T);
		var pts = new List<Vector2>();
		void Corner(Vector2 c, bool cut, Vector2 a, Vector2 b)
		{
			if (cut)
			{
				pts.Add(c + a * Chamfer);
				pts.Add(c + b * Chamfer);
			}
			else
			{
				pts.Add(c);
			}
		}
		Corner(o, up && left, Vector2.Down, Vector2.Right);
		Corner(o + new Vector2(T, 0), up && right, Vector2.Left, Vector2.Down);
		Corner(o + new Vector2(T, T), down && right, Vector2.Up, Vector2.Left);
		Corner(o + new Vector2(0, T), down && left, Vector2.Right, Vector2.Up);
		return pts.ToArray();
	}

	void DrawCrust(int x, int y, Texture2D ground)
	{
		bool left = !Map.Solid(x - 1, y), right = !Map.Solid(x + 1, y);
		float x0 = x * T + (left ? Chamfer * 0.6f : 0f), x1 = (x + 1) * T - (right ? Chamfer * 0.6f : 0f);
		float top = y * T;
		var pts = new List<Vector2>();
		var cols = new List<Color>();
		const int n = 6;
		for (int i = 0; i <= n; i++)
		{
			float px = Mathf.Lerp(x0, x1, i / (float)n);
			pts.Add(new Vector2(px, top + (i == 0 && left || i == n && right ? 4f : 0f)));
			cols.Add(new Color(1.12f, 1.02f, 0.95f));
		}
		for (int i = n; i >= 0; i--)
		{
			float px = Mathf.Lerp(x0, x1, i / (float)n);
			float wob = 12f + 5f * Mathf.Sin(px * 0.13f) + 3f * Mathf.Sin(px * 0.41f + 1.3f);
			pts.Add(new Vector2(px, top + wob));
			cols.Add(new Color(0.92f, 0.8f, 0.75f, 0.0f));
		}
		DrawPolygon(pts.ToArray(), cols.ToArray(), Uvs(pts.ToArray(), 1f / 420f), ground);
		DrawLine(new Vector2(x0, top + 1.5f), new Vector2(x1, top + 1.5f), new Color(1f, 0.78f, 0.6f, 0.55f), 3f, true);
	}

	void DrawEdges(int x, int y)
	{
		var edge = new Color(0.16f, 0.06f, 0.05f, 0.85f);
		var pts = CellOutline(x, y);
		for (int i = 0; i < pts.Length; i++)
		{
			var a = pts[i];
			var b = pts[(i + 1) % pts.Length];
			var mid = (a + b) * 0.5f;
			var outward = (b - a).Orthogonal().Normalized() * -4f;
			var probe = mid + outward;
			if (!Map.Solid(Mathf.FloorToInt(probe.X / T), Mathf.FloorToInt(probe.Y / T)))
				DrawLine(a, b, edge, 3f, true);
		}
	}

	void DrawLedges(CanvasItem ci)
	{
		var deck = Kit.Tex("res://assets/textures/deck.png");
		foreach (var (x0, x1, y) in Runs('='))
		{
			if (x0 < X0 || x0 >= X1)
				continue;
			var r = new Rect2(x0 * T, y * T, (x1 - x0 + 1) * T, 22);
			ci.DrawRect(new Rect2(r.Position + new Vector2(0, 2), r.Size + new Vector2(0, 6)), new Color(0, 0, 0, 0.35f));
			var pts = new[] { r.Position, new Vector2(r.End.X, r.Position.Y), r.End, new Vector2(r.Position.X, r.End.Y) };
			ci.DrawPolygon(pts, new[] { Colors.White, Colors.White, new Color(0.6f, 0.6f, 0.65f), new Color(0.6f, 0.6f, 0.65f) }, Uvs(pts, 1f / 300f), deck);
			ci.DrawRect(new Rect2(r.Position.X, r.End.Y - 6, r.Size.X, 6), new Color(0.15f, 0.15f, 0.18f));
			ci.DrawLine(r.Position + new Vector2(0, 1), new Vector2(r.End.X, r.Position.Y + 1), new Color(1, 1, 1, 0.35f), 2f);
			var cap = new Color(0.95f, 0.66f, 0.15f);
			Kit.RoundRect(ci, new Rect2(r.Position.X - 2, r.Position.Y - 2, 16, 26), 3f, cap, 2f);
			Kit.RoundRect(ci, new Rect2(r.End.X - 14, r.Position.Y - 2, 16, 26), 3f, cap, 2f);
			for (float lx = r.Position.X + 40; lx < r.End.X - 30; lx += 64)
				ci.DrawRect(new Rect2(lx, r.Position.Y + 11, 16, 4), new Color(0.45f, 1f, 0.35f));
		}
	}

	void DrawSpikes(CanvasItem ci)
	{
		foreach (var (x0, x1, y) in Runs('^'))
		{
			if (x0 < X0 || x0 >= X1)
				continue;
			for (int x = x0; x <= x1; x++)
			{
				float bx = x * T, by = (y + 1) * T;
				for (int i = 0; i < 3; i++)
				{
					float cx = bx + 12 + i * 20;
					float h = 34 + (i == 1 ? 14 : 0) + (x % 2) * 6;
					float lean = (i - 1) * 6f;
					var pts = new[] { new Vector2(cx - 10, by), new Vector2(cx + lean, by - h), new Vector2(cx + 10, by) };
					Kit.Poly(ci, pts, new Color(0.78f, 0.38f, 1f), 2f);
					ci.DrawColoredPolygon(new[] { new Vector2(cx - 2, by), new Vector2(cx + lean, by - h + 4), new Vector2(cx + 7, by) }, new Color(1f, 0.75f, 1f, 0.6f));
				}
			}
		}
	}

	/// <summary>Horizontal runs of a tile character: (firstX, lastX, y).</summary>
	public List<(int, int, int)> Runs(char c)
	{
		var runs = new List<(int, int, int)>();
		for (int y = 0; y < LevelMap.H; y++)
		{
			int start = -1;
			for (int x = 0; x <= LevelMap.W; x++)
			{
				bool on = x < LevelMap.W && Map.At(x, y) == c;
				if (on && start < 0)
					start = x;
				else if (!on && start >= 0)
				{
					runs.Add((start, x - 1, y));
					start = -1;
				}
			}
		}
		return runs;
	}

	void BuildCollision()
	{
		// Solid rock: merge horizontal runs that stack with the same span.
		var world = new StaticBody2D { Name = "World", CollisionLayer = Kit.WorldLayer, CollisionMask = 0 };
		AddChild(world);
		var open = new Dictionary<(int, int), Rect2I>();
		var done = new List<Rect2I>();
		for (int y = 0; y <= LevelMap.H; y++)
		{
			var rowRuns = new HashSet<(int, int)>();
			if (y < LevelMap.H)
			{
				int start = -1;
				for (int x = 0; x <= LevelMap.W; x++)
				{
					bool on = x < LevelMap.W && Map.Solid(x, y);
					if (on && start < 0)
						start = x;
					else if (!on && start >= 0)
					{
						rowRuns.Add((start, x - 1));
						start = -1;
					}
				}
			}
			foreach (var key in new List<(int, int)>(open.Keys))
			{
				if (rowRuns.Contains(key))
				{
					var r = open[key];
					open[key] = new Rect2I(r.Position, r.Size + new Vector2I(0, 1));
					rowRuns.Remove(key);
				}
				else
				{
					done.Add(open[key]);
					open.Remove(key);
				}
			}
			foreach (var run in rowRuns)
				open[run] = new Rect2I(run.Item1, y, run.Item2 - run.Item1 + 1, 1);
		}
		foreach (var r in done)
			AddBox(world, new Rect2(r.Position * T, r.Size * T));
		// Invisible walls at the map's sides and top.
		AddBox(world, new Rect2(-T, -4 * T, T, (LevelMap.H + 4) * T));
		AddBox(world, new Rect2(LevelMap.W * T, -4 * T, T, (LevelMap.H + 4) * T));
		AddBox(world, new Rect2(0, -T, LevelMap.W * T, T));

		var ledges = new StaticBody2D { Name = "Ledges", CollisionLayer = Kit.LedgeLayer, CollisionMask = 0 };
		AddChild(ledges);
		foreach (var (x0, x1, y) in Runs('='))
			AddBox(ledges, new Rect2(x0 * T, y * T, (x1 - x0 + 1) * T, 16), true);

		var spikes = new Area2D { Name = "Spikes", CollisionLayer = Kit.TriggerLayer, CollisionMask = Kit.PlayerLayer };
		spikes.AddToGroup("hazard");
		AddChild(spikes);
		foreach (var (x0, x1, y) in Runs('^'))
			spikes.AddChild(new CollisionShape2D
			{
				Shape = new RectangleShape2D { Size = new Vector2((x1 - x0 + 1) * T - 16, T * 0.45f) },
				Position = new Vector2((x0 + x1 + 1) * T * 0.5f, (y + 1) * T - T * 0.225f),
			});
		spikes.BodyEntered += b =>
		{
			if (b is Player p && p.IsLocal)
				p.Die(false, "spikes");
		};
	}

	static void AddBox(CollisionObject2D body, Rect2 r, bool oneWay = false) =>
		body.AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = r.Size },
			Position = r.GetCenter(),
			OneWayCollision = oneWay,
		});
}
