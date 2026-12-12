using Godot;

namespace PogoPatrol;

/// <summary>The STAR HOPPER: walk up to its hatch with all four parts to blast off.</summary>
public partial class Rocket : Node2D
{
	public Level Level;
	public bool Launching;

	float _t;
	float _askT;
	float _launchT;
	float _rise;
	float _riseVel;
	CpuParticles2D _smoke;
	CpuParticles2D _fire;

	public Rect2 Hatch => new(GlobalPosition + new Vector2(-90, -150), new Vector2(180, 150));

	public override void _Ready()
	{
		ZIndex = 1;
		_smoke = new CpuParticles2D
		{
			Position = new Vector2(0, -10),
			Amount = 60,
			Lifetime = 2.2f,
			Emitting = false,
			EmissionShape = CpuParticles2D.EmissionShapeEnum.Rectangle,
			EmissionRectExtents = new Vector2(60, 6),
			Direction = Vector2.Up,
			Spread = 80f,
			InitialVelocityMin = 120f,
			InitialVelocityMax = 320f,
			Gravity = new Vector2(0, -40),
			Texture = Kit.Puff,
			ScaleAmountMin = 1.6f,
			ScaleAmountMax = 4f,
			Color = new Color(0.85f, 0.8f, 0.78f, 0.45f),
			ZIndex = 9,
		};
		var fade = new Gradient();
		fade.SetColor(0, Colors.White);
		fade.SetColor(1, new Color(1, 1, 1, 0));
		_smoke.ColorRamp = fade;
		AddChild(_smoke);
		_fire = new CpuParticles2D
		{
			Position = new Vector2(0, 10),
			Amount = 80,
			Lifetime = 0.45f,
			Emitting = false,
			EmissionShape = CpuParticles2D.EmissionShapeEnum.Rectangle,
			EmissionRectExtents = new Vector2(46, 4),
			Direction = Vector2.Down,
			Spread = 12f,
			InitialVelocityMin = 500f,
			InitialVelocityMax = 800f,
			Texture = Kit.Puff,
			ScaleAmountMin = 0.9f,
			ScaleAmountMax = 1.8f,
			Color = new Color(1f, 0.7f, 0.25f),
			ZIndex = -1,
		};
		_fire.ColorRamp = fade;
		AddChild(_fire);
	}

	public override void _PhysicsProcess(double deltaD)
	{
		float delta = (float)deltaD;
		_t += delta;
		_askT -= delta;
		if (Launching)
		{
			_launchT += delta;
			if (_launchT > 1.2f)
			{
				_riseVel += 420f * delta;
				_rise += _riseVel * delta;
				_fire.Position = new Vector2(0, 10 - _rise);
			}
			QueueRedraw();
			return;
		}
		var p = Level.LocalPlayer;
		if (p == null || p.Dead || _askT > 0f || !Hatch.Intersects(p.Hitbox))
			return;
		_askT = 2f;
		if (GameState.I.Parts >= 4)
			Level.Request("board");
		else
		{
			Sfx.I.Play("denied");
			GameState.I.Say($"The STAR HOPPER still needs {4 - GameState.I.Parts} part{(4 - GameState.I.Parts == 1 ? "" : "s")}:\n{string.Join(", ", GameState.I.MissingParts())}");
		}
	}

	public void Launch()
	{
		Launching = true;
		_smoke.Emitting = true;
		_fire.Emitting = true;
		Sfx.I.Play("launch");
	}

	/// <summary>Where the camera should look during the launch.</summary>
	public Vector2 CameraTarget => GlobalPosition + new Vector2(0, -200 - _rise);

	public override void _Process(double delta) => QueueRedraw();

