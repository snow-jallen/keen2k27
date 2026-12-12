using System.Collections.Generic;
using Godot;

namespace PogoPatrol;

/// <summary>
/// Candy, blaster charge, keycard or ship part. The local player asks the host to
/// collect it; the host awards it once and tells every peer it is gone.
/// </summary>
public partial class Pickup : Area2D
{
	public enum Kind { Candy, Ammo, Key, Part }

	public static readonly int[] CandyPoints = { 100, 200, 500, 1000, 5000 };
	static readonly string[] CandySprites = { "candy_lolly", "candy_soda", "candy_choc", "crystal_pink", "crystal_blue" };
	static readonly float[] CandySizes = { 46f, 50f, 56f, 40f, 62f };
	public static readonly Dictionary<string, Color> KeyColors = new()
	{
		["red"] = new Color(1f, 0.25f, 0.2f),
		["yellow"] = new Color(1f, 0.85f, 0.15f),
		["green"] = new Color(0.3f, 1f, 0.35f),
	};
	public static readonly Color[] PartColors =
	{
		new(0.3f, 1f, 0.4f), new(0.3f, 0.8f, 1f), new(1f, 0.55f, 0.15f), new(1f, 0.3f, 0.8f),
	};

	public Kind PickupKind = Kind.Candy;
	public int Tier;
	public string KeyColor = "red";
	public int PartIndex;
	public int Idx = -1;
	public Level Level;
	public bool Taken;

	Node2D _visual;
	Sprite2D _halo;
	float _haloSize;
	float _t;
	float _requested;

	public static Pickup Candy(int tier) => new() { PickupKind = Kind.Candy, Tier = tier };
	public static Pickup Ammo() => new() { PickupKind = Kind.Ammo };
	public static Pickup Key(string color) => new() { PickupKind = Kind.Key, KeyColor = color };
	public static Pickup Part(int i) => new() { PickupKind = Kind.Part, PartIndex = i };

	public override void _Ready()
	{
		AddToGroup("pickup");
		CollisionLayer = Kit.TriggerLayer;
		CollisionMask = Kit.PlayerLayer;
		ZIndex = 3;
		bool big = PickupKind is Kind.Key or Kind.Part;
		AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = big ? 40f : 30f } });
		_t = Mathf.PosMod(Position.X * 0.013f, Mathf.Tau);
		var glow = PickupKind switch
		{
			Kind.Candy => new Color(1f, 0.85f, 0.5f, 0.35f),
			Kind.Ammo => new Color(0.4f, 0.9f, 1f, 0.5f),
			Kind.Key => KeyColors[KeyColor] with { A = 0.6f },
			_ => PartColors[PartIndex] with { A = 0.7f },
		};
		_haloSize = big ? 150f : 90f;
		_halo = Kit.Halo(this, glow, _haloSize);
		_visual = new Node2D();
		AddChild(_visual);
		switch (PickupKind)
		{
			case Kind.Candy:
				AddSprite($"res://assets/sprites/{CandySprites[Tier]}.png", CandySizes[Tier]);
				break;
			case Kind.Ammo:
				AddSprite("res://assets/ui/raygun.png", 58f);
				break;
			case Kind.Key:
				AddSprite($"res://assets/sprites/key_{KeyColor}.png", 60f);
				break;
			default:
				_visual.AddChild(new PartIcon { Index = PartIndex });
				break;
		}
		BodyEntered += OnBody;
	}

	void AddSprite(string path, float size)
	{
		var tex = Kit.Tex(path);
		float s = size / Mathf.Max(tex.GetWidth(), tex.GetHeight());
		_visual.AddChild(new Sprite2D { Texture = tex, Scale = new Vector2(s, s) });
	}

	public override void _Process(double deltaD)
	{
		float delta = (float)deltaD;
		_t += delta;
		_requested = Mathf.Max(_requested - delta, 0f);
		_visual.Position = new Vector2(0, Mathf.Sin(_t * 3f) * 5f);
		if (PickupKind is Kind.Key or Kind.Part)
			_visual.Rotation = Mathf.Sin(_t * 2f) * 0.12f;
		_halo.Scale = Vector2.One * _haloSize / 128f * (1f + Mathf.Sin(_t * 4f) * 0.08f);
	}

	void OnBody(Node2D b)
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
		SetDeferred(Area2D.PropertyName.Monitoring, false);
		if (silent)
			return;
		var pos = GlobalPosition;
		var parent = GetParent();
		switch (PickupKind)
		{
			case Kind.Candy:
				if (byMe)
				{
					Sfx.I.Play("candy");
					Kit.FloatText(parent, pos, $"+{CandyPoints[Tier]}", new Color(1f, 0.95f, 0.5f));
				}
				Kit.Burst(parent, pos, new Color(1f, 0.9f, 0.4f), 10, 220f, 5f, 0.5f);
				break;
			case Kind.Ammo:
				if (byMe)
				{
					GameState.I.AddAmmo(5);
					Sfx.I.Play("ammo");
					Kit.FloatText(parent, pos, "+5 CHARGE", new Color(0.5f, 1f, 1f));
				}
				Kit.Burst(parent, pos, new Color(0.4f, 1f, 1f), 12, 260f);
				break;
			case Kind.Key:
				Sfx.I.Play("key");
				GameState.I.Say($"{who} found the {KeyColor.ToUpper()} keycard!");
				Kit.Burst(parent, pos, KeyColors[KeyColor], 24, 380f);
				break;
			default:
				Sfx.I.Play("part");
				GameState.I.Say($"{who} found the {GameState.PartNames[PartIndex]}!  ({GameState.I.Parts}/4 ship parts)");
				Kit.Burst(parent, pos, PartColors[PartIndex], 40, 520f, 8f, 0.9f);
				break;
		}
	}
}

