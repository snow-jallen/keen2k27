using System.Collections.Generic;
using Godot;

namespace PogoPatrol;

/// <summary>
/// Builds the side-scrolling level and acts as the network hub: every gameplay RPC
/// goes through this node, which has the same path (/root/Main/Level) on every peer.
/// The host is authoritative for enemies, pickups, doors, score and lives.
/// </summary>
public partial class Level : Node2D
{
	[Signal] public delegate void WonEventHandler();
	[Signal] public delegate void LostEventHandler();

	const int T = Kit.T;

	static LevelMap _shared;
	public static LevelMap SharedMap => _shared ??= new LevelMap();

	public static Vector2 Spawn
	{
		get
		{
			foreach (var t in SharedMap.Things)
				if (t.Kind == 'P')
					return Feet(t.Cell);
			return new Vector2(4 * T, 22 * T);
		}
	}

	public LevelMap Map => SharedMap;
	public Player LocalPlayer;
	public Rocket Rocket;
	public readonly List<Pickup> Pickups = new();
	public readonly List<Node2D> Enemies = new();
	public readonly List<Door> Doors = new();
	public bool Ended;
	public double ClockOffset;

	Node2D _playersRoot;
	Node2D _actors;
	Camera2D _cam;
	bool _title;
	float _titleT;
	float _floorY = float.NaN;
	bool _stateDirty;
	float _enemyNetT;
	bool _won;
	readonly RandomNumberGenerator _rng = new();

	static Vector2 Feet(Vector2I cell) => new((cell.X + 0.5f) * T, (cell.Y + 1) * T);
	static Vector2 Center(Vector2I cell) => new((cell.X + 0.5f) * T, (cell.Y + 0.5f) * T);

	public void Build(bool game)
	{
		_title = !game;
		_rng.Seed = 2027;
		AddChild(new Backdrop { Name = "Backdrop" });
		var depth = Terrain.ComputeDepth(Map);
		for (int x0 = 0; x0 < LevelMap.W; x0 += 16)
			AddChild(new Terrain { Map = Map, X0 = x0, X1 = Mathf.Min(x0 + 16, LevelMap.W), DepthMap = depth, Collide = x0 == 0 });
		BuildDecor();
		_actors = new Node2D { Name = "Actors" };
		AddChild(_actors);
		BuildThings();
		_playersRoot = new Node2D { Name = "Players" };
		AddChild(_playersRoot);
		_cam = new Camera2D
		{
			LimitLeft = 0,
			LimitTop = -3 * T,
			LimitRight = LevelMap.W * T,
			LimitBottom = LevelMap.H * T,
		};
		AddChild(_cam);
		_cam.MakeCurrent();
		if (game)
		{
			foreach (var id in Net.I.AllIds())
				SpawnPlayer(id);
			Multiplayer.PeerConnected += SpawnPlayer;
			Multiplayer.PeerDisconnected += OnPeerDisconnected;
			GameState.I.Changed += OnStateChanged;
			_cam.GlobalPosition = Spawn + new Vector2(300, -150);
		}
		else
		{
			_cam.GlobalPosition = new Vector2(12 * T, 17 * T);
		}
	}

	public override void _ExitTree()
	{
		if (_title)
			return; // the title-screen level never subscribed
		Multiplayer.PeerConnected -= SpawnPlayer;
		Multiplayer.PeerDisconnected -= OnPeerDisconnected;
		GameState.I.Changed -= OnStateChanged;
	}

	public override void _Process(double deltaD)
	{
		float delta = (float)deltaD;
		UpdateCamera(delta);
		if (_stateDirty)
			FlushState();
	}

