using Godot;

namespace PogoPatrol;

/// <summary>
/// The hero. The local player runs its own physics and streams its state to the
/// other peers, where it appears as a smoothed puppet.
/// </summary>
public partial class Player : CharacterBody2D
{
	[Signal] public delegate void DiedEventHandler();

	public const float WalkSpeed = 390f;
	public const float GroundAccel = 3200f;
	public const float AirAccel = 1900f;
	public const float Gravity = 2600f;
	public const float MaxFall = 1500f;
	public const float JumpVel = 1100f;
	public const float JumpCut = 420f;
	public const float PogoVel = 1240f;
	public const float SuperPogoVel = 1580f;
	public const float ShotSpeed = 1250f;
	public const float Height = 92f;
	public const float HalfWidth = 18f;

	public static readonly Color[] SuitColors =
	{
		new(1f, 0.48f, 0.1f), new(0.2f, 0.55f, 1f), new(0.25f, 0.85f, 0.35f), new(0.95f, 0.35f, 0.75f),
	};

	public long PeerId = 1;
	public bool IsLocal = true;
	public int ColorIndex;
	public Level Level;

	public bool Pogo;
	public bool Dead;
	public bool Boarded;
	public bool ControlsEnabled = true;
	public float Invuln;
	public int Facing = 1;

	// Animation state shared with the puppet path.
	public bool OnFloorNow;
	public float ShootT;
	public bool AimUp;
	public float Compress;

	HeroArt _art;
	Label _tag;
	float _deadT;
	Vector2 _deathVel;
	bool _diedSent;
	float _fireCd;
	float _coyote;
	float _jumpBuffer;
	bool _jumping;
	float _dropT;
	float _bumpCd;
	float _netT;
	Vector2 _netPos;
	Vector2 _netVel;

	public Rect2 Hitbox => new(GlobalPosition.X - HalfWidth, GlobalPosition.Y - Height, HalfWidth * 2f, Height);

