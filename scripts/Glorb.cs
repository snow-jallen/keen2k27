using Godot;

namespace PogoPatrol;

/// <summary>
/// Hopping jelly alien. Harmless but pushy: it shoves players around and can be
/// stunned with a stomp or knocked out with the blaster.
/// </summary>
public partial class Glorb : CharacterBody3D, IEnemy
{
	public const int Roam = 0;
	public const int Stunned = 1;
	public const int DeadState = 2;
	const float Gravity = 24f;

	public int Idx { get; set; } = -1;
	public Level Level { get; set; }
	public int State = Roam;

	bool _host = true;
	Vector3 _home;
	float _hopT;
	float _stunT;
	float _deadT;
	float _squash;
	float _faceYaw;
	Vector3 _netPos;
	float _prevY;
	bool _airborne;
	float _clock;
	readonly RandomNumberGenerator _rng = new();
	Node3D _model;
	Node3D _stars;
	StandardMaterial3D _bodyMat;

	public override void _Ready()
	{
		AddToGroup("enemy");
		AddToGroup("glorb");
		_host = Multiplayer.IsServer();
		CollisionLayer = 4;
		CollisionMask = _host ? 1u | 4u : 0u;
		AddChild(new CollisionShape3D
		{
			Shape = new SphereShape3D { Radius = 0.5f },
			Position = new Vector3(0, 0.5f, 0),
		});
		_home = GlobalPosition;
		_netPos = GlobalPosition;
		_prevY = GlobalPosition.Y;
		_rng.Randomize();
		_hopT = _rng.RandfRange(0.3f, 2f);
		_faceYaw = _rng.Randf() * Mathf.Tau;
		_clock = _rng.Randf() * 10f;
		BuildModel();
	}

	public bool Alive() => State != DeadState;

	public Vector3 AimPoint() => GlobalPosition + new Vector3(0, 0.5f, 0);

	public override void _PhysicsProcess(double deltaD)
	{
		float delta = (float)deltaD;
		_clock += delta;
		if (_host)
			HostProcess(delta);
		else
			PuppetProcess(delta);
		if (State == DeadState)
		{
			_deadT += delta;
			if (_deadT > 5f)
				QueueFree();
		}
		Animate(delta);
	}

	void HostProcess(float delta)
	{
		bool onFloor = IsOnFloor();
		var v = Velocity;
		v.Y -= Gravity * delta;
		switch (State)
		{
			case Roam:
				_hopT -= delta;
				if (onFloor)
				{
					v.X = Mathf.MoveToward(v.X, 0f, 20f * delta);
					v.Z = Mathf.MoveToward(v.Z, 0f, 20f * delta);
					if (_hopT <= 0f)
						v = Hop();
				}
				break;
			case Stunned:
				v.X = v.Z = 0f;
				_stunT -= delta;
				if (_stunT <= 0f)
					SetState(Roam);
				break;
			default:
				v.X = v.Z = 0f;
				break;
		}
		Velocity = v;
		MoveAndSlide();
		_airborne = !IsOnFloor();
		if (GlobalPosition.Y < -20f)
			QueueFree();
	}

	Vector3 Hop()
	{
		Vector3 dir;
		var toHome = _home - GlobalPosition;
		toHome.Y = 0f;
		var target = NearestPlayer();
		if (toHome.Length() > 7f)
		{
			dir = toHome;
			_hopT = 1f;
		}
		else if (target != null && target.GlobalPosition.DistanceTo(GlobalPosition) < 12f)
		{
			dir = target.GlobalPosition - GlobalPosition;
			dir.Y = 0f;
			_hopT = _rng.RandfRange(0.5f, 1.1f);
		}
		else
		{
			float a = _rng.Randf() * Mathf.Tau;
			dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
			_hopT = _rng.RandfRange(1f, 2.5f);
		}
		if (dir.Length() < 0.01f)
			dir = Vector3.Forward;
		dir = dir.Normalized();
		_faceYaw = Mathf.Atan2(-dir.X, -dir.Z);
		_squash = 1f;
		return dir * 3.5f + Vector3.Up * 6.5f;
	}

	Player NearestPlayer()
	{
		Player best = null;
		float bestD = float.MaxValue;
		foreach (var n in GetTree().GetNodesInGroup("player"))
		{
			if (n is not Player p || p.Dead || !p.Visible)
				continue;
			float d = p.GlobalPosition.DistanceTo(GlobalPosition);
			if (d < bestD)
			{
				bestD = d;
				best = p;
			}
		}
		return best;
	}

	void PuppetProcess(float delta)
	{
		GlobalPosition = GlobalPosition.DistanceTo(_netPos) > 6f
			? _netPos
			: GlobalPosition.Lerp(_netPos, 1f - Mathf.Exp(-14f * delta));
		float vy = (GlobalPosition.Y - _prevY) / Mathf.Max(delta, 0.001f);
		if (_airborne && Mathf.Abs(vy) < 0.3f)
			_squash = 1f;
		_airborne = Mathf.Abs(vy) > 0.6f;
		_prevY = GlobalPosition.Y;
	}

