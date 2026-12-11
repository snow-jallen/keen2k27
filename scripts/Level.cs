using System.Collections.Generic;
using Godot;

namespace PogoPatrol;

/// <summary>
/// Builds the canyon level and acts as the network hub: every gameplay RPC goes
/// through this node, which has the same path (/root/Main/Level) on every peer.
/// The host is authoritative for enemies, pickups, doors, score and lives.
/// </summary>
public partial class Level : Node3D
{
	[Signal] public delegate void WonEventHandler();
	[Signal] public delegate void LostEventHandler();

	public static readonly Vector3 Spawn = new(0, 0.2f, 2);
	const string RockTex = "res://assets/textures/rock.png";
	const string CliffTex = "res://assets/textures/cliff.png";
	const string GroundTex = "res://assets/textures/ground.png";
	const string SkyTex = "res://assets/textures/sky.png";

	public Player LocalPlayer;
	public Rocket Rocket;
	public readonly List<Pickup> Pickups = new();
	public readonly List<Node3D> Enemies = new();
	public readonly List<Door> Doors = new();
	public bool Ended;
	public double ClockOffset;

	Node3D _playersRoot;
	readonly RandomNumberGenerator _rng = new();
	Camera3D _titleCam;
	Camera3D _cineCam;
	float _titleT;
	bool _stateDirty;
	float _enemyNetT;
	bool _won;

	public void Build(bool game)
	{
		_rng.Seed = 2027;
		BuildEnvironment();
		BuildTerrain();
		BuildDecor();
		BuildEntities();
		Rocket = new Rocket { Level = this, Position = new Vector3(11, 0, 6) };
		var d = Spawn - Rocket.Position;
		Rocket.Rotation = new Vector3(0, Mathf.Atan2(-d.X, -d.Z), 0);
		AddChild(Rocket);
		_playersRoot = new Node3D { Name = "Players" };
		AddChild(_playersRoot);
		if (game)
		{
			foreach (var id in Net.I.AllIds())
				SpawnPlayer(id);
			Multiplayer.PeerConnected += SpawnPlayer;
			Multiplayer.PeerDisconnected += OnPeerDisconnected;
			GameState.I.Changed += OnStateChanged;
		}
		else
		{
			_titleCam = new Camera3D { Far = 700f };
			AddChild(_titleCam);
			_titleCam.Current = true;
		}
	}

	public override void _ExitTree()
	{
		if (_titleCam != null)
			return; // the title-screen level never subscribed
		Multiplayer.PeerConnected -= SpawnPlayer;
		Multiplayer.PeerDisconnected -= OnPeerDisconnected;
		GameState.I.Changed -= OnStateChanged;
	}

	public override void _Process(double deltaD)
	{
		float delta = (float)deltaD;
		if (_titleCam != null)
		{
			_titleT += delta * 0.06f;
			var center = new Vector3(0, 2, -40);
			_titleCam.Position = center + new Vector3(Mathf.Sin(_titleT) * 22f, 13f + Mathf.Sin(_titleT * 2.3f) * 3f, Mathf.Cos(_titleT) * 34f);
			_titleCam.LookAt(center + new Vector3(0, 2, 0));
		}
		if (_cineCam != null && IsInstanceValid(Rocket))
			_cineCam.LookAt(Rocket.GlobalPosition + new Vector3(0, 5, 0));
		if (_stateDirty)
			FlushState();
	}

	public override void _PhysicsProcess(double delta)
	{
		if (!Multiplayer.IsServer() || !Net.I.IsOnline() || Multiplayer.GetPeers().Length == 0)
			return;
		_enemyNetT -= (float)delta;
		if (_enemyNetT > 0f)
			return;
		_enemyNetT = 0.05f;
		var arr = new Godot.Collections.Array();
		foreach (var e in Enemies)
			arr.Add(IsInstanceValid(e) ? ((IEnemy)e).NetState() : default(Variant));
		Rpc(MethodName.RpcEnemies, NetTime(), arr);
	}

	public double NetTime() => Time.GetTicksMsec() / 1000.0 + ClockOffset;

	// --- players -----------------------------------------------------------------