	public override void _Ready()
	{
		AddToGroup("player");
		CollisionLayer = Kit.PlayerLayer;
		CollisionMask = Kit.WorldLayer | Kit.LedgeLayer;
		FloorSnapLength = 10f;
		FloorMaxAngle = Mathf.DegToRad(50f);
		AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(HalfWidth * 2f, Height) },
			Position = new Vector2(0, -Height / 2f),
		});
		_art = new HeroArt { Hero = this, ZIndex = 5 };
		AddChild(_art);
		if (!IsLocal)
		{
			_tag = new Label
			{
				Text = $"P{ColorIndex + 1}",
				Position = new Vector2(-40, -150),
				Size = new Vector2(80, 30),
				HorizontalAlignment = HorizontalAlignment.Center,
				LabelSettings = new LabelSettings
				{
					Font = Kit.Font,
					FontSize = 22,
					FontColor = SuitColors[ColorIndex % SuitColors.Length].Lightened(0.3f),
					OutlineSize = 6,
					OutlineColor = Colors.Black,
				},
			};
			AddChild(_tag);
			CollisionLayer = 0;
			CollisionMask = 0;
		}
		_netPos = GlobalPosition;
	}

	public override void _PhysicsProcess(double deltaD)
	{
		float delta = (float)deltaD;
		if (!IsLocal)
		{
			PuppetProcess(delta);
			return;
		}
		ShootT = Mathf.Max(ShootT - delta, 0f);
		if (Dead)
		{
			DeathProcess(delta);
		}
		else if (!Boarded)
		{
			Move(delta);
			CheckEnemies();
		}
		_netT -= delta;
		if (_netT <= 0f && Net.I.IsOnline())
		{
			_netT = 1f / 30f;
			Level.SendPlayerState(NetState());
		}
	}

	void Move(float delta)
	{
		Invuln = Mathf.Max(Invuln - delta, 0f);
		_fireCd -= delta;
		_bumpCd -= delta;
		bool ctl = ControlsEnabled;
		float dir = ctl ? Input.GetAxis("move_left", "move_right") : 0f;
		AimUp = ctl && Input.IsActionPressed("look_up");
		bool down = ctl && Input.IsActionPressed("look_down");
		bool jumpHeld = ctl && Input.IsActionPressed("jump");

		if (ctl && Input.IsActionJustPressed("pogo"))
		{
			Pogo = !Pogo;
			Sfx.I.Play("toggle");
		}
		if (dir != 0f)
			Facing = dir > 0f ? 1 : -1;

		var v = Velocity;
		bool onFloor = IsOnFloor();
		_coyote = onFloor ? 0.09f : _coyote - delta;
		_jumpBuffer = ctl && Input.IsActionJustPressed("jump") ? 0.12f : _jumpBuffer - delta;

		float accel = onFloor && !Pogo ? GroundAccel : AirAccel;
		v.X = Mathf.MoveToward(v.X, dir * WalkSpeed, accel * delta);

		if (Pogo && onFloor)
		{
			// Bounce on every landing; holding jump gives a super bounce.
			bool super = jumpHeld;
			v.Y = -(super ? SuperPogoVel : PogoVel);
			Compress = 1f;
			_jumping = false;
			Sfx.I.Play(super ? "superpogo" : "pogo", super ? 0f : -6f);
		}
		else if (_jumpBuffer > 0f && _coyote > 0f && !Pogo)
		{
			_jumpBuffer = 0f;
			_coyote = 0f;
			if (down && OnLedge())
			{
				// Drop down through a one-way ledge.
				_dropT = 0.22f;
				v.Y = 120f;
			}
			else
			{
				v.Y = -JumpVel;
				_jumping = true;
				Sfx.I.Play("jump", -4f);
			}
		}
		if (_jumping && v.Y < -JumpCut && !jumpHeld)
			v.Y = -JumpCut;
		if (v.Y >= 0f)
			_jumping = false;

		v.Y = Mathf.Min(v.Y + Gravity * delta, MaxFall);
		_dropT -= delta;
		CollisionMask = _dropT > 0f ? Kit.WorldLayer : Kit.WorldLayer | Kit.LedgeLayer;

		Velocity = v;
		MoveAndSlide();
		if (IsOnCeiling() && Velocity.Y < 0f)
			Velocity = new Vector2(Velocity.X, 0f);
		OnFloorNow = IsOnFloor();
		Compress = Mathf.MoveToward(Compress, 0f, delta * 5f);

		if (ctl && Input.IsActionJustPressed("fire") && _fireCd <= 0f)
			Fire();

		if (GlobalPosition.Y > LevelMap.H * Kit.T + 200f)
			Die(true, "fell");
	}

	bool OnLedge()
	{
		var p = GlobalPosition + new Vector2(0, 4f);
		var map = Level.Map;
		int cy = Mathf.FloorToInt(p.Y / Kit.T);
		for (int dx = -1; dx <= 1; dx++)
		{
			int cx = Mathf.FloorToInt((p.X + dx * HalfWidth) / Kit.T);
			if (map.Solid(cx, cy))
				return false;
		}
		return map.At(Mathf.FloorToInt(p.X / Kit.T), cy) == '=';
	}

	public void Fire()
	{
		_fireCd = 0.22f;
		if (!GameState.I.UseAmmo())
		{
			Sfx.I.Play("empty");
			GameState.I.Say("Out of charge! Look for blaster cells.");
			return;
		}
		ShootT = 0.25f;
		var dirV = AimUp ? Vector2.Up : new Vector2(Facing, 0);
		var origin = GlobalPosition + (AimUp ? new Vector2(Facing * 10f, -118f) : new Vector2(Facing * 46f, -58f));
		Level.SpawnShot(origin, dirV * ShotSpeed, true, true);
		Sfx.I.Play("shoot");
	}

	void CheckEnemies()
	{
		if (Invuln > 0f)
			return;
		var me = Hitbox;
		for (int i = 0; i < Level.Enemies.Count; i++)
		{
			var node = Level.Enemies[i];
			if (!IsInstanceValid(node))
				continue;
			var e = (IEnemy)node;
			if (!e.Alive() || !me.Intersects(e.Hitbox()))
				continue;
			var box = e.Hitbox();
			bool fromAbove = Velocity.Y > 0f && me.End.Y < box.Position.Y + 26f;
			switch (node)
			{
				case Glorb g:
					if (fromAbove)
					{
						if (g.State == Glorb.Roam)
							Level.Request("stomp", i);
						g.StompFeedback();
						Bounce();
					}
					else if (g.State == Glorb.Roam && _bumpCd <= 0f)
					{
						// Glorbs are harmless, but pushy.
						_bumpCd = 0.35f;
						float side = Mathf.Sign(GlobalPosition.X - g.GlobalPosition.X);
						Velocity = new Vector2((side == 0f ? 1f : side) * 620f, Mathf.Min(Velocity.Y, -260f));
						Sfx.I.Play("boing", -6f);
					}
					break;
				case Klanker k:
					if (fromAbove)
					{
						k.BonkFeedback();
						Bounce();
					}
					else
					{
						Die(false, "klanker");
					}
					break;
				default:
					Die(false, "drone");
					break;
			}
		}
	}

	void Bounce()
	{
		bool super = Input.IsActionPressed("jump") && ControlsEnabled;
		Velocity = new Vector2(Velocity.X, -(Pogo ? (super ? SuperPogoVel : PogoVel) : 820f));
		Compress = 1f;
	}

	public void HitByShot() => Die(false, "shot");

	public void Die(bool force = false, string reason = "hit")
	{
		if (Dead || Boarded || (!force && Invuln > 0f))
			return;
		Dead = true;
		_diedSent = false;
		_deadT = 0f;
		_deathVel = new Vector2(-Facing * 160f, -1000f);
		Velocity = Vector2.Zero;
		CollisionMask = 0;
		Sfx.I.Play("death");
		if (IsLocal)
		{
			Input.VibrateHandheld(220);
			GameState.I.Say(reason switch
			{
				"fell" => "Watch your step!",
				"spikes" => "Ouch! Crystal spikes!",
				"acid" => "Acid! Not a good swimming pool.",
				_ => "Zapped!",
			});
		}
	}

	void DeathProcess(float delta)
	{
		// Classic exit: fly up and off the screen.
		_deadT += delta;
		_deathVel.Y += Gravity * 0.6f * delta;
		GlobalPosition += _deathVel * delta;
		if (_deadT > 1.6f && !_diedSent)
		{
			_diedSent = true;
			EmitSignal(SignalName.Died);
		}
	}

	public void Respawn(Vector2 pos)
	{
		Dead = false;
		Pogo = false;
		GlobalPosition = pos;
		Velocity = Vector2.Zero;
		Invuln = 2.2f;
		CollisionMask = Kit.WorldLayer | Kit.LedgeLayer;
		_art.Rotation = 0f;
	}

	public void Board()
	{
		Boarded = true;
		Visible = false;
	}

	// --- networking ----------------------------------------------------------------

	Godot.Collections.Array NetState() => new()
	{
		GlobalPosition, Velocity, Facing, Pogo, Dead, OnFloorNow, ShootT > 0f, AimUp, Boarded || !Visible, Invuln > 0f,
	};

	public void ApplyNetState(Godot.Collections.Array s)
	{
		_netPos = s[0].AsVector2();
		_netVel = s[1].AsVector2();
		Facing = s[2].AsInt32();
		bool pogo = s[3].AsBool();
		if (pogo && !Pogo)
			Compress = 1f;
		Pogo = pogo;
		bool wasDead = Dead;
		Dead = s[4].AsBool();
		bool floor = s[5].AsBool();
		if (Pogo && floor && !OnFloorNow)
			Compress = 1f;
		OnFloorNow = floor;
		if (s[6].AsBool())
			ShootT = 0.25f;
		AimUp = s[7].AsBool();
		Visible = !s[8].AsBool();
		Invuln = s[9].AsBool() ? 1f : 0f;
		if (wasDead && !Dead)
		{
			GlobalPosition = _netPos;
			_art.Rotation = 0f;
		}
	}

	void PuppetProcess(float delta)
	{
		// Extrapolate a little with the sent velocity, then ease toward it.
		_netPos += _netVel * delta;
		GlobalPosition = GlobalPosition.DistanceTo(_netPos) > 300f
			? _netPos
			: GlobalPosition.Lerp(_netPos, 1f - Mathf.Exp(-18f * delta));
		Velocity = _netVel;
		ShootT = Mathf.Max(ShootT - delta, 0f);
		Compress = Mathf.MoveToward(Compress, 0f, delta * 5f);
	}

	public override void _Process(double delta)
	{
		_art.Scale = new Vector2(Facing * 1.1f, 1.1f);
		if (_tag != null)
			_tag.Visible = Visible && !Dead;
	}
}

