using Godot;

namespace PogoPatrol;

/// <summary>The team's ship, the STAR HOPPER. Bring all four parts back and step aboard.</summary>
public partial class Rocket : Node3D
{
	public Level Level;
	public bool Launched;

	Node3D _flame;
	CpuParticles3D _exhaust;
	float _msgCd;

	public override void _Ready()
	{
		var hull = Kit.Col(new Color(0.86f, 0.87f, 0.9f), 0.35f, 0.6f);
		var red = Kit.Col(new Color(0.85f, 0.18f, 0.12f), 0.45f, 0.2f);
		var teal = Kit.Col(new Color(0.1f, 0.65f, 0.65f), 0.4f, 0.3f);
		var dark = Kit.Col(new Color(0.2f, 0.2f, 0.24f), 0.5f, 0.7f);
		Kit.Mi(this, Kit.Cyl(1.3f, 1.45f, 6.5f, 28), hull, new Vector3(0, 5f, 0));
		Kit.Mi(this, Kit.Cyl(0f, 1.3f, 2.8f, 28), red, new Vector3(0, 9.65f, 0));
		Kit.Mi(this, Kit.Cyl(1.47f, 1.47f, 0.35f, 28), red, new Vector3(0, 3f, 0));
		Kit.Mi(this, Kit.Cyl(1.36f, 1.36f, 0.25f, 28), teal, new Vector3(0, 7.4f, 0));
		foreach (float y in new[] { 6.6f, 5.4f })
		{
			Kit.Mi(this, Kit.Sphere(0.32f), Kit.Glow(new Color(0.4f, 0.9f, 1f), 1.5f), new Vector3(0, y, -1.28f));
			Kit.Mi(this, Kit.Torus(0.3f, 0.4f), dark, new Vector3(0, y, -1.3f), new Vector3(Mathf.Pi / 2, 0, 0));
		}
		Kit.Mi(this, Kit.Box(new Vector3(1f, 1.7f, 0.12f)), dark, new Vector3(0, 2.6f, -1.4f));
		Kit.Mi(this, Kit.Box(new Vector3(1.1f, 0.12f, 3f)), Kit.Col(new Color(0.6f, 0.6f, 0.65f), 0.4f, 0.8f), new Vector3(0, 1f, -2.7f), new Vector3(-0.62f, 0, 0));
		for (int i = 0; i < 4; i++)
		{
			var p = Kit.Pivot(this, null, new Vector3(0, i * Mathf.Tau / 4f + Mathf.Pi / 4f, 0));
			Kit.Mi(p, Kit.Box(new Vector3(0.15f, 2.6f, 1.5f)), red, new Vector3(0, 2.7f, 1.9f), new Vector3(0.2f, 0, 0));
			Kit.Mi(p, Kit.Cyl(0.08f, 0.12f, 2.3f), dark, new Vector3(0, 1f, 1.55f), new Vector3(0.45f, 0, 0));
			Kit.Mi(p, Kit.Cyl(0.3f, 0.3f, 0.08f), dark, new Vector3(0, 0.04f, 2.05f));
		}
		Kit.Mi(this, Kit.Cyl(0.7f, 1.1f, 1f), dark, new Vector3(0, 1.25f, 0));
		AddChild(new Label3D
		{
			Text = "STAR HOPPER",
			FontSize = 72,
			OutlineSize = 8,
			Modulate = new Color(0.75f, 0.12f, 0.1f),
			OutlineModulate = Colors.White,
			PixelSize = 0.007f,
			Position = new Vector3(0, 4.3f, -1.47f),
			Rotation = new Vector3(0, Mathf.Pi, 0),
		});

		_flame = Kit.Pivot(this);
		var f = Kit.Mi(_flame, Kit.Cyl(0.9f, 0f, 3.5f), Kit.Glow(new Color(1f, 0.6f, 0.15f), 6f), new Vector3(0, -1f, 0));
		f.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		Kit.Light(_flame, new Color(1f, 0.6f, 0.2f), 20f, 4f, new Vector3(0, -1.5f, 0));
		_flame.Visible = false;
		_exhaust = new CpuParticles3D
		{
			Mesh = Kit.Sphere(0.35f, -1f, 8),
			MaterialOverride = Kit.Col(new Color(0.8f, 0.75f, 0.7f), 1f),
			Amount = 80,
			Lifetime = 2f,
			Direction = Vector3.Down,
			Spread = 25f,
			InitialVelocityMin = 6f,
			InitialVelocityMax = 10f,
			Gravity = new Vector3(0, 1, 0),
			ScaleAmountMin = 1f,
			ScaleAmountMax = 3f,
			LocalCoords = false,
			Position = new Vector3(0, 0.5f, 0),
			Emitting = false,
		};
		AddChild(_exhaust);

		var body = new StaticBody3D { CollisionLayer = 1 };
		body.AddChild(new CollisionShape3D
		{
			Shape = new CylinderShape3D { Radius = 1.5f, Height = 9f },
			Position = new Vector3(0, 5.5f, 0),
		});
		AddChild(body);

		var trig = new Area3D { CollisionLayer = 8, CollisionMask = 2 };
		trig.AddChild(new CollisionShape3D
		{
			Shape = new BoxShape3D { Size = new Vector3(7, 3, 7) },
			Position = new Vector3(0, 1.5f, -1f),
		});
		AddChild(trig);
		trig.BodyEntered += OnBody;
	}

	public override void _Process(double delta)
	{
		_msgCd -= (float)delta;
		if (Launched)
			_flame.Scale = Vector3.One * (float)GD.RandRange(0.85, 1.15);
	}

	void OnBody(Node3D b)
	{
		if (Launched || b is not Player p || !p.IsLocal || p.Dead)
			return;
		if (GameState.I.Parts >= 4)
		{
			Level.Request("board");
		}
		else if (_msgCd <= 0f)
		{
			_msgCd = 3f;
			Sfx.I.Play("denied");
			var missing = GameState.I.MissingParts();
			GameState.I.Say($"The STAR HOPPER still needs {missing.Count} part{(missing.Count == 1 ? "" : "s")}: {string.Join(", ", missing)}");
		}
	}

	public void Launch()
	{
		Launched = true;
		_flame.Visible = true;
		_exhaust.Emitting = true;
		Sfx.I.Play("launch");
		var tw = CreateTween();
		tw.TweenInterval(1.2);
		tw.TweenProperty(this, "position:y", Position.Y + 160f, 5.5).SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.In);
	}
}