/// <summary>Icons for the four ship parts.</summary>
public partial class PartIcon : Node2D
{
	public int Index;
	float _t;

	public override void _Process(double delta)
	{
		_t += (float)delta;
		QueueRedraw();
	}

	public override void _Draw()
	{
		var glow = Pickup.PartColors[Index];
		var metal = new Color(0.75f, 0.78f, 0.84f);
		var dark = new Color(0.25f, 0.26f, 0.3f);
		float pulse = 0.7f + 0.3f * Mathf.Sin(_t * 5f);
		switch (Index)
		{
			case 0: // Power cell: a fat battery.
				Kit.RoundRect(this, new Rect2(-15, -24, 30, 46), 6f, dark, 3f);
				Kit.RoundRect(this, new Rect2(-6, -30, 12, 7), 2f, metal, 2f);
				DrawRect(new Rect2(-10, -18, 20, 34), new Color(glow, 0.35f));
				DrawRect(new Rect2(-10, 16 - 34 * pulse, 20, 34 * pulse), glow);
				DrawLine(new Vector2(-4, -4), new Vector2(4, -4), Kit.Ink, 3f);
				DrawLine(new Vector2(0, -8), new Vector2(0, 0), Kit.Ink, 3f);
				break;
			case 1: // Nav chip: a circuit board with pins.
				for (int i = 0; i < 4; i++)
				{
					DrawLine(new Vector2(-24, -12 + i * 8), new Vector2(24, -12 + i * 8), Kit.Ink, 5f);
					DrawLine(new Vector2(-24, -12 + i * 8), new Vector2(24, -12 + i * 8), metal, 2.5f);
				}
				Kit.RoundRect(this, new Rect2(-17, -19, 34, 38), 4f, new Color(0.12f, 0.35f, 0.25f), 3f);
				Kit.RoundRect(this, new Rect2(-9, -9, 18, 18), 2f, dark, 2f);
				DrawRect(new Rect2(-5, -5, 10, 10), new Color(glow, pulse));
				break;
			case 2: // Thruster coil.
				Kit.RoundRect(this, new Rect2(-20, -8, 8, 22), 2f, metal, 2.5f);
				Kit.RoundRect(this, new Rect2(12, -8, 8, 22), 2f, metal, 2.5f);
				for (int i = 0; i < 5; i++)
				{
					float x = -12 + i * 6;
					DrawLine(new Vector2(x, -14), new Vector2(x + 4, 18), Kit.Ink, 6f, true);
					DrawLine(new Vector2(x, -14), new Vector2(x + 4, 18), glow.Lerp(Colors.White, pulse * 0.4f), 3f, true);
				}
				Kit.Poly(this, new[] { new Vector2(-12, 16), new Vector2(12, 16), new Vector2(18, 26), new Vector2(-18, 26) }, dark, 2.5f);
				break;
			default: // Fuel canister.
				Kit.RoundRect(this, new Rect2(-14, -22, 28, 46), 9f, new Color(0.85f, 0.3f, 0.6f), 3f);
				Kit.RoundRect(this, new Rect2(-5, -30, 10, 9), 2f, metal, 2f);
				DrawRect(new Rect2(-14, -4, 28, 8), dark);
				Kit.Ellipse(this, new Vector2(-4, -10), new Vector2(3, 7), new Color(1, 1, 1, 0.5f), 0f);
				DrawCircle(new Vector2(0, 12), 5f, new Color(glow.Lightened(0.4f), pulse));
				break;
		}
	}
}