/// <summary>Draws the hero in code: bubble helmet, jumpsuit in the player's colour, jetpack, blaster and pogo stick.</summary>
public partial class HeroArt : Node2D
{
	public Player Hero;

	float _t;
	float _run;
	float _blinkT = 2f;
	float _ant;
	float _antVel;
	float _flash;

	public override void _Process(double deltaD)
	{
		float delta = (float)deltaD;
		var p = Hero;
		_t += delta;
		float speed = Mathf.Abs(p.Velocity.X);
		if (p.OnFloorNow && !p.Pogo)
			_run += delta * speed * 0.034f;
		_blinkT -= delta;
		if (_blinkT < -0.12f)
			_blinkT = (float)GD.RandRange(1.5, 4.0);
		// Springy antenna that lags behind movement.
		float target = -p.Velocity.X * 0.0009f * p.Facing + p.Velocity.Y * 0.0004f;
		_antVel += ((target - _ant) * 160f - _antVel * 9f) * delta;
		_ant += _antVel * delta;
		if (p.Dead)
			Rotation += delta * 9f * -p.Facing;
		_flash = p.Invuln > 0f && !p.Dead ? _flash + delta : 0f;
		Modulate = _flash > 0f && Mathf.PosMod(_flash, 0.16f) < 0.07f ? new Color(1, 1, 1, 0.35f) : Colors.White;
		QueueRedraw();
	}

