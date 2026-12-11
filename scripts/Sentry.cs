using Godot;

namespace PogoPatrol;

/// <summary>
/// Hovering security drone. Patrols between two points and shoots at any player
/// it can see. Takes three blaster hits. Touching it is deadly.
/// </summary>
public partial class Sentry : CharacterBody3D, IEnemy
{
	public const int MaxHp = 3;
	const float ShotSpeed = 16f;
	const float Range = 26f;

	public int Idx { get; set; } = -1;
	public Level Level { get; set; }
	public Vector3 PointA;
	public Vector3 PointB;
	public int Hp = MaxHp;
	public bool Dead;

	bool _host = true;
	bool _goingB = true;
	float _shootCd = 2f;
	float _flash;
	float _t;
	float _deadT;
	Vector3 _netPos;
	Quaternion _netQuat = Quaternion.Identity;
	Node3D _model;
	StandardMaterial3D _shellMat;
	StandardMaterial3D _lensMat;
	OmniLight3D _eyeLight;
	readonly Node3D[] _rotors = new Node3D[2];
	Node3D _flame;
	Node3D _beacon;
	CpuParticles3D _smoke;
	float _charge;

	public override void _Ready()
	{
		AddToGroup("enemy");
		AddToGroup("sentry");
		_host = Multiplayer.IsServer();
		MotionMode = MotionModeEnum.Floating;
		CollisionLayer = 4;
		CollisionMask = _host ? 1u : 0u;
		AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = 0.65f } });
		_t = Idx * 1.7f;
		_shootCd = 1.5f + (Idx % 3) * 0.4f;
		_netPos = GlobalPosition;
		BuildModel();
	}

	public bool Alive() => !Dead;

	public Vector3 AimPoint() => GlobalPosition;

	public override void _PhysicsProcess(double deltaD)
	{
		float delta = (float)deltaD;
		_t += delta;
		_flash = Mathf.Max(_flash - delta, 0f);
		_shellMat.EmissionEnergyMultiplier = _flash * 12f;
		AnimateParts(delta);
		if (Dead)
		{
			DeadProcess(delta);
			return;
		}
		if (_host)
		{
			HostProcess(delta);
		}
		else
		{
			GlobalPosition = GlobalPosition.DistanceTo(_netPos) > 6f
				? _netPos
				: GlobalPosition.Lerp(_netPos, 1f - Mathf.Exp(-14f * delta));
			_model.Quaternion = _model.Quaternion.Slerp(_netQuat, 1f - Mathf.Exp(-14f * delta));
		}
	}

	void HostProcess(float delta)
	{
		var goal = _goingB ? PointB : PointA;
		var to = goal - GlobalPosition;
		if (Mathf.Abs(to.Y) < 0.8f)
			to.Y = 0f;
		if (to.Length() < 0.6f)
			_goingB = !_goingB;
		var v = to.Length() > 0.01f ? to.Normalized() * 3f : Vector3.Zero;
		v.Y += Mathf.Cos(_t * 2f) * 0.6f;
		Velocity = v;
		MoveAndSlide();

		var target = FindTarget();
		if (target != null)
		{
			var aim = target.GlobalPosition + new Vector3(0, 0.9f, 0);
			if (aim.DistanceTo(GlobalPosition) > 0.1f)
				_model.LookAt(aim, Vector3.Up);
			_shootCd -= delta;
			_charge = 1f - Mathf.Clamp(_shootCd / 0.6f, 0f, 1f);
			if (_shootCd <= 0f)
			{
				_shootCd = 1.7f;
				_charge = 0f;
				Shoot(target, aim);
			}
		}
		else
		{
			_charge = 0f;
			_shootCd = Mathf.Max(_shootCd, 0.8f);
			if (new Vector2(v.X, v.Z).Length() > 0.1f)
			{
				float yaw = Mathf.Atan2(-v.X, -v.Z);
				var r = _model.Rotation;
				_model.Rotation = new Vector3(Mathf.Lerp(r.X, 0f, 0.1f), Mathf.LerpAngle(r.Y, yaw, 0.1f), 0f);
			}
		}
	}

	Player FindTarget()
	{
		Player best = null;
		float bestD = Range;
		foreach (var n in GetTree().GetNodesInGroup("player"))
		{
			if (n is not Player p || p.Dead || !p.Visible)
				continue;
			var aim = p.GlobalPosition + new Vector3(0, 0.9f, 0);
			float d = aim.DistanceTo(GlobalPosition);
			if (d < bestD && CanSee(aim))
			{
				bestD = d;
				best = p;
			}
		}
		return best;
	}

	bool CanSee(Vector3 p)
	{
		var q = PhysicsRayQueryParameters3D.Create(GlobalPosition, p, 1);
		return GetWorld3D().DirectSpaceState.IntersectRay(q).Count == 0;
	}

	void Shoot(Player target, Vector3 aim)
	{
		float dist = GlobalPosition.DistanceTo(aim);
		var lead = aim + target.Velocity * (dist / ShotSpeed) * 0.5f;
		var dir = (lead - GlobalPosition).Normalized();
		Level.SpawnShot(GlobalPosition + dir * 0.8f, dir * ShotSpeed, false, true);
	}

	public void ApplyHit()
	{
		if (Dead)
			return;
		Hp--;
		OnHpChanged();
		if (Hp <= 0)
			GameState.I.AddScore(1000);
	}

	void OnHpChanged()
	{
		_flash = 0.2f;
		Sfx.I.Play("clank", Volume());
		Kit.Burst(GetParent(), GlobalPosition, new Color(1f, 0.8f, 0.3f), 10, 5f);
		_smoke.Emitting = true;
		_smoke.Amount = Mathf.Max(_smoke.Amount, 12 * (MaxHp - Mathf.Max(Hp, 0)));
		if (Hp > 0 || Dead)
			return;
		Dead = true;
		CollisionLayer = 0;
		_eyeLight.Visible = false;
		_lensMat.EmissionEnergyMultiplier = 0f;
		_flame.Visible = false;
		Velocity = new Vector3(0, 2.5f, 0);
		Sfx.I.Play("explode", Volume());
		Kit.Burst(GetParent(), GlobalPosition, new Color(1f, 0.5f, 0.1f), 40, 9f, 0.1f, 0.9f);
		Kit.FloatText(GetParent(), GlobalPosition + new Vector3(0, 1f, 0), "+1000", new Color(1f, 0.9f, 0.4f), 72);
	}

	void DeadProcess(float delta)
	{
		_deadT += delta;
		var v = Velocity;
		v.Y -= 18f * delta;
		Velocity = v;
		GlobalPosition += v * delta;
		_model.RotateZ(6f * delta);
		if (_deadT > 2.2f)
		{
			Kit.Burst(GetParent(), GlobalPosition, new Color(1f, 0.5f, 0.1f), 20, 6f);
			QueueFree();
		}
	}

	float Volume()
	{
		var cam = GetViewport().GetCamera3D();
		return cam == null ? 0f : Mathf.Clamp(-GlobalPosition.DistanceTo(cam.GlobalPosition) * 0.4f, -24f, 0f);
	}

	public Godot.Collections.Array NetState() => new() { GlobalPosition, _model.Quaternion, Hp };

	public void ApplyNetState(Variant s)
	{
		if (s.VariantType == Variant.Type.Nil)
		{
			if (!Dead)
			{
				Hp = 0;
				OnHpChanged();
			}
			return;
		}
		var a = s.AsGodotArray();
		_netPos = a[0].AsVector3();
		_netQuat = a[1].AsQuaternion();
		int hp = a[2].AsInt32();
		if (hp < Hp)
		{
			Hp = hp;
			OnHpChanged();
		}
	}

	void AnimateParts(float delta)
	{
		if (Dead)
		{
			foreach (var r in _rotors)
				r.RotateY(delta * 4f);
			return;
		}
		foreach (var r in _rotors)
			r.RotateY(delta * 38f);
		_flame.Scale = new Vector3(1f, (float)GD.RandRange(0.75, 1.15), 1f);
		_beacon.Visible = Mathf.PosMod(_t, 1.2f) < 0.15f;
		// The lens brightens as it charges a shot (the host knows; puppets just pulse).
		float glow = _host ? _charge : 0.2f + Mathf.Sin(_t * 3f) * 0.1f;
		_lensMat.EmissionEnergyMultiplier = 3f + glow * 9f;
		_eyeLight.LightEnergy = 1.2f + glow * 3f;
	}

	void BuildModel()
	{
		_model = Kit.Pivot(this);
		_shellMat = new StandardMaterial3D
		{
			AlbedoColor = new Color(0.32f, 0.34f, 0.4f),
			Metallic = 0.85f,
			Roughness = 0.3f,
			EmissionEnabled = true,
			Emission = Colors.White,
			EmissionEnergyMultiplier = 0f,
		};
		_lensMat = new StandardMaterial3D
		{
			AlbedoColor = new Color(1f, 0.2f, 0.12f),
			EmissionEnabled = true,
			Emission = new Color(1f, 0.15f, 0.08f),
			EmissionEnergyMultiplier = 3f,
			Roughness = 0.05f,
		};
		var dark = Kit.Col(new Color(0.12f, 0.12f, 0.15f), 0.4f, 0.6f);
		var metal = Kit.Col(new Color(0.7f, 0.72f, 0.78f), 0.25f, 0.9f);
		var hazard = Kit.Col(new Color(0.95f, 0.7f, 0.1f), 0.4f, 0.5f);

		// Armoured ball with panel seams and a hazard-striped equator.
		Kit.Mi(_model, Kit.Sphere(0.6f, -1f, 32), _shellMat);
		Kit.Mi(_model, Kit.Torus(0.56f, 0.7f), hazard);
		for (int i = 0; i < 8; i++)
		{
			float a = i * Mathf.Tau / 8f;
			Kit.Mi(_model, Kit.Box(new Vector3(0.1f, 0.15f, 0.04f)), dark, new Vector3(Mathf.Sin(a) * 0.7f, 0, Mathf.Cos(a) * 0.7f), new Vector3(0, a, 0));
		}
		Kit.Mi(_model, Kit.Torus(0.595f, 0.615f), dark, null, new Vector3(0, 0, Mathf.Pi / 2));
		Kit.Mi(_model, Kit.Cyl(0.25f, 0.42f, 0.18f, 24), dark, new Vector3(0, 0.52f, 0));

		// Big eye: socket, iris ring, glowing lens, angry armoured brow.
		Kit.Mi(_model, Kit.Cyl(0.3f, 0.3f, 0.16f, 24), dark, new Vector3(0, 0.05f, -0.52f), new Vector3(Mathf.Pi / 2, 0, 0));
		Kit.Mi(_model, Kit.Torus(0.17f, 0.24f), metal, new Vector3(0, 0.05f, -0.6f), new Vector3(Mathf.Pi / 2, 0, 0));
		Kit.Mi(_model, Kit.Sphere(0.18f), _lensMat, new Vector3(0, 0.05f, -0.58f));
		Kit.Mi(_model, Kit.Sphere(0.07f), Kit.Col(new Color(0.05f, 0.02f, 0.02f), 0.1f), new Vector3(0, 0.05f, -0.73f), null, new Vector3(1f, 1f, 0.4f));
		Kit.Mi(_model, Kit.Box(new Vector3(0.7f, 0.12f, 0.3f)), _shellMat, new Vector3(0, 0.34f, -0.48f), new Vector3(0.45f, 0, 0));
		// twin barrels under the eye
		foreach (float side in new[] { -1f, 1f })
		{
			Kit.Mi(_model, Kit.Cyl(0.05f, 0.05f, 0.45f, 12), dark, new Vector3(side * 0.16f, -0.32f, -0.5f), new Vector3(Mathf.Pi / 2, 0, 0));
			Kit.Mi(_model, Kit.Torus(0.035f, 0.06f), Kit.Glow(new Color(1f, 0.4f, 0.1f), 2f), new Vector3(side * 0.16f, -0.32f, -0.73f), new Vector3(Mathf.Pi / 2, 0, 0));
		}

		// Side rotor pods with spinning blades.
		for (int i = 0; i < 2; i++)
		{
			float side = i == 0 ? -1f : 1f;
			var arm = Kit.Pivot(_model, new Vector3(side * 0.6f, 0.15f, 0.1f));
			Kit.Mi(arm, Kit.Box(new Vector3(0.36f, 0.08f, 0.14f)), dark, new Vector3(side * 0.15f, 0, 0));
			var pod = Kit.Pivot(arm, new Vector3(side * 0.42f, 0.05f, 0));
			Kit.Mi(pod, Kit.Torus(0.3f, 0.36f), hazard);
			Kit.Mi(pod, Kit.Cyl(0.06f, 0.06f, 0.14f), metal);
			_rotors[i] = Kit.Pivot(pod, new Vector3(0, 0.05f, 0));
			for (int b = 0; b < 3; b++)
				Kit.Mi(_rotors[i], Kit.Box(new Vector3(0.55f, 0.015f, 0.07f)), Kit.Col(new Color(0.25f, 0.27f, 0.3f), 0.4f, 0.7f), null, new Vector3(0.12f, b * Mathf.Tau / 3f, 0));
		}

		// Antenna with a blinking beacon.
		Kit.Mi(_model, Kit.Cyl(0.02f, 0.02f, 0.4f), metal, new Vector3(0.15f, 0.8f, 0.15f));
		Kit.Mi(_model, Kit.Sphere(0.04f), metal, new Vector3(0.15f, 1.0f, 0.15f));
		_beacon = Kit.Mi(_model, Kit.Sphere(0.06f), Kit.Glow(new Color(1f, 0.2f, 0.2f), 6f), new Vector3(0.15f, 1.02f, 0.15f));
		_eyeLight = Kit.Light(_model, new Color(1f, 0.2f, 0.1f), 4f, 1.5f, new Vector3(0, 0, -0.9f));

		// Thruster underneath.
		Kit.Mi(this, Kit.Cyl(0.18f, 0.26f, 0.22f), dark, new Vector3(0, -0.65f, 0));
		_flame = Kit.Pivot(this, new Vector3(0, -0.75f, 0));
		var flame = Kit.Mi(_flame, Kit.Cyl(0.18f, 0f, 0.55f), Kit.Glow(new Color(1f, 0.55f, 0.1f), 4f), new Vector3(0, -0.27f, 0));
		flame.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		Kit.Halo(_flame, new Color(1f, 0.55f, 0.2f, 0.6f), 1.1f, new Vector3(0, -0.2f, 0));

		// Smoke once it has been hit.
		_smoke = new CpuParticles3D
		{
			Mesh = Kit.Sphere(0.12f, -1f, 8),
			MaterialOverride = Kit.Col(new Color(0.18f, 0.17f, 0.17f), 1f),
			Amount = 12,
			Lifetime = 1.4f,
			Direction = Vector3.Up,
			Spread = 20f,
			InitialVelocityMin = 0.8f,
			InitialVelocityMax = 1.6f,
			Gravity = new Vector3(0, 0.5f, 0),
			ScaleAmountMin = 0.8f,
			ScaleAmountMax = 2.2f,
			LocalCoords = false,
			Emitting = false,
			Position = new Vector3(0.2f, 0.4f, 0.2f),
		};
		AddChild(_smoke);
	}
}
