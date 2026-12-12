using Godot;

namespace PogoPatrol;

/// <summary>Keycard door: a heavy blast door that slides up once the team has the matching card.</summary>
public partial class Door : StaticBody2D
{
	public string KeyColor = "red";
	public int Cells = 4;
	public int Idx = -1;
	public Level Level;
	public bool Opened;

	float _open;
	float _askT;
	float _t;

	float H => Cells * Kit.T;

	public override void _Ready()
	{
		CollisionLayer = Kit.WorldLayer;
		CollisionMask = 0;
		ZIndex = 2;
		AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new Vector2(Kit.T * 0.6f, H) }, Position = new Vector2(0, H / 2f) });
	}

	public Rect2 Bounds => new(GlobalPosition.X - Kit.T * 0.3f, GlobalPosition.Y, Kit.T * 0.6f, H);

	public override void _PhysicsProcess(double deltaD)
	{
		float delta = (float)deltaD;
		_t += delta;
		_askT -= delta;
		if (Opened)
		{
			_open = Mathf.MoveToward(_open, 1f, delta * 1.4f);
			QueueRedraw();
			return;
		}
		var p = Level.LocalPlayer;
		if (p == null || p.Dead || _askT > 0f)
			return;
		var near = Bounds.Grow(30f);
		if (!near.Intersects(p.Hitbox))
			return;
		_askT = 1.5f;
		if (GameState.I.Keys.Contains(KeyColor))
			Level.Request("door", Idx);
		else
		{
			Sfx.I.Play("denied");
			GameState.I.Say($"This door needs the {KeyColor.ToUpper()} keycard.");
		}
	}

	public void Open(bool silent = false)
	{
		if (Opened)
			return;
		Opened = true;
		GetChild<CollisionShape2D>(0).SetDeferred(CollisionShape2D.PropertyName.Disabled, true);
		if (silent)
			_open = 1f;
		else
			Sfx.I.Play("door");
		QueueRedraw();
	}

	public override void _Process(double delta)
	{
		if (!Opened)
			QueueRedraw();
	}

	public override void _Draw()
	{
		var col = Pickup.KeyColors[KeyColor];
		float w = Kit.T * 0.6f;
		// Frame stays put; the slab slides up into the rock.
		DrawRect(new Rect2(-w / 2f - 6, 0, w + 12, H), new Color(0.12f, 0.1f, 0.12f));
		float slide = _open * (H - 10f);
		float slabH = H - slide;
		if (slabH > 2f)
		{
			var slab = new Rect2(-w / 2f, 0, w, slabH);
			Kit.RoundRect(this, slab, 4f, new Color(0.5f, 0.52f, 0.58f), 2.5f);
			for (float y = 18f; y < slabH - 10f; y += 34f)
			{
				DrawLine(new Vector2(-w / 2f + 4, y), new Vector2(w / 2f - 4, y + 10), new Color(0.95f, 0.75f, 0.15f), 5f);
				DrawLine(new Vector2(-w / 2f + 4, y + 10), new Vector2(w / 2f - 4, y + 20), new Color(0.15f, 0.15f, 0.15f), 5f);
			}
			float glow = Opened ? 0.4f : 0.7f + 0.3f * Mathf.Sin(_t * 4f);
			var lamp = new Rect2(-8, slabH - 36, 16, 22);
			Kit.RoundRect(this, lamp, 4f, col * glow, 2f);
			DrawCircle(lamp.GetCenter(), 26f, new Color(col, 0.18f * glow));
		}
	}
}

/// <summary>Hover platform cut from the concept art. Moves on the shared network clock so every peer agrees.</summary>
public partial class HoverPlatform : AnimatableBody2D
{
	public Vector2 From;
	public Vector2 To;
	public float Period = 5f;
	public Level Level;

	Sprite2D _glow;

	public const float Width = Kit.T * 3f;

	public override void _Ready()
	{
		SyncToPhysics = true;
		CollisionLayer = Kit.LedgeLayer;
		CollisionMask = 0;
		ZIndex = 2;
		var tex = Kit.Tex("res://assets/sprites/platform.png");
		float s = Width / tex.GetWidth();
		AddChild(new Sprite2D { Texture = tex, Scale = new Vector2(s, s), Position = new Vector2(0, tex.GetHeight() * s / 2f - 4f) });
		_glow = Kit.Halo(this, new Color(0.4f, 1f, 0.3f, 0.35f), 110f, new Vector2(0, 30));
		_glow.Scale = new Vector2(2.2f, 0.6f);
		AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(Width - 8f, 16f) },
			Position = new Vector2(0, 8f),
			OneWayCollision = true,
		});
		GlobalPosition = PosAt(0);
	}

	Vector2 PosAt(double t)
	{
		float k = 0.5f - 0.5f * Mathf.Cos((float)(t / Period * Mathf.Tau));
		return From.Lerp(To, k);
	}

	public override void _PhysicsProcess(double delta)
	{
		GlobalPosition = PosAt(Level.NetTime());
		_glow.Modulate = new Color(0.4f, 1f, 0.3f, 0.25f + 0.1f * Mathf.Sin((float)Level.NetTime() * 5f));
	}
}

/// <summary>A pool of glowing acid: animated with a shader on the painted acid texture.</summary>
public partial class Acid : Area2D
{
	public Vector2 Size;