	public override void _Draw()
	{
		var p = Hero;
		var suit = Player.SuitColors[p.ColorIndex % Player.SuitColors.Length];
		var suitDark = suit.Darkened(0.35f);
		var boot = new Color(0.25f, 0.22f, 0.3f);
		var glove = new Color(0.92f, 0.92f, 0.95f);
		bool air = !p.OnFloorNow;
		bool pogo = p.Pogo;
		float vy = p.Velocity.Y;
		float runAmt = Mathf.Clamp(Mathf.Abs(p.Velocity.X) / Player.WalkSpeed, 0f, 1f);

		// --- pose ---
		float lift = pogo ? 26f - p.Compress * 10f : 0f;
		Vector2 footB, footF;
		float hipY;
		if (p.Dead)
		{
			footB = new Vector2(-12, -6);
			footF = new Vector2(14, -14);
			hipY = -40f;
		}
		else if (pogo)
		{
			footB = new Vector2(-6, -lift);
			footF = new Vector2(10, -lift);
			hipY = -lift - 32f + p.Compress * 6f;
		}
		else if (air)
		{
			footB = new Vector2(-10, -4);
			footF = new Vector2(12, vy < 0 ? -18 : -10);
			hipY = -40f;
		}
		else
		{
			float s = Mathf.Sin(_run) * runAmt;
			float c = Mathf.Cos(_run) * runAmt;
			footB = new Vector2(-s * 16f - 2f, -Mathf.Max(0f, c) * 12f);
			footF = new Vector2(s * 16f + 4f, -Mathf.Max(0f, -c) * 12f);
			hipY = -40f + Mathf.Abs(Mathf.Sin(_run)) * runAmt * 3f + Mathf.Sin(_t * 2.2f) * (1f - runAmt) * 0.8f;
		}
		var hip = new Vector2(0, hipY);
		var chest = new Vector2(2, hipY - 22f);
		var head = new Vector2(4, hipY - 44f);
		float lean = air || pogo ? 0f : runAmt * 4f;
		chest.X += lean;
		head.X += lean * 1.4f;

		// --- pogo stick (behind the near leg) ---
		if (pogo)
		{
			float tipY = 0f;
			float springTop = -lift + 2f;
			var shaftX = 8f;
			Kit.Capsule(this, new Vector2(shaftX, hipY - 34f), new Vector2(shaftX, springTop - 4f), 3.5f, new Color(0.75f, 0.77f, 0.8f), 2.5f);
			// Spring coil.
			int coils = 5;
			for (int i = 0; i < coils; i++)
			{
				float y0 = Mathf.Lerp(springTop, tipY - 8f, i / (float)coils);
				float y1 = Mathf.Lerp(springTop, tipY - 8f, (i + 0.5f) / coils);
				DrawLine(new Vector2(shaftX - 7, y0), new Vector2(shaftX + 7, y1), Kit.Ink, 4f, true);
				DrawLine(new Vector2(shaftX - 7, y0), new Vector2(shaftX + 7, y1), new Color(0.85f, 0.85f, 0.9f), 2f, true);
			}
			Kit.RoundRect(this, new Rect2(shaftX - 4, tipY - 9, 8, 10), 3f, new Color(0.15f, 0.15f, 0.15f), 2f);
			Kit.RoundRect(this, new Rect2(shaftX - 16, -lift - 1, 32, 6), 2f, new Color(0.55f, 0.57f, 0.6f), 2f);
			Kit.Capsule(this, new Vector2(shaftX - 12, hipY - 34f), new Vector2(shaftX + 12, hipY - 34f), 3.5f, new Color(0.2f, 0.2f, 0.22f), 2f);
		}

		// --- far arm, far leg, jetpack ---
		var shoulderB = chest + new Vector2(-4, -6);
		var handB = pogo ? new Vector2(-2, hipY - 34f) : hip + new Vector2(-6 - Mathf.Sin(_run) * runAmt * 10f, 2f);
		if (air && !pogo && !p.Dead)
			handB = shoulderB + new Vector2(-16, -12);
		Limb(shoulderB, handB, 13f, 13f, 5.5f, suitDark, glove, -1f);
		Limb(hip + new Vector2(-4, 0), footB, 18f, 18f, 7f, suitDark, null, 1f);
		Boot(footB, boot.Darkened(0.2f));

		var pack = new Rect2(chest.X - 26, chest.Y - 10, 13, 26);
		Kit.RoundRect(this, pack, 4f, new Color(0.62f, 0.64f, 0.7f), 2.5f);
		DrawRect(new Rect2(pack.Position.X + 3, pack.Position.Y + 5, 7, 3), new Color(1f, 0.55f, 0.15f));
		if (air && !p.Dead && vy < 200f)
		{
			float f = 10f + Mathf.Sin(_t * 40f) * 4f;
			var fp = new[] { new Vector2(pack.Position.X + 2, pack.End.Y), new Vector2(pack.Position.X + 6.5f, pack.End.Y + f + 8), new Vector2(pack.End.X - 2, pack.End.Y) };
			DrawColoredPolygon(fp, new Color(1f, 0.6f, 0.15f, 0.9f));
			DrawColoredPolygon(new[] { fp[0] + new Vector2(2, 0), fp[1] - new Vector2(0, 7), fp[2] - new Vector2(2, 0) }, new Color(1f, 0.95f, 0.6f));
		}

		// --- torso ---
		var torso = new Rect2(chest.X - 14, chest.Y - 12, 28, hipY + 4 - (chest.Y - 12));
		Kit.RoundRect(this, torso, 9f, suit, 3f);
		DrawRect(new Rect2(torso.Position.X + 2, hipY - 6, torso.Size.X - 4, 6), new Color(0.22f, 0.18f, 0.22f));
		DrawRect(new Rect2(chest.X + 2, hipY - 6, 7, 6), new Color(0.9f, 0.8f, 0.3f));
		Kit.Circle(this, chest + new Vector2(5, 0), 5f, new Color(0.95f, 0.97f, 1f), 2f);
		DrawCircle(chest + new Vector2(5, 0), 2.5f, suit.Lightened(0.2f));

		// --- near leg ---
		Limb(hip + new Vector2(4, 0), footF, 18f, 18f, 7.5f, suit, null, 1f);
		Boot(footF, boot);

		// --- head in its bubble helmet ---
		DrawHead(head, p);

		// --- near arm with the blaster ---
		var shoulderF = chest + new Vector2(4, -6);
		Vector2 handF;
		float gunAngle = 0f;
		bool showGun = p.ShootT > 0f || p.AimUp;
		if (p.Dead)
			handF = shoulderF + new Vector2(16, -16);
		else if (p.AimUp && !pogo)
		{
			handF = shoulderF + new Vector2(6, -26);
			gunAngle = -Mathf.Pi / 2f;
		}
		else if (showGun)
			handF = shoulderF + new Vector2(24, 10);
		else if (pogo)
			handF = new Vector2(16, hipY - 34f);
		else if (air)
			handF = shoulderF + new Vector2(16, -14);
		else
			handF = hip + new Vector2(8 + Mathf.Sin(_run) * runAmt * 12f, 0f);
		Limb(shoulderF, handF, 13f, 13f, 6f, suit, glove, -1f);
		if (showGun && !p.Dead)
			DrawGun(handF, gunAngle, p.ShootT);
	}

