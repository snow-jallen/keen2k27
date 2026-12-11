using Godot;

namespace PogoPatrol;

/// <summary>
/// The hero. The local player runs physics and input; remote players are
/// puppets driven by state packets from their owner.
/// </summary>
public partial class Player : CharacterBody3D
{
	[Signal] public delegate void DiedEventHandler();

	public const float WalkSpeed = 7.5f;
	public const float PogoSpeed = 8.5f;
	public const float GroundAccel = 45f;
	public const float AirAccel = 16f;
	public const float Gravity = 24f;
	public const float JumpVel = 10f;
	public const float PogoVel = 12f;
	public const float SuperPogoVel = 18f;
	public const float ShotSpeed = 30f;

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
	public CameraRig Rig;

	float _coyote;
	float _jumpBuffer;
	float _fireCd;
	float _ctrlLock;
	float _aimT;
	float _bumpCd;
	float _walkPhase;
	float _squash;
	float _deathT;
	Vector3 _deathVel;
	bool _deathReported;
	float _netT;
	bool _onFloor = true;

	// Puppet state received from the network.
	Vector3 _netPos;
	float _netYaw;
	float _netHSpeed;
	bool _netAim;

	Node3D _model;
	Node3D _body;
	Node3D _legL;
	Node3D _legR;
	Node3D _armL;
	Node3D _armR;
	Node3D _pogoStick;
	Node3D _spring;

	public override void _Ready()
	{
		AddToGroup("player");
		CollisionLayer = 2;
		CollisionMask = IsLocal ? 1u | 4u : 0u;
		FloorSnapLength = 0.35f;
		FloorMaxAngle = Mathf.DegToRad(50f);
		AddChild(new CollisionShape3D
		{
			Shape = new CapsuleShape3D { Radius = 0.4f, Height = 1.6f },
			Position = new Vector3(0, 0.8f, 0),
		});
		BuildModel();
		_netPos = GlobalPosition;
		if (IsLocal)
		{
			Rig = new CameraRig { Target = this };
			AddChild(Rig);
		}
		else
		{
			AddChild(new Label3D
			{
				Text = $"P{ColorIndex + 1}",
				Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
				FontSize = 48,
				OutlineSize = 12,
				Modulate = SuitColors[ColorIndex % SuitColors.Length].Lightened(0.3f),
				PixelSize = 0.01f,
				Position = new Vector3(0, 2.35f, 0),
				NoDepthTest = true,
			});
		}
	}

	public override void _PhysicsProcess(double deltaD)
	{
		float delta = (float)deltaD;
		if (!IsLocal)
		{
			PuppetProcess(delta);
			return;
		}
		_netT -= delta;
		if (_netT <= 0f && Net.I.IsOnline() && Level != null)
		{
			_netT = 1f / 30f;
			Level.SendPlayerState(NetState());
		}
		if (Boarded)
			return;
		if (Dead)
		{
			DeathProcess(delta);
			return;
		}
		Invuln = Mathf.Max(Invuln - delta, 0f);
		_fireCd -= delta;
		_ctrlLock -= delta;
		_aimT -= delta;
		_bumpCd -= delta;

		var input = Vector2.Zero;
		if (ControlsEnabled)
		{
			input = Input.GetVector("move_left", "move_right", "move_forward", "move_back");
			if (Input.IsActionJustPressed("pogo"))
			{
				Pogo = !Pogo;
				Sfx.I.Play("toggle");
			}
			if (Input.IsActionJustPressed("fire"))
				Fire();
		}
		var yb = Rig.YawBasis();
		var dir = yb.X * input.X + yb.Z * input.Y;
		dir.Y = 0f;
		if (dir.Length() > 1f)
			dir = dir.Normalized();

		bool onFloor = IsOnFloor();
		var hv = new Vector3(Velocity.X, 0f, Velocity.Z);
		if (_ctrlLock <= 0f)
		{
			float speed = Pogo ? PogoSpeed : WalkSpeed;
			float accel = onFloor && !Pogo ? GroundAccel : AirAccel;
			hv = hv.MoveToward(dir * speed, accel * delta);
		}

		_coyote = onFloor ? 0.12f : _coyote - delta;
		if (ControlsEnabled && Input.IsActionJustPressed("jump"))
			_jumpBuffer = 0.15f;
		else
			_jumpBuffer -= delta;

		float vy = Velocity.Y;
		if (Pogo)
		{
			if (onFloor && vy <= 0.5f)
			{
				bool superBounce = ControlsEnabled && Input.IsActionPressed("jump");
				vy = superBounce ? SuperPogoVel : PogoVel;
				_squash = 1f;
				Sfx.I.Play(superBounce ? "superpogo" : "pogo", -2f);
			}
		}
		else if (_jumpBuffer > 0f && _coyote > 0f)
		{
			vy = JumpVel;
			_jumpBuffer = 0f;
			_coyote = 0f;
			Sfx.I.Play("jump");
		}
		else if (vy > 0f && _ctrlLock <= 0f && !Input.IsActionPressed("jump"))
		{
			vy -= Gravity * 1.2f * delta; // release early for a short hop
		}
		vy -= Gravity * delta;

		Velocity = new Vector3(hv.X, vy, hv.Z);
		MoveAndSlide();
		_onFloor = IsOnFloor();
		CheckContacts();
		if (GlobalPosition.Y < -12f)
			Die(true, "fell");
		if (_aimT <= 0f && dir.Length() > 0.1f)
		{
			var r = _model.Rotation;
			r.Y = Mathf.LerpAngle(r.Y, Mathf.Atan2(-dir.X, -dir.Z), 1f - Mathf.Exp(-14f * delta));
			_model.Rotation = r;
		}
		Animate(delta, new Vector2(Velocity.X, Velocity.Z).Length(), _onFloor, _aimT > 0f);
		_model.Visible = Invuln <= 0f || Mathf.PosMod(Invuln, 0.2f) < 0.12f;
	}