	/// <summary>Host only: a player landed on us.</summary>
	public void Stomp()
	{
		if (State != DeadState)
			SetState(Stunned);
	}

	/// <summary>Local feedback for the stomping player.</summary>
	public void StompFeedback()
	{
		_squash = 1f;
		Sfx.I.Play("stun");
	}

	public void ApplyHit()
	{
		if (State == DeadState)
			return;
		SetState(DeadState);
		GameState.I.AddScore(100);
	}

	void SetState(int s)
	{
		int old = State;
		State = s;
		_stars.Visible = s == Stunned;
		if (s == Stunned)
		{
			_stunT = 3f;
		}
		else if (s == DeadState && old != DeadState)
		{
			CollisionLayer = 0;
			_deadT = 0f;
			_bodyMat.AlbedoColor = new Color(0.4f, 0.3f, 0.45f);
			Sfx.I.Play("zap");
			Kit.Burst(GetParent(), AimPoint(), new Color(0.9f, 0.4f, 1f), 18, 5f);
			Kit.FloatText(GetParent(), GlobalPosition + new Vector3(0, 1.4f, 0), "+100", new Color(1f, 0.9f, 0.4f));
		}
	}

	public Godot.Collections.Array NetState() => new() { GlobalPosition, _faceYaw, State };

	public void ApplyNetState(Variant s)
	{
		if (s.VariantType == Variant.Type.Nil)
		{
			if (State != DeadState)
				SetState(DeadState);
			return;
		}
		var a = s.AsGodotArray();
		_netPos = a[0].AsVector3();
		_faceYaw = a[1].AsSingle();
		int st = a[2].AsInt32();
		if (st != State)
			SetState(st);
	}

	void Animate(float delta)
	{
		_squash = Mathf.MoveToward(_squash, 0f, delta * 4f);
		Vector3 target;
		if (State == DeadState)
		{
			target = new Vector3(1.35f, 0.3f, 1.35f);
			if (_deadT > 4f)
				target *= Mathf.Max(0.01f, 5f - _deadT);
		}
		else if (_airborne)
		{
			target = new Vector3(0.88f, 1.18f, 0.88f);
		}
		else
		{
			float w = Mathf.Sin(_clock * 6f) * 0.04f;
			target = new Vector3(1f + w, 1f - w, 1f + w);
		}
		target += new Vector3(_squash * 0.3f, -_squash * 0.3f, _squash * 0.3f);
		_model.Scale = _model.Scale.Lerp(target, 1f - Mathf.Exp(-16f * delta));
		var r = _model.Rotation;
		r.Y = Mathf.LerpAngle(r.Y, _faceYaw, 1f - Mathf.Exp(-10f * delta));
		_model.Rotation = r;
		if (_stars.Visible)
			_stars.RotateY(delta * 5f);
	}

	void BuildModel()
	{
		_model = Kit.Pivot(this);
		_bodyMat = new StandardMaterial3D
		{
			AlbedoColor = new Color(0.72f, 0.28f, 0.9f),
			Roughness = 0.25f,
			ClearcoatEnabled = true,
			RimEnabled = true,
			Rim = 0.5f,
		};
		var white = Kit.Col(new Color(0.97f, 0.97f, 0.97f), 0.3f);
		var black = Kit.Col(new Color(0.03f, 0.03f, 0.05f), 0.2f);
		Kit.Mi(_model, Kit.Sphere(0.55f, 0.95f), _bodyMat, new Vector3(0, 0.48f, 0));
		Kit.Mi(_model, Kit.Sphere(0.38f, 0.6f), Kit.Col(new Color(0.95f, 0.62f, 0.95f), 0.4f), new Vector3(0, 0.4f, -0.22f));
		Kit.Mi(_model, Kit.Sphere(0.13f, 0.08f), Kit.Col(new Color(0.15f, 0.02f, 0.1f)), new Vector3(0, 0.52f, -0.5f), new Vector3(0.3f, 0, 0));
		foreach (float side in new[] { -1f, 1f })
		{
			Kit.Mi(_model, Kit.Cyl(0.035f, 0.045f, 0.5f), _bodyMat, new Vector3(side * 0.2f, 1.05f, -0.05f), new Vector3(0, 0, -side * 0.35f));
			Kit.Mi(_model, Kit.Sphere(0.14f), white, new Vector3(side * 0.3f, 1.36f, -0.05f));
			Kit.Mi(_model, Kit.Sphere(0.065f), black, new Vector3(side * 0.3f, 1.37f, -0.17f));
			Kit.Mi(_model, Kit.Sphere(0.16f, 0.14f), Kit.Col(new Color(0.45f, 0.15f, 0.6f)), new Vector3(side * 0.25f, 0.05f, -0.12f));
		}
		_stars = Kit.Pivot(_model, new Vector3(0, 1.7f, 0));
		for (int i = 0; i < 3; i++)
		{
			float a = i * Mathf.Tau / 3f;
			Kit.Mi(_stars, Kit.Sphere(0.07f), Kit.Glow(new Color(1f, 0.9f, 0.2f), 3f), new Vector3(Mathf.Cos(a) * 0.35f, 0, Mathf.Sin(a) * 0.35f));
		}
		_stars.Visible = false;
	}
}