	void Limb(Vector2 a, Vector2 b, float l1, float l2, float r, Color c, Color? hand, float bend)
	{
		var j = Kit.Joint(a, b, l1, l2, bend);
		Kit.Capsule(this, a, j, r, c, 2.5f);
		Kit.Capsule(this, j, b, r * 0.92f, c, 2.5f);
		DrawCircle(j, r * 0.9f, c);
		if (hand is Color h)
			Kit.Circle(this, b, r * 0.95f, h, 2.5f);
	}

	void Boot(Vector2 foot, Color c)
	{
		Kit.Ellipse(this, foot + new Vector2(4, -5), new Vector2(11, 6.5f), c, 2.5f);
		DrawRect(new Rect2(foot.X - 6, foot.Y - 2, 21, 3), new Color(0.9f, 0.9f, 0.92f));
	}

	void DrawGun(Vector2 hand, float angle, float shootT)
	{
		var xf = new Transform2D(angle, hand);
		Vector2 P(float x, float y) => xf * new Vector2(x, y);
		Kit.Poly(this, new[] { P(-4, -6), P(18, -6), P(18, 4), P(4, 4), P(2, 12), P(-5, 12) }, new Color(0.85f, 0.2f, 0.18f), 2.5f);
		Kit.Poly(this, new[] { P(18, -4), P(28, -3), P(28, 2), P(18, 3) }, new Color(0.75f, 0.78f, 0.82f), 2f);
		DrawCircle(P(30, -0.5f), 3f, new Color(0.5f, 1f, 1f));
		if (shootT > 0.12f)
			DrawCircle(P(32, -0.5f), 9f * (shootT - 0.1f) / 0.15f, new Color(0.6f, 1f, 1f, 0.8f));
	}

