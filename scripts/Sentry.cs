using Godot;

namespace PogoPatrol;

/// <summary>
/// Hovering sentry drone. Patrols back and forth, charges its lens and fires at
/// players it can see. Deadly to touch; three blaster hits bring it down.
/// </summary>
public partial class Sentry : Node2D, IEnemy
{
	public const int Patrol = 0;
	public const int DeadState = 2;
	const float Speed = 110f;
	const float SightRange = 760f;
	const float ShotSpeed = 560f;

	public int Idx { get; set; } = -1;
	public Level Level { get; set; }
	public Vector2 Home;
	public float Range = 300f;
	public int State = Patrol;
	public int Hp = 3;

	bool _host = true;
	int _dir = 1;
	float _shootCd = 1.5f;
	float _charge;
	float _aim;
	float _t;
	float _deadT;
	float _hurtT;
	float _fallVy;
	Vector2 _netPos;
	CpuParticles2D _smoke;

	public override void _Ready()
	{
		AddToGroup("enemy");
		_host = Multiplayer.IsServer();
		_netPos = GlobalPosition;
		_t = Idx * 2.3f;
		ZIndex = 6;
		_smoke = new CpuParticles2D
		{
			Amount = 16,
			Lifetime = 1.1f,
			Emitting = false,
			Direction = Vector2.Up,
			Spread = 25f,
			Gravity = new Vector2(0, -50),
			InitialVelocityMin = 20f,
			InitialVelocityMax = 50f,
			Texture = Kit.Puff,
			ScaleAmountMin = 0.5f,
			ScaleAmountMax = 1.1f,
			Color = new Color(0.2f, 0.2f, 0.22f, 0.55f),
		};
		AddChild(_smoke);
	}

	public bool Alive() => State != DeadState;

	public Rect2 Hitbox() => new(GlobalPosition - new Vector2(34, 26), new Vector2(68, 50));

	public override void _PhysicsProcess(double deltaD)
	{
		float delta = (float)deltaD;
		_t += delta;
		_hurtT -= delta;
		if (!_host)
		{
			GlobalPosition = GlobalPosition.DistanceTo(_netPos) > 200f ? _netPos : GlobalPosition.Lerp(_netPos, 1f - Mathf.Exp(-14f * delta));
			return;
		}
		if (State == DeadState)
		{
			// Spin down and crash.
			_deadT += delta;
			_fallVy += 1800f * delta;
			var next = GlobalPosition + new Vector2(0, _fallVy * delta);
			if (!Level.SolidAt(next + new Vector2(0, 20)))
				GlobalPosition = next;
			if (_deadT > 1.3f)
			{
				Kit.Burst(GetParent(), GlobalPosition, new Color(1f, 0.6f, 0.2f), 24, 450f, 8f);
				Sfx.I.Play("explode", Level.VolumeAt(GlobalPosition));
				QueueFree();
			}
			return;
		}
		var x = GlobalPosition.X + _dir * Speed * delta;
		if (x > Home.X + Range || Level.SolidAt(new Vector2(x + 40f, GlobalPosition.Y)))
			_dir = -1;
		else if (x < Home.X - Range || Level.SolidAt(new Vector2(x - 40f, GlobalPosition.Y)))
			_dir = 1;
		GlobalPosition = new Vector2(x, Home.Y + Mathf.Sin(_t * 2.2f) * 12f);

		var target = Level.NearestPlayer(GlobalPosition, SightRange, true);
		if (target != null)
		{
			var to = target.GlobalPosition + new Vector2(0, -50) - GlobalPosition;
			_aim = Mathf.LerpAngle(_aim, to.Angle(), 1f - Mathf.Exp(-6f * delta));
			_shootCd -= delta;
			if (_shootCd <= 0f)
			{
				_shootCd = 1.9f;
				var dir = Vector2.FromAngle(_aim);
				Level.SpawnShot(GlobalPosition + dir * 30f, dir * ShotSpeed, false, true);
			}
		}
		else
		{
			_aim = Mathf.LerpAngle(_aim, _dir > 0 ? 0.35f : Mathf.Pi - 0.35f, 1f - Mathf.Exp(-3f * delta));
			_shootCd = Mathf.Max(_shootCd, 0.8f);
		}
		_charge = 1f - Mathf.Clamp(_shootCd / 0.7f, 0f, 1f);
	}

	public void ApplyHit()
	{
		if (State == DeadState)
			return;
		Hp--;
		_hurtT = 0.2f;
		Sfx.I.Play("clank");
		if (Hp <= 0)
		{
			State = DeadState;
			_fallVy = -200f;
			Sfx.I.Play("zap");
		}
	}