	void CheckContacts()
	{
		for (int i = 0; i < GetSlideCollisionCount(); i++)
		{
			var c = GetSlideCollision(i);
			if (c.GetCollider() is Glorb g && g.Alive() && c.GetNormal().Y > 0.5f)
			{
				Level.Request("stomp", g.Idx);
				g.StompFeedback();
				var v = Velocity;
				v.Y = Pogo ? PogoVel : 8f;
				Velocity = v;
			}
		}
		var chest = GlobalPosition + new Vector3(0, 0.9f, 0);
		foreach (var n in GetTree().GetNodesInGroup("sentry"))
		{
			if (n is Sentry s && s.Alive() && s.GlobalPosition.DistanceTo(chest) < 1.25f)
			{
				Die(false, "sentry contact");
				return;
			}
		}
		if (_bumpCd > 0f)
			return;
		foreach (var n in GetTree().GetNodesInGroup("glorb"))
		{
			if (n is not Glorb g || g.State != Glorb.Roam)
				continue;
			var d = GlobalPosition - g.GlobalPosition;
			if (d.Y < 0.75f && d.Y > -1f && new Vector2(d.X, d.Z).Length() < 1.15f)
			{
				Knockback(new Vector3(d.X, 0, d.Z).Normalized() * 9f + Vector3.Up * 4.5f);
				_bumpCd = 0.6f;
				Sfx.I.Play("boing");
				return;
			}
		}
	}

	public void Fire()
	{
		if (_fireCd > 0f || Dead)
			return;
		_fireCd = 0.22f;
		if (!GameState.I.UseAmmo())
		{
			Sfx.I.Play("empty");
			GameState.I.Say("Blaster empty! Grab a blaster charge pack.");
			return;
		}
		var aim = AimDirection();
		FaceDirection(aim);
		_aimT = 0.4f;
		var origin = GlobalPosition + new Vector3(0, 1.05f + (Pogo ? 0.45f : 0f), 0) + new Vector3(aim.X, 0, aim.Z).Normalized() * 0.6f;
		Level.SpawnShot(origin, aim * ShotSpeed, true, true);
		Sfx.I.Play("shoot");
	}

	public Vector3 Facing()
	{
		float y = _model.Rotation.Y;
		return new Vector3(-Mathf.Sin(y), 0f, -Mathf.Cos(y));
	}

	public void FaceTowards(Vector3 p) => FaceDirection(p - GlobalPosition);

	void FaceDirection(Vector3 d)
	{
		var r = _model.Rotation;
		r.Y = Mathf.Atan2(-d.X, -d.Z);
		_model.Rotation = r;
	}

