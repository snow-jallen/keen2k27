using Godot;

namespace PogoPatrol;

/// <summary>
/// Hopping jelly alien. Harmless but pushy: it shoves players around, can be
/// stunned with a stomp, and the blaster knocks it out.
/// </summary>
public partial class Glorb : CharacterBody2D, IEnemy
{
	public const int Roam = 0;
	public const int Stunned = 1;
	public const int DeadState = 2;
	const float Gravity = 2200f;

	public int Idx { get; set; } = -1;
	public Level Level { get; set; }
	public int State = Roam;

	bool _host = true;
	int _dir = -1;
	float _hopT;
	float _stunT;
	float _deadT;
	float _squash;
	float _t;
	float _blinkT = 1f;
	float _stalk;
	float _stalkVel;
	float _prevVy;
	Vector2 _netPos;
	readonly RandomNumberGenerator _rng = new();

	public override void _Ready()
	{
		AddToGroup("enemy");
		CollisionLayer = Kit.EnemyLayer;
		CollisionMask = Kit.WorldLayer | Kit.LedgeLayer;
		AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new Vector2(46, 42) }, Position = new Vector2(0, -21) });
		_host = Multiplayer.IsServer();
		_rng.Seed = (ulong)(Idx * 7919 + 17);
		_hopT = _rng.RandfRange(0.3f, 1.4f);
		_t = _rng.RandfRange(0f, 10f);
		_netPos = GlobalPosition;
		ZIndex = 4;
	}

	public bool Alive() => State != DeadState;

	public Rect2 Hitbox() => new(GlobalPosition - new Vector2(26, 64), new Vector2(52, 64));

	public override void _PhysicsProcess(double deltaD)
	{
		float delta = (float)deltaD;
		_t += delta;
		if (!_host)
		{
			var prev = GlobalPosition;
			GlobalPosition = GlobalPosition.DistanceTo(_netPos) > 200f ? _netPos : GlobalPosition.Lerp(_netPos, 1f - Mathf.Exp(-16f * delta));
			Velocity = (GlobalPosition - prev) / Mathf.Max(delta, 0.001f);
			Landing();
			return;
		}
		var v = Velocity;
		v.Y = Mathf.Min(v.Y + Gravity * delta, 1400f);
		switch (State)
		{
			case Roam:
				if (IsOnFloor())
				{
					v.X = Mathf.MoveToward(v.X, 0f, 1800f * delta);
					_hopT -= delta;
					if (_hopT <= 0f)
					{
						var target = Level.NearestPlayer(GlobalPosition, 640f);
						if (target != null)
							_dir = target.GlobalPosition.X < GlobalPosition.X ? -1 : 1;
						else if (_rng.Randf() < 0.3f)
							_dir = -_dir;
						v = new Vector2(_dir * _rng.RandfRange(140f, 200f), -_rng.RandfRange(520f, 680f));
						_hopT = _rng.RandfRange(0.45f, 1.3f);
					}
				}
				if (IsOnWall())
				{
					_dir = -_dir;
					v.X = _dir * Mathf.Abs(v.X);
				}
				break;
			case Stunned:
				v.X = Mathf.MoveToward(v.X, 0f, 2400f * delta);
				_stunT -= delta;
				if (_stunT <= 0f)
					SetState(Roam);
				break;
			default:
				v.X = Mathf.MoveToward(v.X, 0f, 2400f * delta);
				_deadT += delta;
				if (_deadT > 1.4f)
					QueueFree();
				break;
		}
		Velocity = v;
		MoveAndSlide();
		Landing();
		if (GlobalPosition.Y > LevelMap.H * Kit.T + 300f)
			QueueFree();
	}

	void Landing()
	{
		if (_prevVy > 300f && Velocity.Y < 50f)
			_squash = Mathf.Clamp(_prevVy / 900f, 0.3f, 1f);
		_prevVy = Velocity.Y;
	}

	/// <summary>Host only: jumped on.</summary>
	public void Stomp()
	{
		if (State == Roam)
			SetState(Stunned);
	}

	/// <summary>Local squish when someone lands on it.</summary>
	public void StompFeedback()
	{
		_squash = 1f;
		Sfx.I.Play("boing", -4f);
	}

	public void ApplyHit()
	{
		if (State != DeadState)
			SetState(DeadState);
	}

	void SetState(int s)
	{
		if (s == State)
			return;
		State = s;
		if (s == Stunned)
		{
			_stunT = 4f;
			Sfx.I.Play("stun", -4f);
		}
		else if (s == DeadState)
		{
			_deadT = 0f;
			Sfx.I.Play("zap", -4f);
			Kit.Burst(GetParent(), GlobalPosition + new Vector2(0, -24), new Color(0.4f, 1f, 0.8f), 16, 380f);
			GetChild<CollisionShape2D>(0).SetDeferred(CollisionShape2D.PropertyName.Disabled, true);
		}
	}

	public Godot.Collections.Array NetState() => new() { GlobalPosition, _dir, State };

	public void ApplyNetState(Variant s)
	{
		if (s.VariantType == Variant.Type.Nil)
		{
			SetState(DeadState);
			return;
		}
		var a = s.AsGodotArray();
		_netPos = a[0].AsVector2();
		_dir = a[1].AsInt32();
		SetState(a[2].AsInt32());
	}

	// --- drawing ---------------------------------------------------------------------

	public override void _Process(double deltaD)
	{
		float delta = (float)deltaD;
		_squash = Mathf.MoveToward(_squash, 0f, delta * 4f);
		_blinkT -= delta;
		if (_blinkT < -0.12f)
			_blinkT = _rng.RandfRange(1.2f, 3.5f);
		float target = -Velocity.X * 0.0012f;
		_stalkVel += ((target - _stalk) * 140f - _stalkVel * 6f) * delta;
		_stalk += _stalkVel * delta;
		if (State == DeadState && !_host)
			_deadT += delta;
		QueueRedraw();
	}

	public override void _Draw()
	{
		bool dead = State == DeadState;
		bool stunned = State == Stunned;
		float stretch = Mathf.Clamp(-Velocity.Y / 1500f, -0.2f, 0.35f);
		float sx = 1f + _squash * 0.3f - stretch * 0.4f;
		float sy = 1f - _squash * 0.3f + stretch;
		if (dead)
		{
			sx = 1.5f;
			sy = 0.35f;
			Modulate = new Color(1, 1, 1, Mathf.Clamp(1.4f - _deadT, 0f, 1f));
		}
		float w = 25f * sx, h = 42f * sy;
		var jelly = new Color(0.36f, 0.92f, 0.72f, 0.9f);
		var dark = new Color(0.12f, 0.5f, 0.42f);

		// Dome body: flat bottom, round top.
		var pts = new Vector2[24];
		for (int i = 0; i < 24; i++)
		{
			float a = Mathf.Pi + Mathf.Pi * i / 23f;
			float wob = 1f + 0.04f * Mathf.Sin(_t * 6f + i);
			pts[i] = new Vector2(Mathf.Cos(a) * w * wob, -4f + Mathf.Sin(a) * h * wob);
		}
		pts[0].Y = 0;
		pts[^1].Y = 0;
		Kit.Ellipse(this, new Vector2(-w * 0.5f, -2), new Vector2(8, 4), dark, 2f);
		Kit.Ellipse(this, new Vector2(w * 0.5f, -2), new Vector2(8, 4), dark, 2f);
		Kit.Poly(this, pts, jelly, 3f);
		// Glowing core and floating bubbles.
		float pulse = 0.75f + 0.25f * Mathf.Sin(_t * 4f);
		DrawCircle(new Vector2(0, -h * 0.42f), 9f * sy + 2f, new Color(1f, 0.5f, 0.8f, 0.55f * pulse));
		DrawCircle(new Vector2(0, -h * 0.42f), 5f * sy + 1f, new Color(1f, 0.85f, 0.95f, 0.8f * pulse));
		for (int i = 0; i < 3; i++)
		{
			float bt = Mathf.PosMod(_t * 0.6f + i * 0.33f, 1f);
			DrawCircle(new Vector2(-12 + i * 11, -4 - bt * h * 0.8f), 2.2f, new Color(1, 1, 1, 0.5f * (1f - bt)));
		}
		DrawArc(new Vector2(-w * 0.35f, -h * 0.7f), 7f, Mathf.Pi * 1.1f, Mathf.Pi * 1.6f, 8, new Color(1, 1, 1, 0.7f), 3f, true);

		// Mouth facing the way it hops.
		var mouth = new Vector2(_dir * w * 0.45f, -h * 0.3f);
		if (dead || stunned)
			DrawArc(mouth, 5f, Mathf.Pi + 0.4f, Mathf.Tau - 0.4f, 8, Kit.Ink, 2.5f, true);
		else
		{
			Kit.Ellipse(this, mouth, new Vector2(6, 4.5f), new Color(0.35f, 0.08f, 0.15f), 2f);
			DrawCircle(mouth + new Vector2(0, 2), 2.5f, new Color(1f, 0.45f, 0.55f));
		}

		// Eyestalks on springs.
		for (int i = 0; i < 2; i++)
		{
			float side = i == 0 ? -1f : 1f;
			var baseP = new Vector2(side * w * 0.38f, -h + 6f);
			float sway = _stalk + side * 0.18f + (stunned ? Mathf.Sin(_t * 8f + i) * 0.4f : 0f);
			var eye = baseP + new Vector2(0, dead ? -6f : -20f).Rotated(sway);
			DrawLine(baseP, eye, Kit.Ink, 7f, true);
			DrawLine(baseP, eye, dark.Lightened(0.2f), 3.5f, true);
			Kit.Circle(this, eye, 7.5f, Colors.White, 2.5f);
			if (dead)
			{
				DrawLine(eye - new Vector2(3.5f, 3.5f), eye + new Vector2(3.5f, 3.5f), Kit.Ink, 2f, true);
				DrawLine(eye - new Vector2(3.5f, -3.5f), eye + new Vector2(3.5f, -3.5f), Kit.Ink, 2f, true);
			}
			else if (stunned)
			{
				DrawArc(eye, 3.5f, _t * 10f, _t * 10f + 4.5f, 10, Kit.Ink, 1.8f, true);
			}
			else if (_blinkT < 0f)
			{
				DrawLine(eye - new Vector2(5, 0), eye + new Vector2(5, 0), Kit.Ink, 2.5f, true);
			}
			else
			{
				DrawCircle(eye + new Vector2(_dir * 2.5f, 1f), 3.4f, new Color(0.3f, 0.1f, 0.4f));
				DrawCircle(eye + new Vector2(_dir * 2.5f - 1f, 0f), 1.2f, Colors.White);
			}
		}

		// Dizzy stars.
		if (stunned)
		{
			for (int i = 0; i < 3; i++)
			{
				float a = _t * 4f + i * Mathf.Tau / 3f;
				Star(this, new Vector2(Mathf.Cos(a) * 22f, -h - 26f + Mathf.Sin(a) * 6f), 6f, new Color(1f, 0.95f, 0.4f));
			}
		}
	}

	public static void Star(CanvasItem ci, Vector2 c, float r, Color col)
	{
		var pts = new Vector2[10];
		for (int i = 0; i < 10; i++)
		{
			float a = -Mathf.Pi / 2f + i * Mathf.Pi / 5f;
			pts[i] = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (i % 2 == 0 ? r : r * 0.45f);
		}
		Kit.Poly(ci, pts, col, 1.5f);
	}
}