	void UpdateCamera(float delta)
	{
		if (_title)
		{
			_titleT += delta;
			float span = LevelMap.W * T - 2000f;
			float x = 1000f + (0.5f - 0.5f * Mathf.Cos(_titleT * 0.025f)) * span;
			_cam.GlobalPosition = new Vector2(x, 17 * T + Mathf.Sin(_titleT * 0.2f) * 60f);
			return;
		}
		Vector2 target;
		float k = 5f;
		if (_won && IsInstanceValid(Rocket))
		{
			target = Rocket.CameraTarget;
			k = 3f;
		}
		else if (LocalPlayer != null && IsInstanceValid(LocalPlayer) && !LocalPlayer.Dead)
		{
			// Follow the height you last stood at, so pogo bounces don't bob the view,
			// but never let the player leave a band around the middle of the screen.
			var pp = LocalPlayer.GlobalPosition;
			if (LocalPlayer.OnFloorNow || float.IsNaN(_floorY))
				_floorY = pp.Y;
			target = new Vector2(pp.X + LocalPlayer.Facing * 150f, Mathf.Clamp(_floorY - 130f, pp.Y - 190f, pp.Y + 250f));
		}
		else
		{
			return;
		}
		var p = _cam.GlobalPosition;
		p.X = Mathf.Lerp(p.X, target.X, 1f - Mathf.Exp(-k * delta));
		p.Y = Mathf.Lerp(p.Y, target.Y, 1f - Mathf.Exp(-k * 0.8f * delta));
		_cam.GlobalPosition = p;
	}

	/// <summary>Jump the camera straight to the local player (after a respawn or warp).</summary>
	public void SnapCamera()
	{
		if (LocalPlayer == null)
			return;
		_floorY = LocalPlayer.GlobalPosition.Y;
		_cam.GlobalPosition = LocalPlayer.GlobalPosition + new Vector2(LocalPlayer.Facing * 150f, -130f);
		_cam.ResetSmoothing();
	}

	/// <summary>Camera centre, clamped like the camera's limits.</summary>
	public Vector2 ViewCenter => _cam?.GetScreenCenterPosition() ?? Vector2.Zero;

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

	// --- queries used by actors -----------------------------------------------------

	public bool SolidAt(Vector2 p) => Map.Solid(Mathf.FloorToInt(p.X / T), Mathf.FloorToInt(p.Y / T));

	public bool DoorAt(Vector2 p)
	{
		foreach (var d in Doors)
			if (!d.Opened && d.Bounds.HasPoint(p))
				return true;
		return false;
	}

	public Player NearestPlayer(Vector2 from, float range, bool lineOfSight = false)
	{
		Player best = null;
		float bestD = range;
		foreach (var n in GetTree().GetNodesInGroup("player"))
		{
			if (n is not Player p || p.Dead || p.Boarded || !p.Visible)
				continue;
			var target = p.GlobalPosition + new Vector2(0, -50);
			float d = from.DistanceTo(target);
			if (d >= bestD)
				continue;
			if (lineOfSight)
			{
				var q = PhysicsRayQueryParameters2D.Create(from, target, Kit.WorldLayer);
				if (GetWorld2D().DirectSpaceState.IntersectRay(q).Count > 0)
					continue;
			}
			best = p;
			bestD = d;
		}
		return best;
	}