	Vector3 AimDirection()
	{
		var fwd = Facing();
		var origin = GlobalPosition + new Vector3(0, 1.1f, 0);
		IEnemy best = null;
		float bestScore = Mathf.Cos(Mathf.DegToRad(30f));
		foreach (var n in GetTree().GetNodesInGroup("enemy"))
		{
			if (n is not IEnemy e || !e.Alive())
				continue;
			var to = e.AimPoint() - origin;
			float d = to.Length();
			if (d > 32f || d < 0.1f)
				continue;
			float s = new Vector3(to.X, 0, to.Z).Normalized().Dot(fwd);
			if (s > bestScore)
			{
				bestScore = s;
				best = e;
			}
		}
		return best != null ? (best.AimPoint() - origin).Normalized() : fwd;
	}

	public void Knockback(Vector3 v)
	{
		if (Dead || Boarded)
			return;
		Velocity = v;
		_ctrlLock = 0.35f;
	}

	public void HitByShot()
	{
		if (IsLocal)
			Die(false, "shot");
	}

	public void Die(bool force = false, string reason = "hit")
	{
		if (!IsLocal || Dead || Boarded || (Invuln > 0f && !force))
			return;
		GD.Print($"Player {PeerId} died ({reason}) at {GlobalPosition.Snapped(Vector3.One * 0.1f)}");
		Dead = true;
		Pogo = false;
		_deathT = 0f;
		_deathReported = false;
		_deathVel = new Vector3((float)GD.RandRange(-2.0, 2.0), 9f, (float)GD.RandRange(-2.0, 2.0));
		Velocity = Vector3.Zero;
		CollisionLayer = 0;
		Sfx.I.Play("death");
	}

	void DeathProcess(float delta)
	{
		_deathT += delta;
		AnimateDeath(delta);
		if (_deathT > 1.6f && !_deathReported)
		{
			_deathReported = true;
			EmitSignal(SignalName.Died);
		}
	}

	void AnimateDeath(float delta)
	{
		_model.Visible = true;
		_model.Position += _deathVel * delta;
		_deathVel.Y -= 20f * delta;
		var r = _model.Rotation;
		r.Z += 9f * delta;
		r.X += 4f * delta;
		_model.Rotation = r;
	}

	public void Respawn(Vector3 pos)
	{
		GlobalPosition = pos;
		Velocity = Vector3.Zero;
		Dead = false;
		CollisionLayer = 2;
		ResetModelPose();
		Invuln = 2f;
		Rig?.Snap();
	}

	public void Board()
	{
		Boarded = true;
		ControlsEnabled = false;
		Visible = false;
		CollisionLayer = 0;
	}

	void ResetModelPose()
	{
		_model.Position = Vector3.Zero;
		_model.Rotation = new Vector3(0, _model.Rotation.Y, 0);
		_model.Visible = true;
	}

	// --- networking ----------------------------------------------------------------

	Godot.Collections.Array NetState() => new()
	{
		GlobalPosition, _model.Rotation.Y, Pogo, Dead, new Vector2(Velocity.X, Velocity.Z).Length(),
		_onFloor, _aimT > 0f, Boarded || !Visible,
	};

	public void ApplyNetState(Godot.Collections.Array s)
	{
		_netPos = s[0].AsVector3();
		_netYaw = s[1].AsSingle();
		Pogo = s[2].AsBool();
		bool wasDead = Dead;
		Dead = s[3].AsBool();
		_netHSpeed = s[4].AsSingle();
		_onFloor = s[5].AsBool();
		_netAim = s[6].AsBool();
		Visible = !s[7].AsBool();
		if (Dead && !wasDead)
		{
			_deathVel = new Vector3(0, 9f, 0);
		}
		else if (wasDead && !Dead)
		{
			ResetModelPose();
			GlobalPosition = _netPos;
		}
	}

	void PuppetProcess(float delta)
	{
		GlobalPosition = GlobalPosition.DistanceTo(_netPos) > 8f
			? _netPos
			: GlobalPosition.Lerp(_netPos, 1f - Mathf.Exp(-16f * delta));
		if (Dead)
		{
			AnimateDeath(delta);
			return;
		}
		var r = _model.Rotation;
		r.Y = Mathf.LerpAngle(r.Y, _netYaw, 1f - Mathf.Exp(-16f * delta));
		_model.Rotation = r;
		Animate(delta, _netHSpeed, _onFloor, _netAim);
	}

	// --- visuals ---------------------------------------------------------------------

