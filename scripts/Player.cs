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
	Node3D _torso;
	Node3D _head;
	Node3D _legL;
	Node3D _legR;
	Node3D _shinL;
	Node3D _shinR;
	Node3D _armL;
	Node3D _armR;
	Node3D _foreL;
	Node3D _foreR;
	Node3D _antenna;
	Node3D _eyes;
	Node3D _jetFlames;
	Node3D _pogoStick;
	Node3D _spring;
	float _land;
	float _antAng;
	float _antVel;
	float _blinkT = 2f;
	float _prevVy;
	float _puppetPrevY;
	float _t;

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
		Animate(delta, new Vector2(Velocity.X, Velocity.Z).Length(), Velocity.Y, _onFloor, _aimT > 0f);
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
		float vy = (GlobalPosition.Y - _puppetPrevY) / Mathf.Max(delta, 0.001f);
		_puppetPrevY = GlobalPosition.Y;
		Animate(delta, _netHSpeed, vy, _onFloor, _netAim);
	}

	// --- visuals ---------------------------------------------------------------------

	void Animate(float delta, float hspeed, float vy, bool onFloor, bool aiming)
	{
		_t += delta;
		_squash = Mathf.MoveToward(_squash, 0f, delta * 4f);
		_pogoStick.Visible = Pogo;
		float k = 1f - Mathf.Exp(-14f * delta);
		float amt = Mathf.Clamp(hspeed / WalkSpeed, 0f, 1f);

		// Landing squash: a hard downward speed that suddenly stops.
		if (onFloor && _prevVy < -6f && !Pogo)
			_land = Mathf.Clamp(-_prevVy / 18f, 0.3f, 1f);
		_prevVy = onFloor ? 0f : vy;
		_land = Mathf.MoveToward(_land, 0f, delta * 5f);

		float legL, legR, shinL, shinR, armL, armR, foreL, foreR, lean, bodyY = 0f;
		if (Pogo)
		{
			bodyY = 0.55f - _squash * 0.2f;
			_spring.Scale = new Vector3(1f, 1f - _squash * 0.5f, 1f);
			legL = legR = 0.35f + _squash * 0.4f;
			shinL = shinR = -0.55f - _squash * 0.6f;
			armL = armR = 0.75f;
			foreL = foreR = 0.6f;
			lean = -0.08f;
		}
		else if (onFloor)
		{
			_walkPhase += hspeed * delta * 1.7f;
			float s = Mathf.Sin(_walkPhase);
			float swing = s * amt * 0.85f;
			legL = swing;
			legR = -swing;
			// bend the knee of whichever leg is swinging through
			shinL = -(0.1f + Mathf.Max(0f, Mathf.Cos(_walkPhase)) * 1.1f) * amt;
			shinR = -(0.1f + Mathf.Max(0f, -Mathf.Cos(_walkPhase)) * 1.1f) * amt;
			armL = -swing * 0.75f;
			armR = swing * 0.75f;
			foreL = foreR = 0.25f + 0.35f * amt;
			lean = -0.14f * amt;
			bodyY = Mathf.Abs(Mathf.Cos(_walkPhase)) * 0.07f * amt + Mathf.Sin(_t * 2.2f) * 0.008f * (1f - amt);
		}
		else
		{
			// rising: tuck one knee; falling: arms up and legs reaching for the ground
			bool rising = vy > 0f;
			legL = rising ? 1.0f : 0.35f;
			legR = rising ? -0.35f : 0.1f;
			shinL = rising ? -1.3f : -0.35f;
			shinR = rising ? -0.5f : -0.2f;
			armL = rising ? 2.6f : 1.9f;
			armR = rising ? 0.4f : 1.4f;
			foreL = 0.3f;
			foreR = 0.5f;
			lean = rising ? -0.1f : 0.06f;
		}
		if (aiming)
		{
			armR = 1.55f;
			foreR = 0f;
		}
		bodyY -= _land * 0.18f;
		_body.Position = new Vector3(0, Mathf.Lerp(_body.Position.Y, bodyY, k), 0);
		var br = _body.Rotation;
		br.X = Mathf.Lerp(br.X, lean, k);
		_body.Rotation = br;
		_model.Scale = new Vector3(1f + _land * 0.12f, 1f - _land * 0.16f, 1f + _land * 0.12f);
		_torso.Scale = new Vector3(1f, 1f + Mathf.Sin(_t * 2.2f) * 0.015f, 1f);
		SwingX(_legL, legL, k);
		SwingX(_legR, legR, k);
		SwingX(_shinL, shinL, k);
		SwingX(_shinR, shinR, k);
		SwingX(_armL, armL, k);
		SwingX(_armR, armR, k);
		SwingX(_foreL, foreL, k);
		SwingX(_foreR, foreR, k);
		var hr = _head.Rotation;
		hr.X = Mathf.Lerp(hr.X, -lean * 0.6f + (onFloor ? 0f : 0.12f), k);
		hr.Z = Mathf.Lerp(hr.Z, Mathf.Sin(_walkPhase * 0.5f) * 0.05f * amt, k);
		_head.Rotation = hr;

		// Springy antenna, kicked by vertical motion.
		float target = Mathf.Clamp(-vy * 0.04f, -0.6f, 0.6f) + amt * 0.25f;
		_antVel += ((target - _antAng) * 140f - _antVel * 7f) * delta;
		_antAng += _antVel * delta;
		_antenna.Rotation = new Vector3(_antAng, 0, 0);

		// Blink every few seconds.
		_blinkT -= delta;
		if (_blinkT < -0.12f)
			_blinkT = (float)GD.RandRange(2.0, 4.5);
		_eyes.Scale = new Vector3(1f, _blinkT < 0f ? 0.1f : 1f, 1f);

		// Jetpack puffs while airborne (not on the pogo stick).
		bool jets = !onFloor && !Pogo;
		_jetFlames.Visible = jets;
		if (jets)
			_jetFlames.Scale = new Vector3(1f, (float)GD.RandRange(0.7, 1.2) * (vy > 0f ? 1.3f : 0.7f), 1f);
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
		var suitColor = SuitColors[ColorIndex % SuitColors.Length];
		var suit = Kit.Col(suitColor, 0.5f);
		var suitDark = Kit.Col(suitColor.Darkened(0.45f), 0.55f);
		var white = Kit.Col(new Color(0.95f, 0.95f, 0.92f), 0.35f);
		var dark = Kit.Col(new Color(0.17f, 0.18f, 0.22f), 0.45f, 0.4f);
		var skin = Kit.Col(new Color(0.96f, 0.76f, 0.6f), 0.7f);
		var hair = Kit.Col(new Color(0.35f, 0.2f, 0.12f), 0.8f);
		var metal = Kit.Col(new Color(0.72f, 0.74f, 0.8f), 0.25f, 0.9f);
		var core = Kit.Glow(new Color(0.25f, 0.9f, 1f), 3f);

		// Torso: suit, chest plate with a glowing core, belt and pouches.
		_torso = Kit.Pivot(_body, new Vector3(0, 0.78f, 0));
		Kit.Mi(_torso, Kit.Cap(0.3f, 0.72f), suit, new Vector3(0, 0.32f, 0));
		Kit.Mi(_torso, Kit.Sphere(0.2f), white, new Vector3(0, 0.38f, -0.22f), null, new Vector3(1.45f, 1.1f, 0.5f));
		Kit.Mi(_torso, Kit.Sphere(0.065f), core, new Vector3(0, 0.38f, -0.32f));
		Kit.Mi(_torso, Kit.Torus(0.06f, 0.09f), metal, new Vector3(0, 0.38f, -0.31f), new Vector3(Mathf.Pi / 2, 0, 0));
		Kit.Mi(_torso, Kit.Cyl(0.315f, 0.31f, 0.11f, 20), dark, new Vector3(0, 0.03f, 0));
		Kit.Mi(_torso, Kit.Box(new Vector3(0.14f, 0.1f, 0.05f)), Kit.Col(new Color(1f, 0.82f, 0.2f), 0.3f, 0.8f), new Vector3(0, 0.03f, -0.31f));
		foreach (float sx in new[] { -1f, 1f })
		{
			Kit.Mi(_torso, Kit.Box(new Vector3(0.12f, 0.13f, 0.08f)), suitDark, new Vector3(sx * 0.24f, -0.02f, -0.2f), new Vector3(0, sx * 0.5f, 0));
			Kit.Mi(_torso, Kit.Box(new Vector3(0.05f, 0.3f, 0.02f)), suitDark, new Vector3(sx * 0.13f, 0.42f, -0.27f));
			// shoulder pads
			Kit.Mi(_torso, Kit.Sphere(0.15f), white, new Vector3(sx * 0.33f, 0.6f, 0), null, new Vector3(1f, 0.72f, 1.05f));
		}
		// Jetpack: back plate, twin tanks, nozzles and (hidden) flames.
		Kit.Mi(_torso, Kit.Box(new Vector3(0.44f, 0.5f, 0.14f)), dark, new Vector3(0, 0.36f, 0.3f));
		_jetFlames = Kit.Pivot(_torso, new Vector3(0, -0.05f, 0.4f));
		foreach (float sx in new[] { -0.13f, 0.13f })
		{
			Kit.Mi(_torso, Kit.Cap(0.1f, 0.5f), metal, new Vector3(sx, 0.38f, 0.4f));
			Kit.Mi(_torso, Kit.Cyl(0.105f, 0.105f, 0.08f), suit, new Vector3(sx, 0.5f, 0.4f));
			Kit.Mi(_torso, Kit.Cyl(0.06f, 0.09f, 0.1f), dark, new Vector3(sx, 0.1f, 0.4f));
			var f = Kit.Mi(_jetFlames, Kit.Cyl(0.07f, 0f, 0.4f, 10), Kit.Glow(new Color(1f, 0.6f, 0.2f), 5f), new Vector3(sx, -0.15f, 0));
			f.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		}
		_jetFlames.Visible = false;
		Kit.Mi(_torso, Kit.Torus(0.17f, 0.27f), white, new Vector3(0, 0.67f, 0));

		// Head: big friendly face inside a glass bubble helmet.
		_head = Kit.Pivot(_body, new Vector3(0, 1.47f, 0));
		Kit.Mi(_head, Kit.Sphere(0.27f), skin, new Vector3(0, 0.2f, 0));
		Kit.Mi(_head, Kit.Sphere(0.285f), hair, new Vector3(0, 0.27f, 0.05f), null, new Vector3(1f, 0.8f, 1f));
		for (int i = 0; i < 3; i++) // fringe
			Kit.Mi(_head, Kit.Sphere(0.09f), hair, new Vector3(-0.1f + i * 0.1f, 0.38f, -0.18f), null, new Vector3(1f, 0.8f, 0.9f));
		foreach (float sx in new[] { -1f, 1f })
			Kit.Mi(_head, Kit.Sphere(0.06f), skin, new Vector3(sx * 0.27f, 0.19f, 0.02f), null, new Vector3(0.5f, 1f, 0.8f)); // ears
		_eyes = Kit.Pivot(_head, new Vector3(0, 0.21f, 0));
		var eyeWhite = Kit.Col(Colors.White, 0.2f);
		var pupil = Kit.Col(new Color(0.12f, 0.25f, 0.45f), 0.15f);
		foreach (float sx in new[] { -1f, 1f })
		{
			Kit.Mi(_eyes, Kit.Sphere(0.065f), eyeWhite, new Vector3(sx * 0.095f, 0, -0.215f), null, new Vector3(1f, 1.25f, 0.6f));
			Kit.Mi(_eyes, Kit.Sphere(0.038f), pupil, new Vector3(sx * 0.092f, -0.005f, -0.25f), null, new Vector3(1f, 1.2f, 0.6f));
			Kit.Mi(_eyes, Kit.Sphere(0.012f), Kit.Glow(Colors.White, 1.5f), new Vector3(sx * 0.092f + 0.015f, 0.02f, -0.27f));
			Kit.Mi(_head, Kit.Box(new Vector3(0.09f, 0.022f, 0.02f)), hair, new Vector3(sx * 0.1f, 0.31f, -0.235f), new Vector3(0, 0, -sx * 0.18f));
			Kit.Mi(_head, Kit.Sphere(0.04f), Kit.Col(new Color(1f, 0.55f, 0.55f), 0.8f), new Vector3(sx * 0.16f, 0.12f, -0.2f), null, new Vector3(1f, 0.6f, 0.4f));
		}
		Kit.Mi(_head, Kit.Sphere(0.035f), skin, new Vector3(0, 0.15f, -0.27f));
		Kit.Mi(_head, Kit.Torus(0.035f, 0.05f), Kit.Col(new Color(0.55f, 0.15f, 0.15f)), new Vector3(0, 0.07f, -0.235f), new Vector3(Mathf.Pi / 2, 0, 0), new Vector3(1.3f, 1f, 0.5f));
		var helmet = Kit.Mi(_head, Kit.Sphere(0.4f), Kit.Glass(new Color(0.6f, 0.9f, 1f, 0.16f)), new Vector3(0, 0.2f, 0));
		helmet.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		Kit.Mi(_head, Kit.Torus(0.3f, 0.4f), white, new Vector3(0, -0.07f, 0), null, new Vector3(1f, 1.4f, 1f));
		// side transmitter with a springy antenna
		Kit.Mi(_head, Kit.Cyl(0.07f, 0.07f, 0.08f), suit, new Vector3(0.39f, 0.2f, 0), new Vector3(0, 0, Mathf.Pi / 2));
		_antenna = Kit.Pivot(_head, new Vector3(0.4f, 0.24f, 0.02f));
		Kit.Mi(_antenna, Kit.Cyl(0.012f, 0.016f, 0.4f), metal, new Vector3(0, 0.2f, 0));
		Kit.Mi(_antenna, Kit.Sphere(0.045f), Kit.Glow(new Color(1f, 0.25f, 0.2f), 4f), new Vector3(0, 0.42f, 0));

		// Arms with elbows, white gloves; the right hand holds the blaster.
		_armL = Arm(_body, -1f, suit, white, out _foreL);
		_armR = Arm(_body, 1f, suit, white, out _foreR);
		var gun = Kit.Pivot(_foreR, new Vector3(0, -0.34f, -0.05f));
		Kit.Mi(gun, Kit.Box(new Vector3(0.08f, 0.1f, 0.12f)), dark, new Vector3(0, 0.02f, 0.02f));
		Kit.Mi(gun, Kit.Cyl(0.055f, 0.055f, 0.26f, 12), Kit.Col(new Color(0.1f, 0.7f, 0.65f), 0.3f, 0.4f), new Vector3(0, -0.12f, -0.02f));
		Kit.Mi(gun, Kit.Torus(0.05f, 0.075f), metal, new Vector3(0, -0.2f, -0.02f));
		Kit.Mi(gun, Kit.Sphere(0.045f), Kit.Glow(new Color(0.3f, 1f, 1f), 3f), new Vector3(0, -0.27f, -0.02f));

		// Legs with knees and chunky boots.
		_legL = Leg(_body, -1f, suit, suitDark, dark, white, out _shinL);
		_legR = Leg(_body, 1f, suit, suitDark, dark, white, out _shinR);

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

	static Node3D Arm(Node3D parent, float side, Material suit, Material glove, out Node3D fore)
	{
		var shoulder = Kit.Pivot(parent, new Vector3(side * 0.37f, 1.37f, 0));
		Kit.Mi(shoulder, Kit.Cap(0.085f, 0.3f), suit, new Vector3(0, -0.13f, 0));
		fore = Kit.Pivot(shoulder, new Vector3(0, -0.27f, 0));
		Kit.Mi(fore, Kit.Cap(0.08f, 0.26f), suit, new Vector3(0, -0.11f, 0));
		Kit.Mi(fore, Kit.Cyl(0.1f, 0.09f, 0.08f), glove, new Vector3(0, -0.2f, 0));
		Kit.Mi(fore, Kit.Sphere(0.095f), glove, new Vector3(0, -0.29f, 0), null, new Vector3(1f, 1.1f, 0.9f));
		return shoulder;
	}

	static Node3D Leg(Node3D parent, float side, Material suit, Material pad, Material sole, Material boot, out Node3D shin)
	{
		var hip = Kit.Pivot(parent, new Vector3(side * 0.15f, 0.8f, 0));
		Kit.Mi(hip, Kit.Cap(0.12f, 0.4f), suit, new Vector3(0, -0.18f, 0));
		shin = Kit.Pivot(hip, new Vector3(0, -0.38f, 0));
		Kit.Mi(shin, Kit.Sphere(0.085f), pad, new Vector3(0, 0, -0.06f), null, new Vector3(1f, 1f, 0.7f));
		Kit.Mi(shin, Kit.Cap(0.11f, 0.32f), suit, new Vector3(0, -0.15f, 0));
		Kit.Mi(shin, Kit.Cyl(0.13f, 0.12f, 0.12f), boot, new Vector3(0, -0.27f, 0));
		Kit.Mi(shin, Kit.Sphere(0.13f), boot, new Vector3(0, -0.36f, -0.06f), null, new Vector3(1f, 0.7f, 1.5f));
		Kit.Mi(shin, Kit.Box(new Vector3(0.22f, 0.05f, 0.38f)), sole, new Vector3(0, -0.42f, -0.06f));
		return hip;
	}
}