	void DrawHead(Vector2 c, Player p)
	{
		var skin = new Color(1f, 0.8f, 0.66f);
		// Antenna on a spring.
		var baseP = c + new Vector2(-6, -24);
		float sway = _ant + Mathf.Sin(_t * 3f) * 0.05f;
		var tip = baseP + new Vector2(0, -20).Rotated(sway - 0.2f);
		var mid = baseP + new Vector2(0, -10).Rotated(sway * 0.5f - 0.1f);
		DrawPolyline(new[] { baseP, mid, tip }, Kit.Ink, 4.5f, true);
		DrawPolyline(new[] { baseP, mid, tip }, new Color(0.75f, 0.77f, 0.8f), 2f, true);
		Kit.Circle(this, tip, 4.5f, new Color(1f, 0.3f, 0.25f), 2f);
		DrawCircle(tip + new Vector2(-1.5f, -1.5f), 1.5f, new Color(1, 1, 1, 0.8f));

		// Collar and face.
		Kit.Ellipse(this, c + new Vector2(-1, 21), new Vector2(15, 6), new Color(0.7f, 0.72f, 0.78f), 2.5f);
		Kit.Circle(this, c + new Vector2(2, 1), 15f, skin, 2.5f);
		// Hair tuft.
		Kit.Poly(this, new[] { c + new Vector2(-13, -4), c + new Vector2(-9, -15), c + new Vector2(2, -17), c + new Vector2(14, -10), c + new Vector2(6, -9), c + new Vector2(0, -6), c + new Vector2(-6, -8) },
			new Color(0.55f, 0.32f, 0.16f), 1.5f);
		DrawCircle(c + new Vector2(12, 6), 3.5f, new Color(1f, 0.5f, 0.45f, 0.45f));
		if (p.Dead)
		{
			foreach (var e in new[] { c + new Vector2(5, -1), c + new Vector2(13, -1) })
			{
				DrawLine(e - new Vector2(3, 3), e + new Vector2(3, 3), Kit.Ink, 2.5f, true);
				DrawLine(e - new Vector2(3, -3), e + new Vector2(3, -3), Kit.Ink, 2.5f, true);
			}
			Kit.Circle(this, c + new Vector2(10, 9), 3.5f, new Color(0.35f, 0.1f, 0.1f), 1.5f);
		}
		else
		{
			bool blink = _blinkT < 0f;
			float look = p.AimUp ? -2f : 0f;
			foreach (var e in new[] { c + new Vector2(5, -1), c + new Vector2(13, -1) })
			{
				if (blink)
				{
					DrawLine(e - new Vector2(3.5f, 0), e + new Vector2(3.5f, 0), Kit.Ink, 2.5f, true);
					continue;
				}
				Kit.Ellipse(this, e, new Vector2(3.6f, 4.6f), Colors.White, 1.5f);
				DrawCircle(e + new Vector2(1.2f, look + 0.5f), 2.2f, new Color(0.15f, 0.35f, 0.7f));
				DrawCircle(e + new Vector2(1.2f, look + 0.5f), 1f, Kit.Ink);
			}
			// Grin.
			DrawArc(c + new Vector2(10, 5), 5.5f, 0.3f, Mathf.Pi - 0.5f, 10, Kit.Ink, 2.2f, true);
		}

		// Glass bubble with a highlight.
		DrawCircle(c, 25f, new Color(0.65f, 0.9f, 1f, 0.16f), true, -1f, true);
		DrawArc(c, 25f, 0, Mathf.Tau, 48, Kit.Ink, 3.5f, true);
		DrawArc(c, 23.5f, 0, Mathf.Tau, 48, new Color(0.85f, 0.97f, 1f, 0.8f), 1.5f, true);
		DrawArc(c, 19f, -2.7f, -1.7f, 12, new Color(1, 1, 1, 0.85f), 3.5f, true);
		DrawCircle(c + new Vector2(-12, -12), 2.2f, new Color(1, 1, 1, 0.9f));
	}
}
