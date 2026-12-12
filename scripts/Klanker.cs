using Godot;

namespace PogoPatrol;

/// <summary>
/// Clanking scrap robot. Patrols its ledge, charges when it spots a player, and is
/// deadly to touch, though you can bounce off its head. Two blaster hits scrap it.
/// </summary>
public partial class Klanker : CharacterBody2D, IEnemy
{
	public const int Walk = 0;
	public const int Charge = 1;
	public const int DeadState = 2;
	const float Gravity = 2400f;
	const float WalkSpeed = 95f;
	const float ChargeSpeed = 290f;

	public int Idx { get; set; } = -1;
	public Level Level { get; set; }
	public int State = Walk;
	public int Hp = 2;

	bool _host = true;
	int _dir = -1;
	float _chargeT;
	float _deadT;
	float _hurtT;
	float _bonkT;
	float _step;
	float _t;
	Vector2 _netPos;
	CpuParticles2D _smoke;

	public override void _Ready()
	{
		AddToGroup("enemy");
		CollisionLayer = Kit.EnemyLayer;
		CollisionMask = Kit.WorldLayer | Kit.LedgeLayer;
		AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new Vector2(54, 100) }, Position = new Vector2(0, -50) });
		_host = Multiplayer.IsServer();
		_netPos = GlobalPosition;
		_t = Idx * 1.7f;
		ZIndex = 4;
		_smoke = new CpuParticles2D
		{
			Position = new Vector2(-10, -96),
			Amount = 14,
			Lifetime = 1.2f,
			Emitting = false,
			Direction = Vector2.Up,
			Spread = 20f,
			Gravity = new Vector2(0, -60),
			InitialVelocityMin = 30f,
			InitialVelocityMax = 60f,
			ScaleAmountMin = 6f,
			ScaleAmountMax = 12f,
			Color = new Color(0.25f, 0.22f, 0.22f, 0.6f),
		};
		AddChild(_smoke);
	}

	public bool Alive() => State != DeadState;

	public Rect2 Hitbox() => new(GlobalPosition - new Vector2(28, 102), new Vector2(56, 102));

	public override void _PhysicsProcess(double deltaD)
	{
		float delta = (float)deltaD;
		_t += delta;
		_hurtT -= delta;
		_bonkT -= delta;
		if (!_host)
		{
			var prev = GlobalPosition;
			GlobalPosition = GlobalPosition.DistanceTo(_netPos) > 200f ? _netPos : GlobalPosition.Lerp(_netPos, 1f - Mathf.Exp(-16f * delta));
			Velocity = (GlobalPosition - prev) / Mathf.Max(delta, 0.001f);
			Steps(delta);
			return;
		}
		var v = Velocity;
		v.Y = Mathf.Min(v.Y + Gravity * delta, 1400f);
		if (State == DeadState)
		{
			v.X = Mathf.MoveToward(v.X, 0f, 1500f * delta);
			_deadT += delta;
			if (_deadT > 2f)
				QueueFree();
		}
		else
		{
			var target = Level.NearestPlayer(GlobalPosition, 560f);
			if (target != null && Mathf.Abs(target.GlobalPosition.Y - GlobalPosition.Y) < 110f)
			{
				int want = target.GlobalPosition.X < GlobalPosition.X ? -1 : 1;
				if (State != Charge)
					Sfx.I.Play("clank", -2f);
				State = Charge;
				_dir = want;
				_chargeT = 1.2f;
			}
			else if (State == Charge)
			{
				_chargeT -= delta;
				if (_chargeT <= 0f)
					State = Walk;
			}
			if (IsOnFloor() && (IsOnWall() || !FloorAhead()))
				_dir = -_dir;
			v.X = _dir * (State == Charge ? ChargeSpeed : WalkSpeed);
		}
		Velocity = v;
		MoveAndSlide();
		Steps(delta);
	}

	bool FloorAhead()
	{
		var p = GlobalPosition + new Vector2(_dir * 34f, 8f);
		int cx = Mathf.FloorToInt(p.X / Kit.T), cy = Mathf.FloorToInt(p.Y / Kit.T);
		var t = Level.Map.At(cx, cy);
		return t is '#' or 'M' or '=' or '^';
	}

	void Steps(float delta)
	{
		float before = _step;
		_step += Mathf.Abs(Velocity.X) * delta * 0.06f;
		if (State != DeadState && Mathf.FloorToInt(before / Mathf.Pi) != Mathf.FloorToInt(_step / Mathf.Pi))
			Sfx.I.Play("clank", Level.VolumeAt(GlobalPosition) - 6f);
	}

	public void ApplyHit()
	{
		if (State == DeadState)
			return;
		Hp--;
		_hurtT = 0.25f;
		Sfx.I.Play("clank");
		if (Hp <= 0)
			Scrap();
	}

	void Scrap()
	{
		State = DeadState;
		_deadT = 0f;
		Sfx.I.Play("explode");
		Kit.Burst(GetParent(), GlobalPosition + new Vector2(0, -60), new Color(1f, 0.7f, 0.25f), 30, 520f, 8f);
		Kit.Burst(GetParent(), GlobalPosition + new Vector2(0, -60), new Color(0.35f, 0.3f, 0.3f), 16, 300f, 10f, 1f);
		GetChild<CollisionShape2D>(0).SetDeferred(CollisionShape2D.PropertyName.Disabled, true);
	}

	/// <summary>Local: someone bounced off its head.</summary>
	public void BonkFeedback()
	{
		_bonkT = 0.2f;
		Sfx.I.Play("clank");
	}

	public Godot.Collections.Array NetState() => new() { GlobalPosition, _dir, State, Hp };

	public void ApplyNetState(Variant s)
	{
		if (s.VariantType == Variant.Type.Nil)
		{
			Visible = false;
			return;
		}
		var a = s.AsGodotArray();
		_netPos = a[0].AsVector2();
		_dir = a[1].AsInt32();
		int hp = a[3].AsInt32();
		if (hp < Hp)
			_hurtT = 0.25f;
		Hp = hp;
		int st = a[2].AsInt32();
		if (st == DeadState && State != DeadState)
			Scrap();
		State = st;
	}

	// --- drawing ---------------------------------------------------------------------

	public override void _Process(double delta)
	{
		_smoke.Emitting = Hp == 1 && State != DeadState;
		if (State == DeadState)
			_deadT += _host ? 0f : (float)delta;
		QueueRedraw();
	}

	public override void _Draw()
	{
		if (State == DeadState)
		{
			DrawWreck();
			return;
		}
		var xf = new Transform2D(0f, Vector2.Zero).ScaledLocal(new Vector2(_dir, 1f));
		DrawSetTransformMatrix(xf);
		var rust = new Color(0.78f, 0.42f, 0.2f);
		var plate = new Color(0.55f, 0.52f, 0.5f);
		var darkMetal = new Color(0.28f, 0.27f, 0.3f);
		if (_hurtT > 0f)
		{
			rust = Colors.White;
			plate = Colors.White;
		}
		float bob = Mathf.Abs(Mathf.Sin(_step)) * 4f;
		float squash = _bonkT > 0f ? 6f : 0f;
		float bodyY = -40f - bob + squash;

		// Legs: pistons that step in turn.
		for (int i = 0; i < 2; i++)
		{
			float ph = _step + i * Mathf.Pi;
			var foot = new Vector2(Mathf.Sin(ph) * 13f + (i == 0 ? -10 : 10), -Mathf.Max(0f, Mathf.Cos(ph)) * 9f);
			var hip = new Vector2(i == 0 ? -12 : 12, bodyY + 2);
			var col = i == 0 ? darkMetal : plate.Darkened(0.2f);
			Kit.Capsule(this, hip, foot + new Vector2(0, -10), 6f, col, 2.5f);
			Kit.RoundRect(this, new Rect2(foot.X - 13, foot.Y - 12, 26, 12), 3f, darkMetal.Lightened(0.15f), 2.5f);
		}

		// Back arm.
		float swing = Mathf.Sin(_step) * 0.5f;
		Claw(new Vector2(-6, bodyY - 38), swing, darkMetal);

		// Body: a dented boiler with rivets and a grill.
		var body = new Rect2(-30, bodyY - 56, 60, 58);
		Kit.RoundRect(this, body, 10f, rust, 3f);
		DrawRect(new Rect2(body.Position.X + 4, body.Position.Y + 34, 52, 5), rust.Darkened(0.3f));
		for (int i = 0; i < 4; i++)
			DrawCircle(new Vector2(-22 + i * 14.5f, bodyY - 50), 2.2f, rust.Lightened(0.35f));
		for (int i = 0; i < 3; i++)
			DrawLine(new Vector2(-16, bodyY - 14 + i * 5), new Vector2(8, bodyY - 14 + i * 5), Kit.Ink, 2f);
		// Visor with a scanning eye.
		Kit.RoundRect(this, new Rect2(-24, bodyY - 46, 50, 16), 6f, new Color(0.1f, 0.1f, 0.14f), 2.5f);
		bool angry = State == Charge;
		float scan = angry ? 14f : Mathf.Sin(_t * 2f) * 12f;
		var eyeCol = angry ? new Color(1f, 0.25f, 0.15f) : new Color(1f, 0.85f, 0.2f);
		DrawCircle(new Vector2(scan, bodyY - 38), 9f, new Color(eyeCol, 0.3f));
		DrawRect(new Rect2(scan - 7, bodyY - 41, 14, 6), eyeCol);
		// Exhaust stack and antenna light.
		Kit.RoundRect(this, new Rect2(-24, bodyY - 70, 10, 16), 2f, plate, 2.5f);
		DrawLine(new Vector2(14, bodyY - 56), new Vector2(18, bodyY - 74), Kit.Ink, 4f, true);
		bool blink = Mathf.PosMod(_t, 0.8f) < (angry ? 0.6f : 0.2f);
		Kit.Circle(this, new Vector2(18, bodyY - 76), 4f, blink ? new Color(1f, 0.3f, 0.2f) : new Color(0.4f, 0.1f, 0.1f), 2f);

		// Front arm.
		Claw(new Vector2(8, bodyY - 36), -swing + (angry ? -0.9f : 0f), plate);
		DrawSetTransformMatrix(Transform2D.Identity);
	}

	void Claw(Vector2 shoulder, float ang, Color c)
	{
		var elbow = shoulder + new Vector2(6, 18).Rotated(ang);
		var hand = elbow + new Vector2(10, 12).Rotated(ang * 1.4f);
		Kit.Capsule(this, shoulder, elbow, 5f, c, 2.5f);
		Kit.Capsule(this, elbow, hand, 4.5f, c, 2.5f);
		DrawArc(hand + new Vector2(3, 2), 7f, -0.6f, 2.2f, 8, Kit.Ink, 5f, true);
		DrawArc(hand + new Vector2(3, 2), 7f, -0.6f, 2.2f, 8, c.Lightened(0.2f), 2.5f, true);
	}

	void DrawWreck()
	{
		var rust = new Color(0.55f, 0.3f, 0.16f);
		Kit.Poly(this, new[] { new Vector2(-34, 0), new Vector2(-26, -26), new Vector2(4, -34), new Vector2(30, -20), new Vector2(36, 0) }, rust, 3f);
		Kit.RoundRect(this, new Rect2(-20, -22, 30, 10), 4f, new Color(0.1f, 0.1f, 0.14f), 2f);
		Kit.Capsule(this, new Vector2(20, -6), new Vector2(46, -2), 5f, new Color(0.3f, 0.3f, 0.32f), 2.5f);
		Modulate = new Color(1, 1, 1, Mathf.Clamp(2f - _deadT, 0f, 1f));
	}
}