	const string Shader = @"
shader_type canvas_item;
uniform sampler2D acid : repeat_enable, filter_linear_mipmap;
uniform vec2 size;
void fragment() {
	vec2 px = UV * size;
	float wave = sin(px.x * 0.045 + TIME * 2.3) * 3.0 + sin(px.x * 0.11 - TIME * 3.1) * 1.5;
	float surface = 6.0 + wave;
	if (px.y < surface) discard;
	vec2 uv1 = px / 300.0 + vec2(TIME * 0.03, TIME * 0.015);
	vec2 uv2 = px / 210.0 + vec2(-TIME * 0.045, TIME * 0.02);
	vec3 c = mix(texture(acid, uv1).rgb, texture(acid, uv2).rgb, 0.5);
	c = c * vec3(0.85, 1.25, 0.7) + vec3(0.05, 0.12, 0.0);
	float depth = clamp((px.y - surface) / 90.0, 0.0, 1.0);
	c = mix(c * 1.25, c * 0.55, depth);
	float rim = 1.0 - smoothstep(0.0, 6.0, px.y - surface);
	c += vec3(0.6, 1.0, 0.45) * rim * 0.9;
	COLOR = vec4(c, 0.96);
}";

	public override void _Ready()
	{
		CollisionLayer = Kit.TriggerLayer;
		CollisionMask = Kit.PlayerLayer;
		AddToGroup("hazard");
		ZIndex = 8;
		AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = Size - new Vector2(0, 14) }, Position = Size / 2f + new Vector2(0, 7) });
		var mat = new ShaderMaterial { Shader = new Shader { Code = Shader } };
		mat.SetShaderParameter("acid", Kit.Tex("res://assets/textures/acid.png"));
		mat.SetShaderParameter("size", Size);
		AddChild(new ColorRect { Size = Size, Material = mat, MouseFilter = Control.MouseFilterEnum.Ignore });
		// Toxic glow above the surface.
		var glow = Kit.Halo(this, new Color(0.35f, 1f, 0.2f, 0.4f), 128f, new Vector2(Size.X / 2f, 0));
		glow.Scale = new Vector2(Size.X / 100f, 1.3f);
		glow.ZIndex = -1;
		var bubbles = new CpuParticles2D
		{
			Position = new Vector2(Size.X / 2f, 14),
			EmissionShape = CpuParticles2D.EmissionShapeEnum.Rectangle,
			EmissionRectExtents = new Vector2(Size.X / 2f, 4),
			Amount = Mathf.Max(4, (int)(Size.X / 60f)),
			Lifetime = 0.9f,
			Direction = Vector2.Up,
			Spread = 15f,
			InitialVelocityMin = 30f,
			InitialVelocityMax = 80f,
			Gravity = new Vector2(0, 60),
			Texture = Kit.Puff,
			ScaleAmountMin = 0.25f,
			ScaleAmountMax = 0.55f,
			Color = new Color(0.7f, 1f, 0.5f, 0.8f),
			ZIndex = 1,
		};
		AddChild(bubbles);
		BodyEntered += b =>
		{
			if (b is Player p && p.IsLocal)
				p.Die(true, "acid");
		};
	}
}

/// <summary>Beacon that becomes your respawn point when you touch it.</summary>
public partial class Checkpoint : Area2D
{
	public Level Level;
	bool _lit;
	float _t;

	public override void _Ready()
	{
		CollisionLayer = Kit.TriggerLayer;
		CollisionMask = Kit.PlayerLayer;
		ZIndex = 1;
		AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new Vector2(60, 140) }, Position = new Vector2(0, -70) });
		BodyEntered += b =>
		{
			if (_lit || b is not Player p || !p.IsLocal || p.Dead)
				return;
			_lit = true;
			GameState.I.Checkpoint = GlobalPosition;
			Sfx.I.Play("checkpoint");
			Kit.FloatText(GetParent(), GlobalPosition + new Vector2(0, -150), "CHECKPOINT", new Color(0.5f, 1f, 0.6f), 26);
		};
	}

	public override void _Process(double delta)
	{
		_t += (float)delta;
		QueueRedraw();
	}

	public override void _Draw()
	{
		var metal = new Color(0.55f, 0.57f, 0.62f);
		Kit.Poly(this, new[] { new Vector2(-16, 0), new Vector2(-10, -12), new Vector2(10, -12), new Vector2(16, 0) }, metal.Darkened(0.3f), 2.5f);
		Kit.Capsule(this, new Vector2(0, -12), new Vector2(0, -92), 4f, metal, 2.5f);
		var c = _lit ? new Color(0.35f, 1f, 0.45f) : new Color(1f, 0.6f, 0.15f);
		float pulse = 0.6f + 0.4f * Mathf.Sin(_t * (_lit ? 3f : 6f));
		Kit.Circle(this, new Vector2(0, -100), 9f, c * (0.6f + 0.4f * pulse), 2.5f);
		DrawCircle(new Vector2(0, -100), 22f + pulse * 6f, new Color(c, 0.2f));
		// Little flag.
		Kit.Poly(this, new[] { new Vector2(4, -88), new Vector2(30, -80 + Mathf.Sin(_t * 4f) * 3f), new Vector2(4, -70) }, c.Darkened(0.2f), 2f);
	}
}