	void SpawnPlayer(long id)
	{
		if (_playersRoot.HasNode(id.ToString()))
			return;
		int index = Net.I.PlayerIndex(id);
		var p = new Player
		{
			Name = id.ToString(),
			PeerId = id,
			IsLocal = id == Net.I.MyId(),
			ColorIndex = index,
			Level = this,
			Position = Spawn + new Vector3(index * 1.5f, 0, 0),
		};
		_playersRoot.AddChild(p);
		if (p.IsLocal)
		{
			LocalPlayer = p;
			GameState.I.Checkpoint = p.Position;
			p.Died += OnLocalDied;
		}
		else if (!Ended)
		{
			Sfx.I.Play("join");
		}
	}

	void OnPeerDisconnected(long id)
	{
		if (_playersRoot.GetNodeOrNull(id.ToString()) is Player p)
		{
			GameState.I.Say($"P{p.ColorIndex + 1} left the game.");
			p.QueueFree();
		}
	}

	void OnLocalDied()
	{
		Request("died");
		if (!Ended)
			LocalPlayer.Respawn(GameState.I.Checkpoint);
	}

	public void SendPlayerState(Godot.Collections.Array s) => Rpc(MethodName.RpcPlayerState, s);

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered, TransferChannel = 1)]
	void RpcPlayerState(Godot.Collections.Array s)
	{
		long id = Multiplayer.GetRemoteSenderId();
		if (_playersRoot == null)
			return;
		if (!_playersRoot.HasNode(id.ToString()))
			SpawnPlayer(id);
		if (_playersRoot.GetNode(id.ToString()) is Player p && !p.IsLocal)
			p.ApplyNetState(s);
	}

	// --- shots -------------------------------------------------------------------

	/// <summary>Spawn a bolt locally; "mine" bolts are authoritative and mirrored to peers.</summary>
	public void SpawnShot(Vector3 pos, Vector3 vel, bool fromPlayer, bool mine)
	{
		MakeShot(pos, vel, fromPlayer, mine);
		if (mine && Net.I.IsOnline())
			Rpc(MethodName.RpcShot, pos, vel, fromPlayer);
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	void RpcShot(Vector3 pos, Vector3 vel, bool fromPlayer) => MakeShot(pos, vel, fromPlayer, false);

	void MakeShot(Vector3 pos, Vector3 vel, bool fromPlayer, bool authoritative)
	{
		AddChild(new Projectile { Position = pos, Velocity = vel, FromPlayer = fromPlayer, Authoritative = authoritative });
		if (!fromPlayer)
		{
			var cam = GetViewport().GetCamera3D();
			float dist = cam != null ? pos.DistanceTo(cam.GlobalPosition) : 0f;
			Sfx.I.Play("enemyshoot", Mathf.Clamp(-dist * 0.4f, -24f, 0f));
		}
	}

	// --- requests (any peer -> host) and events (host -> all) ---------------------

	public void Request(string what, int idx = -1)
	{
		if (Multiplayer.IsServer())
			HandleRequest(Net.I.MyId(), what, idx);
		else
			RpcId(1, MethodName.RpcRequest, what, idx);
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	void RpcRequest(string what, int idx)
	{
		if (Multiplayer.IsServer())
			HandleRequest(Multiplayer.GetRemoteSenderId(), what, idx);
	}

	void HandleRequest(long peer, string what, int idx)
	{
		if (Ended)
			return;
		switch (what)
		{
			case "collect":
				if (idx >= 0 && idx < Pickups.Count && Pickups[idx].Award())
				{
					FlushState();
					Broadcast("taken", idx, peer);
				}
				break;
			case "hit":
				EnemyAt(idx)?.ApplyHit();
				break;
			case "stomp":
				if (EnemyAt(idx) is Glorb g)
					g.Stomp();
				break;
			case "door":
				if (idx >= 0 && idx < Doors.Count && !Doors[idx].Opened && GameState.I.Keys.Contains(Doors[idx].KeyColor))
					Broadcast("door", idx, peer);
				break;
			case "board":
				if (GameState.I.Parts >= 4 && !_won)
				{
					_won = true;
					GameState.I.AddScore(10000);
					FlushState();
					Broadcast("win", -1, peer);
				}
				break;
			case "died":
				GameState.I.LoseLife();
				FlushState();
				if (GameState.I.Lives <= 0)
					Broadcast("lose", -1, peer);
				break;
		}
	}

	IEnemy EnemyAt(int idx) =>
		idx >= 0 && idx < Enemies.Count && IsInstanceValid(Enemies[idx]) ? (IEnemy)Enemies[idx] : null;

	void Broadcast(string what, int idx, long peer) => Rpc(MethodName.RpcEvent, what, idx, peer);

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	void RpcEvent(string what, int idx, long peer)
	{
		bool me = peer == Net.I.MyId();
		string who = me ? "You" : $"P{Net.I.PlayerIndex(peer) + 1}";
		switch (what)
		{
			case "taken":
				Pickups[idx].OnTaken(me, who);
				break;
			case "door":
				Doors[idx].Open();
				break;
			case "win":
				OnWin(who);
				break;
			case "lose":
				Ended = true;
				EmitSignal(SignalName.Lost);
				break;
		}
	}

	void OnWin(string who)
	{
		Ended = true;
		GameState.I.Say($"{who} boarded the STAR HOPPER - blast off!");
		LocalPlayer?.Board();
		Rocket.Launch();
		_cineCam = new Camera3D { Far = 900f };
		AddChild(_cineCam);
		_cineCam.GlobalPosition = Rocket.ToGlobal(new Vector3(-7, 3, -20));
		_cineCam.LookAt(Rocket.GlobalPosition + new Vector3(0, 5, 0));
		_cineCam.Current = true;
		Sfx.I.Play("win");
		EmitSignal(SignalName.Won);
	}

	// --- state sync ------------------------------------------------------------------

	void OnStateChanged()
	{
		if (Multiplayer.IsServer())
			_stateDirty = true;
	}

	void FlushState()
	{
		_stateDirty = false;
		if (Net.I.IsOnline())
			Rpc(MethodName.RpcState, GameState.I.ToArray());
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	void RpcState(Godot.Collections.Array a) => GameState.I.ApplyArray(a);

	[Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered, TransferChannel = 2)]
	void RpcEnemies(double hostTime, Godot.Collections.Array arr)
	{
		double off = hostTime - Time.GetTicksMsec() / 1000.0;
		ClockOffset = Mathf.Abs(off - ClockOffset) > 0.5 ? off : Mathf.Lerp(ClockOffset, off, 0.05);
		for (int i = 0; i < arr.Count && i < Enemies.Count; i++)
		{
			if (IsInstanceValid(Enemies[i]))
				((IEnemy)Enemies[i]).ApplyNetState(arr[i]);
		}
	}

	/// <summary>Host: bring a late joiner up to date.</summary>
	public void SendWorldTo(long peer)
	{
		var taken = new Godot.Collections.Array();
		foreach (var p in Pickups)
			if (p.Taken)
				taken.Add(p.Idx);
		var opened = new Godot.Collections.Array();
		foreach (var d in Doors)
			if (d.Opened)
				opened.Add(d.Idx);
		RpcId(peer, MethodName.RpcWorld, taken, opened, GameState.I.ToArray());
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	void RpcWorld(Godot.Collections.Array taken, Godot.Collections.Array opened, Godot.Collections.Array state)
	{
		GameState.I.ApplyArray(state);
		foreach (var i in taken)
			Pickups[i.AsInt32()].OnTaken(false, "", true);
		foreach (var i in opened)
			Doors[i.AsInt32()].Open(true);
	}

	// --- world building -----------------------------------------------------------------

	void BuildEnvironment()
	{
		var env = new Godot.Environment
		{
			BackgroundMode = Godot.Environment.BGMode.Sky,
			Sky = new Sky { SkyMaterial = new PanoramaSkyMaterial { Panorama = GD.Load<Texture2D>(SkyTex) } },
			AmbientLightSource = Godot.Environment.AmbientSource.Sky,
			AmbientLightEnergy = 0.75f,
			ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
			TonemapMode = Godot.Environment.ToneMapper.Filmic,
			TonemapExposure = 1.05f,
			GlowEnabled = true,
			GlowIntensity = 0.7f,
			GlowBloom = 0.06f,
			GlowHdrThreshold = 1.1f,
			FogEnabled = true,
			FogLightColor = new Color(0.75f, 0.47f, 0.38f),
			FogDensity = 0.005f,
			FogSkyAffect = 0f,
			SsaoEnabled = true,
		};
		AddChild(new WorldEnvironment { Environment = env });
		AddChild(new DirectionalLight3D
		{
			RotationDegrees = new Vector3(-48, -35, 0),
			LightColor = new Color(1f, 0.84f, 0.68f),
			LightEnergy = 1.3f,
			ShadowEnabled = true,
			DirectionalShadowMaxDistance = 90f,
		});
		AddChild(new DirectionalLight3D
		{
			RotationDegrees = new Vector3(-25, 150, 0),
			LightColor = new Color(0.55f, 0.45f, 1f),
			LightEnergy = 0.35f,
		});
	}

	StaticBody3D Box(Vector3 pos, Vector3 size, Material mat)
	{
		var b = new StaticBody3D { Position = pos, CollisionLayer = 1, CollisionMask = 0 };
		Kit.Mi(b, Kit.Box(size), mat);
		b.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
		AddChild(b);
		return b;
	}

	void BuildTerrain()
	{
		var ground = Kit.Tri(GroundTex, 0.22f);
		var cliff = Kit.Tri(CliffTex, 0.07f);
		var rock = Kit.Tri(RockTex, 0.16f);

		// Canyon floor, split by the acid river.
		Box(new Vector3(0, -3, -25), new Vector3(52, 6, 80), ground);       // A: z 15 .. -65
		Box(new Vector3(0, -5, -82), new Vector3(52, 6, 34), rock);         // acid bed, top -2
		Box(new Vector3(0, -3, -124.5f), new Vector3(52, 6, 51), ground);   // C: -99 .. -150
		Box(new Vector3(0, -3, -178), new Vector3(52, 6, 56), ground);      // D: -150 .. -206
		Box(new Vector3(0, -3, -229), new Vector3(52, 6, 46), ground);      // E: -206 .. -252

		// Canyon walls and end caps.
		Box(new Vector3(-27, 12, -118), new Vector3(6, 30, 274), cliff);
		Box(new Vector3(27, 12, -118), new Vector3(6, 30, 274), cliff);
		Box(new Vector3(0, 12, 17), new Vector3(60, 30, 6), cliff);
		Box(new Vector3(0, 12, -253), new Vector3(60, 30, 6), cliff);

		// Section A: practice steps.
		Box(new Vector3(-12, 0.75f, -30), new Vector3(4, 1.5f, 4), rock);
		Box(new Vector3(-12, 1.5f, -35), new Vector3(4, 3, 4), rock);
		Box(new Vector3(-12, 2.25f, -40), new Vector3(4, 4.5f, 4), rock);

		// Section B: acid crossing.
		Props.Acid(this, new Vector3(0, -0.7f, -82), new Vector2(48, 34));
		foreach (var p in new[] { new Vector3(-3, 0, -68.5f), new Vector3(2, 0, -73.5f), new Vector3(4.5f, 0, -79), new Vector3(0, 0, -96.5f) })
			Box(new Vector3(p.X, -2.5f, p.Z), new Vector3(3, 5, 3), rock);
		Box(new Vector3(11, -1.75f, -80), new Vector3(3, 6.5f, 3), rock);  // red key pillar, top 1.5
		Platform(new Vector3(4, -0.25f, -84), new Vector3(0, -0.25f, -93), 5f);

		// Gates between sections.
		Gate(-101f, "red", cliff);
		Gate(-152f, "yellow", cliff);
		Gate(-207f, "green", cliff);

		// Section C: super-bounce tower and the lift mesa.
		Box(new Vector3(14, 2.75f, -120), new Vector3(6, 5.5f, 6), rock);
		Box(new Vector3(-18, 4, -142), new Vector3(10, 8, 8), cliff);
		Platform(new Vector3(-10.5f, 0f, -142), new Vector3(-10.5f, 7.75f, -142), 7f);

		// Section D: floating steps up to the plateau.
		Box(new Vector3(6, 1.1f, -160), new Vector3(3, 1, 3), rock);
		Box(new Vector3(10, 2.7f, -165), new Vector3(3, 1, 3), rock);
		Box(new Vector3(6, 4.3f, -170), new Vector3(3, 1, 3), rock);
		Platform(new Vector3(2, 6.15f, -175), new Vector3(-6, 6.15f, -175), 6f);
		Box(new Vector3(-16, 4, -180), new Vector3(14, 8, 12), cliff);

		// Section E: final arena.
		Box(new Vector3(0, 0.75f, -232), new Vector3(3, 1.5f, 3), rock);
		Box(new Vector3(9, 1.2f, -240), new Vector3(3, 2.4f, 3), rock);
		Box(new Vector3(16, 2.4f, -244), new Vector3(8, 4.8f, 6), cliff);

		Props.Checkpoint(this, new Vector3(0, 0, -105));
		Props.Checkpoint(this, new Vector3(0, 0, -156));
		Props.Checkpoint(this, new Vector3(0, 0, -211));
		Props.Hint(this, new Vector3(0, 1, -58), new Vector3(48, 4, 3), "ACID AHEAD! Hop across the rock pillars.");
		Props.Hint(this, new Vector3(14, 1, -113), new Vector3(12, 4, 6), "Too tall to jump? Pogo (SHIFT) and HOLD SPACE on the bounce for a SUPER BOUNCE!");
		Props.Hint(this, new Vector3(-8, 1, -134), new Vector3(10, 4, 8), "Ride the lift up the mesa.");
		Props.Hint(this, new Vector3(4, 1, -158), new Vector3(14, 4, 6), "Climb the floating steps to the high plateau.");
		Props.Hint(this, new Vector3(6, 1, -236), new Vector3(10, 4, 8), "Some ledges are too high to jump - try the pogo stick.");
	}

	void Gate(float z, string color, Material mat)
	{
		Box(new Vector3(-14, 12, z), new Vector3(22, 30, 2), mat);
		Box(new Vector3(14, 12, z), new Vector3(22, 30, 2), mat);
		Box(new Vector3(0, 16.25f, z), new Vector3(6, 21.5f, 2), mat);
		var d = new Door { KeyColor = color, Idx = Doors.Count, Level = this, Position = new Vector3(0, 2.75f, z) };
		d.Name = $"Door{d.Idx}";
		Doors.Add(d);
		AddChild(d);
	}

	void Platform(Vector3 a, Vector3 b, float period) =>
		AddChild(new MovingPlatform { Level = this, PointA = a, PointB = b, Period = period, Position = a });

	void BuildDecor()
	{
		var purple = new Color(0.7f, 0.3f, 1f);
		var cyan = new Color(0.3f, 0.8f, 1f);
		var spots = new (Vector3, Color)[]
		{
			(new(-21, 0, -5), purple), (new(20, 0, -22), cyan), (new(-20, 0, -48), purple),
			(new(21, 0, -60), purple), (new(-22, -0.6f, -75), cyan), (new(22, -0.6f, -92), purple),
			(new(-21, 0, -110), purple), (new(20, 0, -135), cyan), (new(21, 0, -160), purple),
			(new(-21, 8, -186), cyan), (new(-20, 0, -215), purple), (new(20, 0, -226), cyan),
			(new(-18, 0, -248), purple),
		};
		foreach (var (pos, c) in spots)
			Crystals(pos, c);
		for (int i = 0; i < 18; i++)
		{
			float side = i % 2 == 0 ? -1f : 1f;
			float z = _rng.RandfRange(10f, -248f);
			if (z < -63f && z > -100f)
				continue;
			Mushrooms(new Vector3(side * _rng.RandfRange(18f, 23f), 0, z));
		}
		var rock = Kit.Tri(RockTex, 0.2f);
		for (int i = 0; i < 34; i++)
		{
			float side = i % 2 == 0 ? -1f : 1f;
			float z = _rng.RandfRange(10f, -248f);
			if ((z < -62f && z > -101f) || Mathf.Abs(z + 152f) < 4f || Mathf.Abs(z + 207f) < 4f)
				continue;
			float r = _rng.RandfRange(0.8f, 2f);
			var b = new StaticBody3D
			{
				Position = new Vector3(side * _rng.RandfRange(17f, 23.5f), r * 0.35f, z),
				Rotation = new Vector3(_rng.Randf() * Mathf.Tau, _rng.Randf() * Mathf.Tau, 0),
			};
			Kit.Mi(b, Kit.Sphere(r, r * 1.5f, 10), rock, null, null, new Vector3(1f, 0.8f, 1.15f));
			b.AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = r * 0.75f } });
			AddChild(b);
		}
		// Rusty pipes running along the canyon walls.
		var pipe = Kit.Col(new Color(0.42f, 0.36f, 0.33f), 0.55f, 0.8f);
		var flange = Kit.Col(new Color(0.3f, 0.27f, 0.26f), 0.5f, 0.85f);
		foreach (float side in new[] { -1f, 1f })
		{
			foreach (float y in new[] { 6.5f, 10f })
			{
				Kit.Mi(this, Kit.Cyl(0.45f, 0.45f, 262f, 12), pipe, new Vector3(side * 23.8f, y, -118), new Vector3(Mathf.Pi / 2, 0, 0));
				for (int k = 0; k < 33; k++)
					Kit.Mi(this, Kit.Cyl(0.6f, 0.6f, 0.3f, 12), flange, new Vector3(side * 23.8f, y, 12f - k * 8f), new Vector3(Mathf.Pi / 2, 0, 0));
			}
			for (int k = 0; k < 7; k++)
				Kit.Mi(this, Kit.Cyl(0.4f, 0.4f, 6.5f, 12), pipe, new Vector3(side * 23.6f, 3.25f, 5f - k * 38f));
		}
	}

	void Crystals(Vector3 pos, Color c)
	{
		var n = Kit.Pivot(this, pos);
		var mat = Kit.Crystal(c);
		int count = _rng.RandiRange(3, 6);
		for (int i = 0; i < count; i++)
		{
			float h = _rng.RandfRange(0.8f, 2.8f);
			float r = _rng.RandfRange(0.18f, 0.42f);
			var p = Kit.Pivot(n,
				new Vector3(_rng.RandfRange(-0.6f, 0.6f), 0, _rng.RandfRange(-0.6f, 0.6f)),
				new Vector3(_rng.RandfRange(-0.5f, 0.5f), _rng.Randf() * Mathf.Tau, _rng.RandfRange(-0.5f, 0.5f)));
			Kit.Mi(p, Kit.Cyl(r, r, h, 6), mat, new Vector3(0, h * 0.5f, 0));
			Kit.Mi(p, Kit.Cyl(0f, r, h * 0.3f, 6), mat, new Vector3(0, h + h * 0.15f, 0));
		}
		Kit.Light(n, c, 7f, 1.4f, new Vector3(0, 1.5f, 0));
	}

	void Mushrooms(Vector3 pos)
	{
		var n = Kit.Pivot(this, pos);
		var stalk = Kit.Col(new Color(0.9f, 0.85f, 0.7f), 0.7f);
		var capMat = Kit.Glow(new Color(1f, 0.75f, 0.3f), 0.9f);
		int count = _rng.RandiRange(2, 5);
		for (int i = 0; i < count; i++)
		{
			float h = _rng.RandfRange(0.4f, 1.4f);
			var off = new Vector3(_rng.RandfRange(-0.8f, 0.8f), 0, _rng.RandfRange(-0.8f, 0.8f));
			Kit.Mi(n, Kit.Cyl(0.05f, 0.08f, h, 8), stalk, off + new Vector3(0, h * 0.5f, 0));
			Kit.Mi(n, Kit.Sphere(h * 0.35f, h * 0.3f, 12), capMat, off + new Vector3(0, h, 0));
		}
	}

	void BuildEntities()
	{
		// Section A
		CandyLine(new Vector3(0, 0.8f, -6), new Vector3(0, 0.8f, -20), 5, 0);
		AddPickup(Pickup.Candy(1), new Vector3(-12, 2.3f, -30));
		AddPickup(Pickup.Candy(1), new Vector3(-12, 3.8f, -35));
		AddPickup(Pickup.Candy(3), new Vector3(-12, 5.3f, -40));
		foreach (var p in new[] { new Vector3(10, 0.8f, -45), new Vector3(12, 0.8f, -47), new Vector3(14, 0.8f, -45) })
			AddPickup(Pickup.Candy(2), p);
		AddPickup(Pickup.Candy(0), new Vector3(-18, 0.8f, -10));
		AddPickup(Pickup.Candy(1), new Vector3(18, 0.8f, -20));
		AddPickup(Pickup.Ammo(), new Vector3(3, 0.9f, -8));
		AddPickup(Pickup.Ammo(), new Vector3(-15, 0.9f, -55));
		AddGlorb(new Vector3(-6, 0.1f, -15));
		AddGlorb(new Vector3(8, 0.1f, -28));
		AddGlorb(new Vector3(-4, 0.1f, -50));
		AddGlorb(new Vector3(14, 0.1f, -8));

		// Section B: acid
		AddPickup(Pickup.Candy(1), new Vector3(-3, 0.9f, -68.5f));
		AddPickup(Pickup.Candy(1), new Vector3(2, 0.9f, -73.5f));
		AddPickup(Pickup.Candy(2), new Vector3(4.5f, 0.9f, -79));
		AddPickup(Pickup.Candy(0), new Vector3(-0.5f, 2.2f, -71));
		AddPickup(Pickup.Candy(0), new Vector3(3.3f, 2.2f, -76.3f));
		AddPickup(Pickup.Key("red"), new Vector3(11, 2.4f, -80));
		AddSentry(new Vector3(-9, 5, -84), new Vector3(9, 5, -84));

		// Section C
		CandyLine(new Vector3(0, 0.8f, -110), new Vector3(0, 0.8f, -118), 3, 0);
		AddPickup(Pickup.Part(0), new Vector3(14, 6.5f, -120));
		AddPickup(Pickup.Candy(2), new Vector3(12.5f, 6.3f, -122));
		AddPickup(Pickup.Ammo(), new Vector3(0, 0.9f, -122));
		AddPickup(Pickup.Key("yellow"), new Vector3(-19, 9f, -142));
		AddPickup(Pickup.Candy(3), new Vector3(-21, 8.9f, -140));
		AddPickup(Pickup.Candy(2), new Vector3(-16, 8.9f, -144));
		AddPickup(Pickup.Ammo(), new Vector3(-20, 8.9f, -144.5f));
		AddGlorb(new Vector3(5, 0.1f, -112));
		AddGlorb(new Vector3(-6, 0.1f, -128));
		AddGlorb(new Vector3(9, 0.1f, -142));
		AddSentry(new Vector3(-8, 4.5f, -118), new Vector3(6, 4.5f, -132));

		// Section D
		AddPickup(Pickup.Candy(1), new Vector3(6, 2.4f, -160));
		AddPickup(Pickup.Candy(1), new Vector3(10, 4f, -165));
		AddPickup(Pickup.Candy(2), new Vector3(6, 5.6f, -170));
		AddPickup(Pickup.Part(1), new Vector3(-17, 8.8f, -181));
		AddPickup(Pickup.Key("green"), new Vector3(-12, 9f, -184));
		AddPickup(Pickup.Candy(4), new Vector3(-20, 8.9f, -177));
		AddPickup(Pickup.Ammo(), new Vector3(-15, 8.9f, -177));
		AddPickup(Pickup.Ammo(), new Vector3(12, 0.9f, -190));
		AddGlorb(new Vector3(-5, 0.1f, -162));
		AddGlorb(new Vector3(12, 0.1f, -195));
		AddGlorb(new Vector3(0, 0.1f, -190));
		AddSentry(new Vector3(10, 6.5f, -182), new Vector3(-2, 6.5f, -196));

		// Section E
		CandyLine(new Vector3(-10, 0.8f, -216), new Vector3(10, 0.8f, -216), 5, 1);
		AddPickup(Pickup.Part(2), new Vector3(0, 2.4f, -232));
		AddPickup(Pickup.Part(3), new Vector3(17, 5.6f, -244));
		AddPickup(Pickup.Candy(4), new Vector3(19, 5.6f, -246));
		AddPickup(Pickup.Ammo(), new Vector3(5, 0.9f, -212));
		AddPickup(Pickup.Ammo(), new Vector3(-12, 0.9f, -238));
		AddGlorb(new Vector3(-10, 0.1f, -220));
		AddGlorb(new Vector3(10, 0.1f, -224));
		AddGlorb(new Vector3(-4, 0.1f, -244));
		AddSentry(new Vector3(-12, 5, -226), new Vector3(12, 5, -226));
		AddSentry(new Vector3(0, 7.5f, -242), new Vector3(0, 7.5f, -216));
	}

	void AddPickup(Pickup p, Vector3 pos)
	{
		p.Position = pos;
		p.Idx = Pickups.Count;
		p.Level = this;
		p.Name = $"Pickup{p.Idx}";
		Pickups.Add(p);
		AddChild(p);
	}

	void CandyLine(Vector3 a, Vector3 b, int n, int tier)
	{
		for (int i = 0; i < n; i++)
			AddPickup(Pickup.Candy(tier), a.Lerp(b, (float)i / Mathf.Max(n - 1, 1)));
	}

	void AddGlorb(Vector3 pos)
	{
		var g = new Glorb { Position = pos, Idx = Enemies.Count, Level = this };
		g.Name = $"Enemy{g.Idx}";
		Enemies.Add(g);
		AddChild(g);
	}

	void AddSentry(Vector3 a, Vector3 b)
	{
		var s = new Sentry { Position = a, PointA = a, PointB = b, Idx = Enemies.Count, Level = this };
		s.Name = $"Enemy{s.Idx}";
		Enemies.Add(s);
		AddChild(s);
	}
}
