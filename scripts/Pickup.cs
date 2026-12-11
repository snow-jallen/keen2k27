using System.Collections.Generic;
using Godot;

namespace PogoPatrol;

/// <summary>
/// Candy, blaster charge, keycard or ship part. The local player asks the host to
/// collect it; the host awards it once and tells every peer it is gone.
/// </summary>
public partial class Pickup : Area3D
{
	public enum Kind { Candy, Ammo, Key, Part }

	public static readonly int[] CandyPoints = { 100, 200, 500, 1000, 5000 };
	public static readonly Dictionary<string, Color> KeyColors = new()
	{
		["red"] = new Color(1f, 0.2f, 0.15f),
		["yellow"] = new Color(1f, 0.85f, 0.1f),
		["green"] = new Color(0.2f, 1f, 0.3f),
	};
	public static readonly Color[] PartColors =
	{
		new(0.3f, 1f, 0.4f), new(0.3f, 0.8f, 1f), new(1f, 0.55f, 0.15f), new(1f, 0.3f, 0.8f),
	};
	static readonly Color[] GumdropColors =
	{
		new(1f, 0.25f, 0.3f), new(0.3f, 0.9f, 0.3f), new(1f, 0.6f, 0.1f), new(0.6f, 0.4f, 1f),
	};

	public Kind PickupKind = Kind.Candy;
	public int Tier;
	public string KeyColor = "red";
	public int PartIndex;
	public int Idx = -1;
	public Level Level;
	public bool Taken;

	Node3D _visual;
	float _t;
	float _requested;

	public static Pickup Candy(int tier) => new() { PickupKind = Kind.Candy, Tier = tier };
	public static Pickup Ammo() => new() { PickupKind = Kind.Ammo };
	public static Pickup Key(string color) => new() { PickupKind = Kind.Key, KeyColor = color };
	public static Pickup Part(int i) => new() { PickupKind = Kind.Part, PartIndex = i };

