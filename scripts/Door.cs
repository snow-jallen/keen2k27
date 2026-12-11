using Godot;

namespace PogoPatrol;

/// <summary>
/// Keycard force-field door. Opens for everyone once any player brings the
/// matching team keycard to it.
/// </summary>
public partial class Door : StaticBody3D
{
	public string KeyColor = "red";
	public int Idx = -1;
	public Level Level;
	public bool Opened;

	MeshInstance3D _panel;
	CollisionShape3D _shape;
	StandardMaterial3D _mat;
	float _msgCd;
	float _t;

	public override void _Ready()
	{
		CollisionLayer = 1;
		CollisionMask = 0;
		var c = Pickup.KeyColors[KeyColor];
		_shape = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(6, 5.5f, 1) } };
		AddChild(_shape);
		_mat = new StandardMaterial3D
		{
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			AlbedoColor = new Color(c, 0.5f),
			EmissionEnabled = true,
			Emission = c,
			EmissionEnergyMultiplier = 2f,
			CullMode = BaseMaterial3D.CullModeEnum.Disabled,
		};
		_panel = Kit.Mi(this, Kit.Box(new Vector3(6, 5.5f, 0.3f)), _mat);
		_panel.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		var metal = Kit.Col(new Color(0.35f, 0.37f, 0.42f), 0.35f, 0.85f);
		var trim = Kit.Col(new Color(0.95f, 0.7f, 0.1f), 0.4f, 0.5f);
		foreach (float side in new[] { -1f, 1f })
		{
			Kit.Mi(this, Kit.Box(new Vector3(0.5f, 5.6f, 1.4f)), metal, new Vector3(side * 3.2f, 0, 0));
			Kit.Mi(this, Kit.Box(new Vector3(0.52f, 0.3f, 1.42f)), trim, new Vector3(side * 3.2f, 1.5f, 0));
			Kit.Mi(this, Kit.Box(new Vector3(0.52f, 0.3f, 1.42f)), trim, new Vector3(side * 3.2f, -1.5f, 0));
		}
		Kit.Mi(this, Kit.Box(new Vector3(6.9f, 0.5f, 1.4f)), metal, new Vector3(0, 2.95f, 0));
		Kit.Light(this, c, 7f, 1.5f, new Vector3(0, 0, 1.5f));
		Kit.Light(this, c, 7f, 1.5f, new Vector3(0, 0, -1.5f));
		var trig = new Area3D { CollisionLayer = 8, CollisionMask = 2 };
		trig.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(8, 6, 6) } });
		AddChild(trig);
		trig.BodyEntered += OnBody;
	}

	public override void _Process(double deltaD)
	{
		float delta = (float)deltaD;
		_msgCd -= delta;
		_t += delta;
		if (!Opened)
			_mat.EmissionEnergyMultiplier = 1.6f + Mathf.Sin(_t * 3f) * 0.5f;
	}

	void OnBody(Node3D b)
	{
		if (Opened || b is not Player p || !p.IsLocal)
			return;
		if (GameState.I.Keys.Contains(KeyColor))
		{
			Level.Request("door", Idx);
		}
		else if (_msgCd <= 0f)
		{
			_msgCd = 2f;
			Sfx.I.Play("denied");
			GameState.I.Say($"This door needs the {KeyColor.ToUpper()} keycard.");
		}
	}

	public void Open(bool silent = false)
	{
		if (Opened)
			return;
		Opened = true;
		_shape.SetDeferred(CollisionShape3D.PropertyName.Disabled, true);
		if (silent)
		{
			_panel.Visible = false;
			return;
		}
		Sfx.I.Play("door");
		GameState.I.Say($"{KeyColor.ToUpper()} door opened!");
		var tw = CreateTween().SetParallel(true);
		tw.TweenProperty(_panel, "scale:y", 0.02f, 0.8);
		tw.TweenProperty(_panel, "position:y", -2.7f, 0.8);
		tw.Chain().TweenCallback(Callable.From(() => _panel.Visible = false));
	}
}