	void Animate(float delta, float hspeed, bool onFloor, bool aiming)
	{
		_squash = Mathf.MoveToward(_squash, 0f, delta * 4f);
		_pogoStick.Visible = Pogo;
		float k = 1f - Mathf.Exp(-14f * delta);
		float legL, legR, armL, armR, bodyY = 0f;
		if (Pogo)
		{
			bodyY = 0.55f - _squash * 0.2f;
			_spring.Scale = new Vector3(1f, 1f - _squash * 0.5f, 1f);
			legL = legR = -0.15f;
			armL = armR = 0.9f;
		}
		else if (onFloor)
		{
			float amt = Mathf.Clamp(hspeed / WalkSpeed, 0f, 1f);
			_walkPhase += hspeed * delta * 1.7f;
			float swing = Mathf.Sin(_walkPhase) * amt * 0.8f;
			legL = swing;
			legR = -swing;
			armL = -swing * 0.7f;
			armR = swing * 0.7f;
			bodyY = Mathf.Abs(Mathf.Cos(_walkPhase)) * 0.06f * amt;
		}
		else
		{
			legL = 0.6f;
			legR = -0.4f;
			armL = 2.4f;
			armR = 0.5f;
		}
		if (aiming)
			armR = 1.5f;
		_body.Position = new Vector3(0, Mathf.Lerp(_body.Position.Y, bodyY, k), 0);
		SwingX(_legL, legL, k);
		SwingX(_legR, legR, k);
		SwingX(_armL, armL, k);
		SwingX(_armR, armR, k);
	}

	static void SwingX(Node3D n, float target, float k)
	{
		var r = n.Rotation;
		r.X = Mathf.Lerp(r.X, target, k);
		n.Rotation = r;
	}