	/// <summary>Volume falloff (dB) for a sound at a world position.</summary>
	public float VolumeAt(Vector2 p) => Mathf.Clamp(-p.DistanceTo(ViewCenter) / 70f, -30f, 0f);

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
			Position = Spawn + new Vector2(index * 56f, 0),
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
		{
			LocalPlayer.Respawn(GameState.I.Checkpoint);
			_floorY = LocalPlayer.GlobalPosition.Y;
		}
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
	public void SpawnShot(Vector2 pos, Vector2 vel, bool fromPlayer, bool mine)
	{
		MakeShot(pos, vel, fromPlayer, mine);
		if (mine && Net.I.IsOnline())
			Rpc(MethodName.RpcShot, pos, vel, fromPlayer);
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	void RpcShot(Vector2 pos, Vector2 vel, bool fromPlayer) => MakeShot(pos, vel, fromPlayer, false);

	void MakeShot(Vector2 pos, Vector2 vel, bool fromPlayer, bool authoritative)
	{
		_actors.AddChild(new Projectile { Position = pos, Velocity = vel, FromPlayer = fromPlayer, Authoritative = authoritative, Level = this });
		if (!fromPlayer)
			Sfx.I.Play("enemyshoot", VolumeAt(pos));
		else if (!authoritative)
			Sfx.I.Play("shoot", VolumeAt(pos) - 4f);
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
		_won = true;
		GameState.I.Say($"{who} boarded the STAR HOPPER - blast off!");
		foreach (var n in _playersRoot.GetChildren())
			if (n is Player p)
				p.Board();
		Rocket.Launch();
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

	// --- building ---------------------------------------------------------------------

	void BuildThings()
	{
		// Acid pools: one per horizontal run, merged with the runs below it.
		var acidDone = new HashSet<Vector2I>();
		for (int y = 0; y < LevelMap.H; y++)
			for (int x = 0; x < LevelMap.W; x++)
			{
				if (Map.At(x, y) != '~' || acidDone.Contains(new Vector2I(x, y)))
					continue;
				int x1 = x;
				while (Map.At(x1 + 1, y) == '~')
					x1++;
				int y1 = y;
				while (Map.At(x, y1 + 1) == '~')
					y1++;
				for (int ax = x; ax <= x1; ax++)
					for (int ay = y; ay <= y1; ay++)
						acidDone.Add(new Vector2I(ax, ay));
				AddChild(new Acid { Position = new Vector2(x * T, y * T), Size = new Vector2((x1 - x + 1) * T, (y1 - y + 1) * T) });
			}

		foreach (var t in Map.Things)
		{
			switch (t.Kind)
			{
				case 'S':
					Rocket = new Rocket { Level = this, Position = Feet(t.Cell) };
					AddChild(Rocket);
					break;
				case 'C':
					AddChild(new Checkpoint { Level = this, Position = Feet(t.Cell) });
					break;
				case >= 'c' and <= 'g':
					AddPickup(Pickup.Candy(t.Kind - 'c'), Center(t.Cell));
					break;
				case 'a':
					AddPickup(Pickup.Ammo(), Center(t.Cell));
					break;
				case 'r':
					AddPickup(Pickup.Key("red"), Center(t.Cell));
					break;
				case 'y':
					AddPickup(Pickup.Key("yellow"), Center(t.Cell));
					break;
				case 'n':
					AddPickup(Pickup.Key("green"), Center(t.Cell));
					break;
				case >= '1' and <= '4':
					AddPickup(Pickup.Part(t.Kind - '1'), Center(t.Cell));
					break;
				case 'R' or 'Y' or 'N':
					var door = new Door
					{
						KeyColor = t.Kind switch { 'R' => "red", 'Y' => "yellow", _ => "green" },
						Cells = t.Range.Y,
						Idx = Doors.Count,
						Level = this,
						Position = new Vector2((t.Cell.X + 0.5f) * T, t.Cell.Y * T),
					};
					Doors.Add(door);
					AddChild(door);
					break;
				case 'h' or 'v':
					var from = new Vector2(t.Cell.X * T + HoverPlatform.Width / 2f, t.Cell.Y * T);
					AddChild(new HoverPlatform
					{
						Level = this,
						From = from,
						To = from + new Vector2(t.Range.X, t.Range.Y) * T,
						Period = 2.2f + Mathf.Abs(t.Range.X + t.Range.Y) * 0.55f,
					});
					break;
				case 'o':
					AddEnemy(new Glorb { Level = this, Position = Feet(t.Cell) });
					break;
				case 'k':
					AddEnemy(new Klanker { Level = this, Position = Feet(t.Cell) });
					break;
				case 's':
					var c = Center(t.Cell);
					AddEnemy(new Sentry { Level = this, Position = c, Home = c, Range = t.Range.X * T });
					break;
			}
		}
	}

	void AddPickup(Pickup p, Vector2 pos)
	{
		p.Idx = Pickups.Count;
		p.Level = this;
		p.Position = pos;
		Pickups.Add(p);
		AddChild(p);
	}

	void AddEnemy<TE>(TE e) where TE : Node2D, IEnemy
	{
		switch (e)
		{
			case Glorb g: g.Idx = Enemies.Count; break;
			case Klanker k: k.Idx = Enemies.Count; break;
			case Sentry s: s.Idx = Enemies.Count; break;
		}
		Enemies.Add(e);
		_actors.AddChild(e);
	}

	void BuildDecor()
	{
		var decor = new Node2D { Name = "Decor", ZIndex = 1 };
		AddChild(decor);
		var taken = new HashSet<Vector2I>();
		foreach (var t in Map.Things)
			for (int dx = -1; dx <= 1; dx++)
				taken.Add(t.Cell + new Vector2I(dx, 0));
		for (int x = 2; x < LevelMap.W - 2; x++)
			for (int y = 1; y < LevelMap.H; y++)
			{
				if (!Map.Solid(x, y) || Map.At(x, y - 1) != ' ' || taken.Contains(new Vector2I(x, y - 1)))
					continue;
				bool cave = Map.Cave[x, y - 1];
				float r = _rng.Randf();
				var foot = new Vector2((x + _rng.RandfRange(0.2f, 0.8f)) * T, y * T + 4f);
				if (r < (cave ? 0.2f : 0.06f))
					Crystal(decor, foot, _rng.Randf() < 0.55f ? "crystal_purple" : "crystal_blue", _rng.RandfRange(cave ? 60f : 80f, cave ? 120f : 150f), false);
				else if (r < (cave ? 0.27f : 0.16f))
					decor.AddChild(new Plant { Position = foot, Seed = (int)_rng.Randi(), Scale = Vector2.One * _rng.RandfRange(0.7f, 1.15f) });
			}
		// Crystals hanging from cave ceilings.
		for (int x = 2; x < LevelMap.W - 2; x++)
			for (int y = 0; y < LevelMap.H - 1; y++)
				if (Map.Solid(x, y) && Map.Cave[x, y + 1] && Map.At(x, y + 1) == ' ' && _rng.Randf() < 0.12f)
					Crystal(decor, new Vector2((x + 0.5f) * T, (y + 1) * T - 4f), "crystal_blue", _rng.RandfRange(50f, 90f), true);
		// Rusty pipes poking out of the rock, as in the concept art.
		decor.AddChild(new Pipe { Position = new Vector2(100 * T, 12.5f * T), Length = 150f, Dir = -1 });
		decor.AddChild(new Pipe { Position = new Vector2(100 * T, 15.2f * T), Length = 90f, Dir = -1 });
		decor.AddChild(new Pipe { Position = new Vector2(106 * T, 17.4f * T), Length = 120f, Dir = 1 });
		decor.AddChild(new Pipe { Position = new Vector2(148 * T, 9.5f * T), Length = 170f, Dir = 1 });
		decor.AddChild(new Pipe { Position = new Vector2(184 * T, 13.5f * T), Length = 110f, Dir = -1 });
		decor.AddChild(new Pipe { Position = new Vector2(2 * T, 12.5f * T), Length = 130f, Dir = 1 });
	}

	static void Crystal(Node parent, Vector2 foot, string sprite, float height, bool hanging)
	{
		var tex = Kit.Tex($"res://assets/sprites/{sprite}.png");
		float s = height / tex.GetHeight();
		var spr = new Sprite2D
		{
			Texture = tex,
			Scale = new Vector2(s, hanging ? -s : s),
			Position = foot + new Vector2(0, hanging ? height / 2f : -height / 2f),
			FlipH = foot.X % 2f > 1f,
		};
		Kit.Halo(parent, sprite == "crystal_blue" ? new Color(0.3f, 0.7f, 1f, 0.35f) : new Color(0.8f, 0.35f, 1f, 0.35f), height * 1.6f,
			foot + new Vector2(0, hanging ? height * 0.4f : -height * 0.4f));
		parent.AddChild(spr);
	}
}

/// <summary>Parallax sky and distant canyon (cut from the rocket scene), drawn behind everything.</summary>
public partial class Backdrop : CanvasLayer
{
	readonly Node2D _canvas = new BackdropCanvas();

	public override void _Ready()
	{
		Layer = -10;
		AddChild(_canvas);
	}

	public override void _Process(double delta) => _canvas.QueueRedraw();
}

public partial class BackdropCanvas : Node2D
{
	public override void _Draw()
	{
		var size = GetViewportRect().Size;
		var cam = GetViewport().GetCamera2D();
		var c = cam?.GetScreenCenterPosition() ?? Vector2.Zero;
		var sky = Kit.Tex("res://assets/bg/sky.png");
		var canyon = Kit.Tex("res://assets/bg/canyon.png");
		float groundRef = 22 * Kit.T - 200f;

		DrawRect(new Rect2(Vector2.Zero, size), new Color(0.1f, 0.09f, 0.18f));
		float skyScale = size.Y * 1.05f / sky.GetHeight();
		float skyTop = -(c.Y - groundRef) * 0.04f - size.Y * 0.04f;
		Tile(sky, skyScale, c.X * 0.03f, skyTop, size);

		float canyonScale = size.Y * 0.95f / canyon.GetHeight();
		float canyonH = canyon.GetHeight() * canyonScale;
		float canyonBottom = size.Y * 0.93f - (c.Y - groundRef) * 0.35f;
		Tile(canyon, canyonScale, c.X * 0.22f, canyonBottom - canyonH, size);
		DrawRect(new Rect2(0, canyonBottom - 2f, size.X, Mathf.Max(size.Y - canyonBottom + 2f, 0f)), new Color(0.45f, 0.22f, 0.15f));
	}

	void Tile(Texture2D tex, float scale, float scroll, float top, Vector2 size)
	{
		float w = tex.GetWidth() * scale;
		float h = tex.GetHeight() * scale;
		float x = -Mathf.PosMod(scroll, w);
		for (; x < size.X; x += w)
			DrawTextureRect(tex, new Rect2(x, top, w + 1f, h), false);
	}
}

/// <summary>Swaying alien plant: teal and violet fronds with a glowing bulb.</summary>
public partial class Plant : Node2D
{
	public int Seed;
	float _t;

	public override void _Ready() => _t = Seed % 100;

	public override void _Process(double delta)
	{
		_t += (float)delta;
		Skew = Mathf.Sin(_t * 1.3f) * 0.08f;
	}

	public override void _Draw()
	{
		var rng = new RandomNumberGenerator { Seed = (ulong)Seed };
		int n = rng.RandiRange(5, 7);
		for (int i = 0; i < n; i++)
		{
			float a = Mathf.Lerp(-1.25f, 1.25f, i / (float)(n - 1)) + rng.RandfRange(-0.1f, 0.1f);
			float len = rng.RandfRange(34f, 58f) * (1f - Mathf.Abs(a) * 0.25f);
			var dir = Vector2.Up.Rotated(a);
			var side = dir.Orthogonal();
			var tip = dir * len + new Vector2(a * 10f, len * 0.15f * Mathf.Abs(a));
			var pts = new[] { -side * 3f, dir * len * 0.45f - side * 8f, tip, dir * len * 0.45f + side * 8f, side * 3f };
			var col = new Color(0.25f, 0.55f, 0.6f).Lerp(new Color(0.55f, 0.3f, 0.65f), rng.Randf());
			Kit.Poly(this, pts, col, 2f);
			DrawLine(Vector2.Zero, tip * 0.85f, col.Lightened(0.3f), 1.5f, true);
		}
		if (rng.Randf() < 0.6f)
		{
			var stalkTop = new Vector2(rng.RandfRange(-8, 8), -rng.RandfRange(60, 80));
			DrawLine(Vector2.Zero, stalkTop, Kit.Ink, 4f, true);
			DrawLine(Vector2.Zero, stalkTop, new Color(0.4f, 0.6f, 0.35f), 2f, true);
			var bulb = rng.Randf() < 0.5f ? new Color(1f, 0.7f, 0.25f) : new Color(0.45f, 0.95f, 1f);
			DrawCircle(stalkTop, 12f, new Color(bulb, 0.25f));
			Kit.Circle(this, stalkTop, 5f, bulb, 2f);
		}
	}
}

/// <summary>Rusty pipe sticking out of a rock face.</summary>
public partial class Pipe : Node2D
{
	public float Length = 120f;
	public int Dir = 1;

	public override void _Ready() => TextureRepeat = TextureRepeatEnum.Enabled;

	public override void _Draw()
	{
		var rust = Kit.Tex("res://assets/textures/rust.png");
		float r = 15f;
		var body = new Rect2(Dir > 0 ? 0 : -Length, -r, Length, r * 2f);
		DrawRect(body.Grow(3f), Kit.Ink);
		DrawTextureRectRegion(rust, body, new Rect2(0, 0, Length * 2f, r * 4f), new Color(0.85f, 0.8f, 0.8f));
		DrawRect(new Rect2(body.Position.X, -r + 3, body.Size.X, 5), new Color(1, 1, 1, 0.2f));
		DrawRect(new Rect2(body.Position.X, r - 7, body.Size.X, 7), new Color(0, 0, 0, 0.3f));
		foreach (float f in new[] { 0.35f, 1f })
		{
			float cx = Dir * (Length * f - 6f);
			Kit.RoundRect(this, new Rect2(cx - 6f, -r - 5f, 12f, r * 2f + 10f), 2f, new Color(0.42f, 0.36f, 0.33f), 2.5f);
		}
		// Dark opening at the end.
		Kit.Ellipse(this, new Vector2(Dir * Length, 0), new Vector2(5, r), new Color(0.08f, 0.06f, 0.06f), 2f);
	}
}