	public override void _Draw()
	{
		float shake = Launching ? Mathf.Sin(_t * 70f) * Mathf.Min(_launchT, 1.2f) * 2.5f : 0f;
		DrawSetTransform(new Vector2(shake, -_rise));
		var hull = new Color(0.93f, 0.9f, 0.84f);
		var red = new Color(0.85f, 0.25f, 0.18f);
		var metal = new Color(0.6f, 0.62f, 0.68f);
		var dark = new Color(0.25f, 0.25f, 0.3f);

		// Landing legs (fold up after lift-off).
		if (_rise < 40f)
		{
			Kit.Capsule(this, new Vector2(-52, -80), new Vector2(-104, -6), 5f, metal, 3f);
			Kit.Capsule(this, new Vector2(52, -80), new Vector2(104, -6), 5f, metal, 3f);
			Kit.RoundRect(this, new Rect2(-124, -10, 40, 10), 3f, dark, 2.5f);
			Kit.RoundRect(this, new Rect2(84, -10, 40, 10), 3f, dark, 2.5f);
		}

		// Engine bells.
		for (int i = -1; i <= 1; i++)
		{
			float x = i * 36f;
			Kit.Poly(this, new[] { new Vector2(x - 12, -52), new Vector2(x + 12, -52), new Vector2(x + 20, -18), new Vector2(x - 20, -18) }, metal.Darkened(0.15f), 3f);
			if (Launching)
			{
				float f = 40f + Mathf.Sin(_t * 50f + i) * 12f + Mathf.Min(_launchT * 40f, 60f);
				DrawColoredPolygon(new[] { new Vector2(x - 16, -18), new Vector2(x, -18 + f), new Vector2(x + 16, -18) }, new Color(1f, 0.55f, 0.15f, 0.9f));
				DrawColoredPolygon(new[] { new Vector2(x - 8, -18), new Vector2(x, -22 + f * 0.6f), new Vector2(x + 8, -18) }, new Color(1f, 0.95f, 0.7f));
			}
		}

		// Tail fins.
		Kit.Poly(this, new[] { new Vector2(-62, -170), new Vector2(-118, -60), new Vector2(-112, -30), new Vector2(-62, -60) }, red, 3f);
		Kit.Poly(this, new[] { new Vector2(62, -170), new Vector2(118, -60), new Vector2(112, -30), new Vector2(62, -60) }, red, 3f);

		// Hull with a nose cone.
		var body = new System.Collections.Generic.List<Vector2>();
		body.Add(new Vector2(-64, -50));
		for (int i = 0; i <= 16; i++)
		{
			float a = Mathf.Pi + Mathf.Pi * i / 16f;
			float k = i / 16f;
			float x = Mathf.Cos(a) * 64f;
			float y = -250f + Mathf.Sin(a) * 120f * (1f - Mathf.Abs(k - 0.5f) * 0.2f);
			body.Add(new Vector2(x, y));
		}
		body.Add(new Vector2(64, -50));
		Kit.Poly(this, body.ToArray(), hull, 3.5f);
		// Weathering, stripe and panel lines.

		DrawCircle(new Vector2(-34, -120), 9f, new Color(0.6f, 0.35f, 0.2f, 0.18f));
		DrawRect(new Rect2(-63, -176, 126, 18), red);
		DrawLine(new Vector2(-63, -176), new Vector2(63, -176), Kit.Ink, 2f);
		DrawLine(new Vector2(-63, -158), new Vector2(63, -158), Kit.Ink, 2f);
		for (int i = 0; i < 6; i++)
			DrawCircle(new Vector2(-50 + i * 20, -66), 2f, metal.Darkened(0.3f));
		Kit.Poly(this, new[] { new Vector2(-22, -362), new Vector2(0, -378), new Vector2(22, -362), new Vector2(10, -350), new Vector2(-10, -350) }, red, 3f);

		// Porthole.
		Kit.Circle(this, new Vector2(0, -250), 24f, metal, 3f);
		DrawCircle(new Vector2(0, -250), 17f, new Color(0.35f, 0.65f, 0.95f));
		DrawArc(new Vector2(0, -250), 12f, -2.6f, -1.4f, 8, new Color(1, 1, 1, 0.8f), 3f, true);

		// Name, painted up the side.
		DrawSetTransform(new Vector2(shake + 44, -64 - _rise), -Mathf.Pi / 2f);
		DrawString(Kit.Font, Vector2.Zero, "STAR HOPPER", HorizontalAlignment.Left, -1, 17, new Color(0.75f, 0.15f, 0.12f));
		DrawSetTransform(new Vector2(shake, -_rise));

		// Hatch, ladder and the four part lights.
		if (!Launching)
		{
			Kit.RoundRect(this, new Rect2(-24, -150, 48, 76), 10f, dark, 3f);
			DrawRect(new Rect2(-16, -142, 32, 62), new Color(0.12f, 0.12f, 0.15f));
			DrawLine(new Vector2(-14, -76), new Vector2(-18, 0), Kit.Ink, 4f);
			DrawLine(new Vector2(14, -76), new Vector2(18, 0), Kit.Ink, 4f);
			for (int i = 1; i < 5; i++)
				DrawLine(new Vector2(-16, -76 + i * 15), new Vector2(16, -76 + i * 15), metal.Darkened(0.2f), 3f);
		}
		for (int i = 0; i < 4; i++)
		{
			var pos = new Vector2(-33 + i * 22, -196);
			bool have = GameState.I.PartsFound[i];
			var c = have ? Pickup.PartColors[i] : new Color(0.2f, 0.2f, 0.22f);
			Kit.Circle(this, pos, 6f, c, 2f);
			if (have)
				DrawCircle(pos, 11f, new Color(c, 0.3f + 0.15f * Mathf.Sin(_t * 4f + i)));
		}
		DrawSetTransform(Vector2.Zero);
	}
}