	void BuildModel()
	{
		_model = new Node3D();
		AddChild(_model);
		var root = Kit.Pivot(_model);
		root.Scale = Vector3.One * 0.85f;
		_body = Kit.Pivot(root);
		var suit = Kit.Col(SuitColors[ColorIndex % SuitColors.Length], 0.55f);
		var white = Kit.Col(new Color(0.95f, 0.95f, 0.92f), 0.4f);
		var dark = Kit.Col(new Color(0.2f, 0.22f, 0.27f), 0.5f, 0.3f);
		var skin = Kit.Col(new Color(0.96f, 0.76f, 0.6f), 0.7f);
		var metal = Kit.Col(new Color(0.7f, 0.72f, 0.78f), 0.25f, 0.9f);

		// Torso, chest plate, belt and jetpack.
		Kit.Mi(_body, Kit.Cap(0.3f, 0.85f), suit, new Vector3(0, 1.02f, 0));
		Kit.Mi(_body, Kit.Box(new Vector3(0.38f, 0.26f, 0.08f)), white, new Vector3(0, 1.12f, -0.26f));
		Kit.Mi(_body, Kit.Sphere(0.06f), Kit.Glow(new Color(0.2f, 0.9f, 1f), 3f), new Vector3(0, 1.12f, -0.31f));
		Kit.Mi(_body, Kit.Cyl(0.31f, 0.31f, 0.1f), dark, new Vector3(0, 0.76f, 0));
		Kit.Mi(_body, Kit.Box(new Vector3(0.12f, 0.1f, 0.06f)), Kit.Col(new Color(1f, 0.85f, 0.2f), 0.3f, 0.8f), new Vector3(0, 0.76f, -0.3f));
		Kit.Mi(_body, Kit.Box(new Vector3(0.42f, 0.48f, 0.22f)), metal, new Vector3(0, 1.08f, 0.3f));
		foreach (float sx in new[] { -0.12f, 0.12f })
			Kit.Mi(_body, Kit.Cyl(0.06f, 0.08f, 0.16f), dark, new Vector3(sx, 0.78f, 0.33f));

		// Head inside a glass bubble helmet with an antenna.
		Kit.Mi(_body, Kit.Sphere(0.24f), skin, new Vector3(0, 1.62f, 0));
		Kit.Mi(_body, Kit.Sphere(0.235f, 0.3f), Kit.Col(new Color(0.85f, 0.3f, 0.1f), 0.8f), new Vector3(0, 1.75f, 0.03f));
		foreach (float sx in new[] { -0.085f, 0.085f })
		{
			Kit.Mi(_body, Kit.Sphere(0.065f), white, new Vector3(sx, 1.65f, -0.19f));
			Kit.Mi(_body, Kit.Sphere(0.035f), Kit.Col(new Color(0.05f, 0.05f, 0.1f), 0.2f), new Vector3(sx, 1.65f, -0.245f));
		}
		Kit.Mi(_body, Kit.Box(new Vector3(0.12f, 0.025f, 0.02f)), Kit.Col(new Color(0.5f, 0.15f, 0.15f)), new Vector3(0, 1.53f, -0.225f));
		var helmet = Kit.Mi(_body, Kit.Sphere(0.37f), Kit.Glass(new Color(0.6f, 0.9f, 1f, 0.18f)), new Vector3(0, 1.64f, 0));
		helmet.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		Kit.Mi(_body, Kit.Torus(0.22f, 0.33f), white, new Vector3(0, 1.32f, 0));
		Kit.Mi(_body, Kit.Cyl(0.015f, 0.015f, 0.25f), metal, new Vector3(0.12f, 2.08f, 0.05f));
		Kit.Mi(_body, Kit.Sphere(0.05f), Kit.Glow(new Color(1f, 0.2f, 0.2f), 4f), new Vector3(0.12f, 2.22f, 0.05f));

		// Limbs on pivots so they can swing.
		_armL = Limb(_body, new Vector3(-0.38f, 1.28f, 0), suit, white, 0.09f, 0.5f);
		_armR = Limb(_body, new Vector3(0.38f, 1.28f, 0), suit, white, 0.09f, 0.5f);
		var gun = Kit.Pivot(_armR, new Vector3(0, -0.6f, -0.06f));
		Kit.Mi(gun, Kit.Box(new Vector3(0.09f, 0.32f, 0.12f)), Kit.Col(new Color(0.1f, 0.7f, 0.65f), 0.35f, 0.4f), new Vector3(0, -0.08f, 0));
		Kit.Mi(gun, Kit.Cyl(0.035f, 0.035f, 0.12f), metal, new Vector3(0, -0.28f, 0));
		Kit.Mi(gun, Kit.Sphere(0.04f), Kit.Glow(new Color(0.3f, 1f, 1f), 3f), new Vector3(0, -0.35f, 0));
		_legL = Leg(_body, new Vector3(-0.14f, 0.72f, 0), suit, dark);
		_legR = Leg(_body, new Vector3(0.14f, 0.72f, 0), suit, dark);

		// Pogo stick, shown only in pogo mode.
		_pogoStick = Kit.Pivot(root);
		Kit.Mi(_pogoStick, Kit.Cyl(0.035f, 0.035f, 1.3f), metal, new Vector3(0, 0.85f, -0.32f));
		Kit.Mi(_pogoStick, Kit.Cyl(0.03f, 0.03f, 0.65f), metal, new Vector3(0, 1.5f, -0.32f), new Vector3(0, 0, Mathf.Pi / 2));
		foreach (float sx in new[] { -0.28f, 0.28f })
			Kit.Mi(_pogoStick, Kit.Cyl(0.045f, 0.045f, 0.14f), dark, new Vector3(sx, 1.5f, -0.32f), new Vector3(0, 0, Mathf.Pi / 2));
		Kit.Mi(_pogoStick, Kit.Box(new Vector3(0.62f, 0.05f, 0.3f)), dark, new Vector3(0, 0.52f, -0.12f));
		_spring = Kit.Pivot(_pogoStick, new Vector3(0, 0.08f, -0.32f));
		for (int i = 0; i < 6; i++)
			Kit.Mi(_spring, Kit.Torus(0.04f, 0.075f), Kit.Col(new Color(0.9f, 0.2f, 0.2f), 0.3f, 0.6f), new Vector3(0, 0.05f + i * 0.07f, 0));
		Kit.Mi(_pogoStick, Kit.Cyl(0.06f, 0.07f, 0.12f), dark, new Vector3(0, 0.06f, -0.32f));
		_pogoStick.Visible = false;
	}

	static Node3D Limb(Node3D parent, Vector3 pos, Material mat, Material endMat, float r, float length)
	{
		var p = Kit.Pivot(parent, pos);
		Kit.Mi(p, Kit.Cap(r, length), mat, new Vector3(0, -length * 0.5f + r * 0.5f, 0));
		Kit.Mi(p, Kit.Sphere(r * 1.25f), endMat, new Vector3(0, -length, 0));
		return p;
	}

	static Node3D Leg(Node3D parent, Vector3 pos, Material mat, Material bootMat)
	{
		var p = Kit.Pivot(parent, pos);
		Kit.Mi(p, Kit.Cap(0.11f, 0.6f), mat, new Vector3(0, -0.3f, 0));
		Kit.Mi(p, Kit.Box(new Vector3(0.2f, 0.16f, 0.32f)), bootMat, new Vector3(0, -0.64f, -0.05f));
		return p;
	}
}