	public override void _Ready()
	{
		AddToGroup("pickup");
		CollisionLayer = 8;
		CollisionMask = 2;
		bool big = PickupKind is Kind.Key or Kind.Part;
		AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = big ? 0.95f : 0.75f } });
		_visual = Kit.Pivot(this);
		_t = Mathf.PosMod(Position.X * 1.3f + Position.Z * 0.7f, Mathf.Tau);
		switch (PickupKind)
		{
			case Kind.Candy: BuildCandy(); break;
			case Kind.Ammo: BuildAmmo(); break;
			case Kind.Key: BuildKey(); break;
			default: BuildPart(); break;
		}
		BodyEntered += OnBody;
	}

	public override void _Process(double deltaD)
	{
		float delta = (float)deltaD;
		_t += delta;
		_requested = Mathf.Max(_requested - delta, 0f);
		_visual.RotateY(delta * 2f);
		_visual.Position = new Vector3(0, Mathf.Sin(_t * 2.5f) * 0.12f, 0);
	}

	void OnBody(Node3D b)
	{
		if (Taken || _requested > 0f || b is not Player p || !p.IsLocal || p.Dead)
			return;
		_requested = 1f;
		Level.Request("collect", Idx);
	}

	/// <summary>Host only: apply the team-wide effect. Returns false if already gone.</summary>
	public bool Award()
	{
		if (Taken)
			return false;
		Taken = true;
		switch (PickupKind)
		{
			case Kind.Candy: GameState.I.AddScore(CandyPoints[Tier]); break;
			case Kind.Key: GameState.I.AddKey(KeyColor); break;
			case Kind.Part: GameState.I.AddPart(PartIndex); break;
		}
		return true;
	}

	/// <summary>Every peer: remove it and give local feedback.</summary>
	public void OnTaken(bool byMe, string who, bool silent = false)
	{
		Taken = true;
		Visible = false;
		SetDeferred(Area3D.PropertyName.Monitoring, false);
		if (silent)
			return;
		var pos = GlobalPosition + new Vector3(0, 0.6f, 0);
		var parent = GetParent();
		switch (PickupKind)
		{
			case Kind.Candy:
				if (byMe)
				{
					Sfx.I.Play("candy");
					Kit.FloatText(parent, pos, $"+{CandyPoints[Tier]}", new Color(1f, 0.95f, 0.5f));
				}
				Kit.Burst(parent, pos, new Color(1f, 0.9f, 0.4f), 10, 3f);
				break;
			case Kind.Ammo:
				if (byMe)
				{
					GameState.I.AddAmmo(5);
					Sfx.I.Play("ammo");
					Kit.FloatText(parent, pos, "+5 CHARGE", new Color(0.5f, 1f, 1f));
				}
				Kit.Burst(parent, pos, new Color(0.4f, 1f, 1f), 12, 3f);
				break;
			case Kind.Key:
				Sfx.I.Play("key");
				GameState.I.Say($"{who} found the {KeyColor.ToUpper()} keycard!");
				Kit.Burst(parent, pos, KeyColors[KeyColor], 24, 5f);
				break;
			default:
				Sfx.I.Play("part");
				GameState.I.Say($"{who} found the {GameState.PartNames[PartIndex]}!  ({GameState.I.Parts}/4 ship parts)");
				Kit.Burst(parent, pos, PartColors[PartIndex], 40, 7f);
				break;
		}
	}

	void BuildCandy()
	{
		var v = _visual;
		// Sparkle halo like the floating treats in the gameplay concept.
		Kit.Halo(this, new Color(1f, 0.85f, 0.45f, 0.55f), 1.5f);
		switch (Tier)
		{
			case 0:
			{
				var c = GumdropColors[(int)Mathf.Abs(Position.X * 7f + Position.Z * 3f) % GumdropColors.Length];
				Kit.Mi(v, Kit.Cyl(0.1f, 0.24f, 0.3f), Kit.Col(c, 0.2f));
				Kit.Mi(v, Kit.Sphere(0.1f), Kit.Col(c, 0.2f), new Vector3(0, 0.15f, 0));
				break;
			}
			case 1: // soda can
				Kit.Mi(v, Kit.Cyl(0.16f, 0.16f, 0.42f), Kit.Col(new Color(0.9f, 0.12f, 0.12f), 0.25f, 0.5f));
				Kit.Mi(v, Kit.Cyl(0.165f, 0.165f, 0.1f), Kit.Col(new Color(1f, 0.82f, 0.15f), 0.3f, 0.3f));
				Kit.Mi(v, Kit.Box(new Vector3(0.05f, 0.24f, 0.04f)), Kit.Col(new Color(1f, 0.85f, 0.2f), 0.3f), new Vector3(0, 0.02f, -0.16f), new Vector3(0, 0, 0.5f));
				foreach (float y in new[] { -0.21f, 0.21f })
					Kit.Mi(v, Kit.Cyl(0.14f, 0.14f, 0.03f), Kit.Col(new Color(0.75f, 0.77f, 0.8f), 0.2f, 0.9f), new Vector3(0, y, 0));
				break;
			case 2:
			{
				var disc = Kit.Pivot(v, new Vector3(0, 0.15f, 0), new Vector3(Mathf.Pi / 2, 0, 0));
				Kit.Mi(disc, Kit.Cyl(0.28f, 0.28f, 0.08f), Kit.Col(new Color(1f, 0.35f, 0.6f), 0.3f));
				Kit.Mi(disc, Kit.Torus(0.1f, 0.15f), Kit.Col(Colors.White, 0.3f), null, null, new Vector3(1, 0.7f, 1));
				Kit.Mi(disc, Kit.Torus(0.19f, 0.24f), Kit.Col(new Color(1f, 0.9f, 0.2f), 0.3f), null, null, new Vector3(1, 0.7f, 1));
				Kit.Mi(v, Kit.Cyl(0.025f, 0.025f, 0.5f), Kit.Col(new Color(0.95f, 0.95f, 0.9f)), new Vector3(0, -0.3f, 0));
				break;
			}
			case 3: // chocolate bar, half unwrapped
			{
				var bar = Kit.Pivot(v, null, new Vector3(0, 0, 0.35f));
				var choc = Kit.Col(new Color(0.36f, 0.2f, 0.1f), 0.45f);
				Kit.Mi(bar, Kit.Box(new Vector3(0.42f, 0.62f, 0.08f)), choc);
				for (int x = 0; x < 2; x++)
					for (int y = 0; y < 2; y++)
						Kit.Mi(bar, Kit.Box(new Vector3(0.17f, 0.12f, 0.04f)), choc, new Vector3(-0.1f + x * 0.2f, 0.2f - y * 0.16f, -0.05f));
				Kit.Mi(bar, Kit.Box(new Vector3(0.46f, 0.34f, 0.11f)), Kit.Col(new Color(0.55f, 0.2f, 0.85f), 0.35f, 0.2f), new Vector3(0, -0.16f, 0));
				Kit.Mi(bar, Kit.Box(new Vector3(0.47f, 0.04f, 0.12f)), Kit.Col(new Color(0.85f, 0.85f, 0.9f), 0.15f, 1f), new Vector3(0, 0.02f, 0));
				break;
			}
			default:
			{
				var gold = Kit.Glow(new Color(1f, 0.8f, 0.2f), 1.5f);
				Kit.Mi(v, Kit.Cyl(0f, 0.38f, 0.45f, 5), gold, new Vector3(0, 0.225f, 0));
				Kit.Mi(v, Kit.Cyl(0.38f, 0f, 0.45f, 5), gold, new Vector3(0, -0.225f, 0));
				Kit.Light(v, new Color(1f, 0.8f, 0.3f), 4f, 1.5f);
				break;
			}
		}
	}

	void BuildAmmo()
	{
		var tex = GD.Load<Texture2D>("res://assets/ui/raygun.png");
		_visual.AddChild(new Sprite3D
		{
			Texture = tex,
			PixelSize = 1f / tex.GetWidth(),
			Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
			AlphaCut = SpriteBase3D.AlphaCutMode.Discard,
			Shaded = false,
			TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
			Position = new Vector3(0, 0.1f, 0),
		});
		Kit.Mi(_visual, Kit.Torus(0.42f, 0.5f), Kit.Glow(new Color(0.3f, 0.9f, 1f), 2.5f), new Vector3(0, -0.45f, 0));
	}

	void BuildKey()
	{
		var c = KeyColors[KeyColor];
		Kit.Mi(_visual, Kit.Box(new Vector3(0.6f, 0.4f, 0.05f)), Kit.Glow(c, 1.3f));
		Kit.Mi(_visual, Kit.Box(new Vector3(0.56f, 0.07f, 0.06f)), Kit.Col(new Color(0.1f, 0.1f, 0.1f)), new Vector3(0, 0.1f, 0));
		Kit.Mi(_visual, Kit.Box(new Vector3(0.12f, 0.1f, 0.07f)), Kit.Col(new Color(1f, 0.85f, 0.3f), 0.2f, 1f), new Vector3(-0.16f, -0.06f, 0));
		Kit.Halo(_visual, new Color(c, 0.6f), 1.6f);
		// The card hovers over a little hologram pad, as in the gameplay concept.
		var pad = Kit.Pivot(this, new Vector3(0, -0.85f, 0));
		Kit.Mi(pad, Kit.Cyl(0.5f, 0.58f, 0.14f, 24), Kit.Col(new Color(0.3f, 0.32f, 0.36f), 0.4f, 0.85f));
		Kit.Mi(pad, Kit.Torus(0.32f, 0.44f), Kit.Glow(c, 3f), new Vector3(0, 0.08f, 0));
		var cone = Kit.Mi(pad, Kit.Cyl(0.45f, 0.3f, 0.9f, 24), Kit.Beam(c), new Vector3(0, 0.5f, 0));
		cone.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		Kit.Light(this, c, 5f, 2f, new Vector3(0, 0.3f, 0));
		AddBeacon(c, 6f);
	}

	void BuildPart()
	{
		var c = PartColors[PartIndex];
		var v = Kit.Pivot(_visual);
		v.Scale = Vector3.One * 1.3f;
		var metal = Kit.Col(new Color(0.75f, 0.77f, 0.82f), 0.25f, 0.9f);
		var dark = Kit.Col(new Color(0.15f, 0.15f, 0.18f), 0.4f, 0.6f);
		switch (PartIndex)
		{
			case 0: // Power Cell
				Kit.Mi(v, Kit.Cyl(0.2f, 0.2f, 0.55f), metal);
				Kit.Mi(v, Kit.Cyl(0.21f, 0.21f, 0.18f), Kit.Glow(c, 3f));
				Kit.Mi(v, Kit.Cyl(0.08f, 0.08f, 0.12f), dark, new Vector3(0, 0.33f, 0));
				break;
			case 1: // Nav Chip
			{
				var chip = Kit.Pivot(v, null, new Vector3(Mathf.Pi / 2, 0, 0));
				Kit.Mi(chip, Kit.Box(new Vector3(0.55f, 0.06f, 0.55f)), Kit.Col(new Color(0.1f, 0.35f, 0.15f), 0.5f));
				Kit.Mi(chip, Kit.Box(new Vector3(0.25f, 0.08f, 0.25f)), Kit.Glow(c, 3f));
				for (int i = 0; i < 5; i++)
					foreach (float s in new[] { -1f, 1f })
						Kit.Mi(chip, Kit.Box(new Vector3(0.04f, 0.03f, 0.1f)), Kit.Col(new Color(1f, 0.8f, 0.3f), 0.2f, 1f), new Vector3(-0.2f + i * 0.1f, 0, s * 0.3f));
				break;
			}
			case 2: // Thruster Coil
				for (int i = 0; i < 4; i++)
					Kit.Mi(v, Kit.Torus(0.14f, 0.24f), Kit.Col(new Color(0.85f, 0.45f, 0.2f), 0.3f, 0.9f), new Vector3(0, -0.2f + i * 0.13f, 0));
				Kit.Mi(v, Kit.Cyl(0.1f, 0.1f, 0.6f), Kit.Glow(c, 3f));
				break;
			default: // Fuel Canister
				Kit.Mi(v, Kit.Cap(0.2f, 0.7f), Kit.Col(new Color(0.9f, 0.9f, 0.95f), 0.3f, 0.5f));
				foreach (float y in new[] { -0.12f, 0.12f })
					Kit.Mi(v, Kit.Cyl(0.205f, 0.205f, 0.06f), Kit.Glow(c, 3f), new Vector3(0, y, 0));
				Kit.Mi(v, Kit.Cyl(0.05f, 0.05f, 0.15f), dark, new Vector3(0, 0.4f, 0));
				break;
		}
		Kit.Halo(_visual, new Color(c, 0.6f), 2.2f);
		Kit.Light(this, c, 6f, 2.5f, new Vector3(0, 0.4f, 0));
		AddBeacon(c, 14f);
	}

	void AddBeacon(Color c, float height)
	{
		var b = Kit.Mi(this, Kit.Cyl(0.45f, 0.45f, height, 16), Kit.Beam(c), new Vector3(0, height * 0.5f, 0));
		b.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
	}
}