	public Godot.Collections.Array NetState() => new() { GlobalPosition, State, Hp, _charge, _aim };

	public void ApplyNetState(Variant s)
	{
		if (s.VariantType == Variant.Type.Nil)
		{
			if (Visible)
			{
				Kit.Burst(GetParent(), GlobalPosition, new Color(1f, 0.6f, 0.2f), 24, 450f, 8f);
				Sfx.I.Play("explode", Level.VolumeAt(GlobalPosition));
			}
			Visible = false;
			return;
		}
		var a = s.AsGodotArray();
		_netPos = a[0].AsVector2();
		State = a[1].AsInt32();
		int hp = a[2].AsInt32();
		if (hp < Hp)
			_hurtT = 0.2f;
		Hp = hp;
		_charge = a[3].AsSingle();
		_aim = a[4].AsSingle();
	}

	// --- drawing ---------------------------------------------------------------------

	public override void _Process(double delta)
	{
		_smoke.Emitting = Hp < 3;
		if (State == DeadState)
			Rotation += (float)delta * 12f;
		QueueRedraw();
	}

	public override void _Draw()
	{
		var hull = _hurtT > 0f ? Colors.White : new Color(0.6f, 0.63f, 0.7f);
		var dark = new Color(0.25f, 0.26f, 0.3f);
		bool dead = State == DeadState;

		// Rotors on struts.
		for (int i = -1; i <= 1; i += 2)
		{
			var hub = new Vector2(i * 30, -26);
			DrawLine(new Vector2(i * 18, -12), hub, Kit.Ink, 6f, true);
			DrawLine(new Vector2(i * 18, -12), hub, dark, 3f, true);
			float blade = dead ? 18f : Mathf.Abs(Mathf.Sin(_t * 38f + i)) * 22f + 3f;
			Kit.Ellipse(this, hub, new Vector2(blade, 3f), new Color(0.8f, 0.85f, 0.9f, 0.75f), 1.5f);
			Kit.Circle(this, hub, 3.5f, dark, 1.5f);
		}

		// Thruster flame.
		if (!dead)
		{
			float f = 14f + Mathf.Sin(_t * 30f) * 5f;
			DrawColoredPolygon(new[] { new Vector2(-8, 18), new Vector2(0, 18 + f), new Vector2(8, 18) }, new Color(0.4f, 0.8f, 1f, 0.85f));
			DrawColoredPolygon(new[] { new Vector2(-4, 18), new Vector2(0, 12 + f), new Vector2(4, 18) }, new Color(0.9f, 1f, 1f));
		}

		// Hull with an armoured brow.
		Kit.Ellipse(this, Vector2.Zero, new Vector2(34, 21), hull, 3f);
		Kit.RoundRect(this, new Rect2(-10, 12, 20, 8), 3f, dark, 2.5f);
		Kit.Poly(this, new[] { new Vector2(-30, -6), new Vector2(-20, -20), new Vector2(20, -20), new Vector2(30, -6), new Vector2(0, -10) }, hull.Darkened(0.25f), 2.5f);
		DrawArc(Vector2.Zero, 28f, 0.3f, 2.8f, 16, new Color(1, 1, 1, 0.25f), 3f, true);

		// Lens that brightens as it charges a shot.
		var lensPos = Vector2.FromAngle(_aim) * new Vector2(16, 8) + new Vector2(0, 2);
		var lens = new Color(1f, 0.25f, 0.2f).Lerp(new Color(1f, 0.95f, 0.8f), _charge);
		if (dead)
			lens = new Color(0.2f, 0.1f, 0.1f);
		Kit.Circle(this, lensPos, 11f, new Color(0.12f, 0.12f, 0.16f), 2.5f);
		DrawCircle(lensPos, 7f + _charge * 2f, lens);
		DrawCircle(lensPos, 14f + _charge * 10f, new Color(lens, 0.18f + _charge * 0.3f));
		DrawCircle(lensPos + new Vector2(-3, -3), 2f, new Color(1, 1, 1, 0.8f));

		// Beacon.
		bool on = Mathf.PosMod(_t, 1f) < 0.25f && !dead;
		Kit.Circle(this, new Vector2(0, -22), 4f, on ? new Color(1f, 0.3f, 0.2f) : new Color(0.4f, 0.12f, 0.1f), 2f);
		if (on)
			DrawCircle(new Vector2(0, -22), 12f, new Color(1f, 0.3f, 0.2f, 0.3f));
	}
}
