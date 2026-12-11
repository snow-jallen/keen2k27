using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace PogoPatrol;

/// <summary>
/// Top-level flow: title menu, LAN lobby, playing, pause, win and game over.
///
/// Debug command-line options (after <c>--</c>):
///   --autostart          start a round immediately (solo, or as host with --host)
///   --host               host a LAN game
///   --join=IP            join a LAN game directly
///   --browse             open the LAN game browser
///   --warp=x,y,z --yaw=deg --pogo   place the local player
///   --gallery            pose a glorb and a drone in front of the camera
///   --shot=file.png [--shotdelay=s]  save a screenshot and quit
///   --selftest           scripted solo playthrough; prints SELFTEST PASS/FAIL
///   --nettest            client: grab the red keycard via the host, then report
///   --netlog             print network status every 2 seconds
/// </summary>
public partial class Main : Node
{
	enum State { Title, Browse, Lobby, Playing, Paused, Win, GameOver }

	/// <summary>One line on a menu screen.</summary>
	record Line(string Text, int Size, Color Color, bool Blink = false);

	State _state = State.Title;
	Level _level;
	Hud _hud;
	CanvasLayer _overlay;
	readonly Dictionary<string, string> _args = new();
	string _status = "";
	float _blink;
	readonly List<Label> _blinkers = new();
	bool _endReady;
	List<string> _browseList = new();
	float _netlogT;

	public override void _Ready()
	{
		ProcessMode = ProcessModeEnum.Always;
		SetupInput();
		foreach (var a in OS.GetCmdlineUserArgs())
		{
			var kv = a.TrimPrefix("--").Split('=', 2);
			_args[kv[0]] = kv.Length > 1 ? kv[1] : "1";
		}
		_hud = new Hud();
		AddChild(_hud);
		_hud.Visible = false;
		_overlay = new CanvasLayer { Layer = 10 };
		AddChild(_overlay);
		Net.I.HostsChanged += () =>
		{
			if (_state == State.Browse)
				ShowBrowse();
		};
		Net.I.Connected += OnConnected;
		Net.I.ConnectionFailed += () => ToTitle("Could not connect to that game.");
		Net.I.ServerLost += () =>
		{
			if (_state != State.Title)
				ToTitle("The host ended the session.");
		};
		Multiplayer.PeerConnected += OnPeerConnected;
		Multiplayer.PeerDisconnected += _ =>
		{
			if (_state == State.Lobby)
				ShowLobby();
		};
		ToTitle();
		if (_args.ContainsKey("host"))
			HostGame();
		if (_args.ContainsKey("browse"))
			Browse();
		if (_args.TryGetValue("join", out var ip))
			JoinGame(ip);
		else if (_args.ContainsKey("autostart") || _args.ContainsKey("selftest"))
			Callable.From(StartFromHost).CallDeferred();
		if (_args.ContainsKey("shot"))
			TakeShotLater();
		if (_args.ContainsKey("selftest"))
			SelfTest();
		if (_args.ContainsKey("nettest"))
			NetTest();
	}

	static void SetupInput()
	{
		Action("move_forward", Key(Godot.Key.W), Key(Godot.Key.Up), Axis(JoyAxis.LeftY, -1f));
		Action("move_back", Key(Godot.Key.S), Key(Godot.Key.Down), Axis(JoyAxis.LeftY, 1f));
		Action("move_left", Key(Godot.Key.A), Key(Godot.Key.Left), Axis(JoyAxis.LeftX, -1f));
		Action("move_right", Key(Godot.Key.D), Key(Godot.Key.Right), Axis(JoyAxis.LeftX, 1f));
		Action("jump", Key(Godot.Key.Space), Joy(JoyButton.A));
		Action("pogo", Key(Godot.Key.Shift), Key(Godot.Key.Alt), Joy(JoyButton.B));
		Action("fire", new InputEventMouseButton { ButtonIndex = MouseButton.Left }, Key(Godot.Key.Ctrl), Key(Godot.Key.F),
			Joy(JoyButton.X), Axis(JoyAxis.TriggerRight, 1f));
		Action("cam_left", Key(Godot.Key.Q), Joy(JoyButton.LeftShoulder));
		Action("cam_right", Key(Godot.Key.E), Joy(JoyButton.RightShoulder));
	}

	static void Action(string action, params InputEvent[] events)
	{
		if (!InputMap.HasAction(action))
			InputMap.AddAction(action, 0.25f);
		foreach (var e in events)
			InputMap.ActionAddEvent(action, e);
	}

	static InputEventKey Key(Key k) => new() { PhysicalKeycode = k };
	static InputEventJoypadButton Joy(JoyButton b) => new() { ButtonIndex = b };
	static InputEventJoypadMotion Axis(JoyAxis axis, float v) => new() { Axis = axis, AxisValue = v };

	// --- flow --------------------------------------------------------------------------

	void NewLevel(bool game)
	{
		if (_level != null)
		{
			RemoveChild(_level);
			_level.QueueFree();
		}
		_level = new Level { Name = "Level", ProcessMode = ProcessModeEnum.Pausable };
		AddChild(_level);
		_level.Build(game);
		if (game)
		{
			_level.Won += OnWon;
			_level.Lost += OnLost;
		}
	}

	void ToTitle(string msg = "")
	{
		_state = State.Title;
		Net.I.StopListening();
		Net.I.Leave();
		GetTree().Paused = false;
		Input.MouseMode = Input.MouseModeEnum.Visible;
		_hud.Visible = false;
		NewLevel(false);
		_status = msg;
		ShowTitle();
	}

	void Solo()
	{
		Net.I.Leave();
		StartFromHost();
	}

	void HostGame()
	{
		if (Net.I.Host() != Error.Ok)
		{
			_status = $"Could not host a game (is port {Net.GamePort} in use?)";
			ShowTitle();
			return;
		}
		_state = State.Lobby;
		ShowLobby();
	}

	void Browse()
	{
		_state = State.Browse;
		Net.I.StartListening();
		ShowBrowse();
	}

	void JoinGame(string ip)
	{
		Net.I.StopListening();
		if (Net.I.Join(ip) != Error.Ok)
		{
			ToTitle($"Could not join {ip}");
			return;
		}
		_state = State.Lobby;
		_status = $"Connecting to {ip} ...";
		ShowLobby();
	}

	void OnConnected()
	{
		if (_state != State.Lobby)
			return;
		_status = "Connected!";
		ShowLobby();
	}

	void OnPeerConnected(long id)
	{
		if (_state == State.Lobby)
			ShowLobby();
		if (Net.I.IsHost() && _state is State.Playing or State.Paused)
		{
			RpcId(id, MethodName.RpcStartGame);
			_level.SendWorldTo(id);
			GameState.I.Say("A new player joined!");
		}
	}

	void StartFromHost()
	{
		if (Net.I.IsOnline() && !Net.I.IsHost())
			return;
		Rpc(MethodName.RpcStartGame);
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	void RpcStartGame()
	{
		ClearOverlay();
		GetTree().Paused = false;
		GameState.I.Reset(Level.Spawn);
		NewLevel(true);
		_hud.Player = _level.LocalPlayer;
		_hud.Visible = true;
		_hud.StartRound();
		_state = State.Playing;
		_endReady = false;
		Input.MouseMode = Input.MouseModeEnum.Captured;
		Sfx.I.Play("start");
		GameState.I.Say("Your ship, the STAR HOPPER, is missing 4 parts.\nFind them and bring them back to the ship!");
		ApplyDebugArgs();
	}

	void SetPaused(bool on)
	{
		var p = _level.LocalPlayer;
		if (on)
		{
			_state = State.Paused;
			if (!Net.I.IsOnline())
				GetTree().Paused = true;
			if (p != null)
				p.ControlsEnabled = false;
			Input.MouseMode = Input.MouseModeEnum.Visible;
			ShowScreen("PAUSED", new Line[]
			{
				new("[ESC]  resume", 34, Colors.White),
				new("[Q]  quit to title", 34, Colors.White),
			});
		}
		else
		{
			_state = State.Playing;
			GetTree().Paused = false;
			if (p != null)
				p.ControlsEnabled = true;
			Input.MouseMode = Input.MouseModeEnum.Captured;
			ClearOverlay();
		}
	}

	async void OnWon()
	{
		_state = State.Win;
		_endReady = false;
		ClearOverlay();
		Input.MouseMode = Input.MouseModeEnum.Visible;
		await Wait(5f);
		if (_state != State.Win)
			return;
		_endReady = true;
		ShowScreen("MISSION COMPLETE!", new Line[]
		{
			new("The STAR HOPPER blasts off for home.", 34, new Color(0.6f, 0.95f, 1f)),
			new($"FINAL SCORE  {GameState.I.Score:N0}", 48, new Color(1f, 0.95f, 0.6f)),
			new(EndPrompt(), 30, Colors.White, true),
		});
	}

	async void OnLost()
	{
		_state = State.GameOver;
		_endReady = false;
		if (_level.LocalPlayer != null)
			_level.LocalPlayer.ControlsEnabled = false;
		Input.MouseMode = Input.MouseModeEnum.Visible;
		await Wait(1.5f);
		if (_state != State.GameOver)
			return;
		_endReady = true;
		ShowScreen("GAME OVER", new Line[]
		{
			new($"FINAL SCORE  {GameState.I.Score:N0}", 44, new Color(1f, 0.95f, 0.6f)),
			new(EndPrompt(), 30, Colors.White, true),
		}, new Color(1f, 0.35f, 0.25f));
	}

	static string EndPrompt()
	{
		if (!Net.I.IsOnline())
			return "[ENTER]  back to title";
		return Net.I.IsHost()
			? "[ENTER]  play again with everyone     [ESC]  quit to title"
			: "Waiting for the host to start another round...     [ESC]  leave";
	}

	// --- input ---------------------------------------------------------------------------

	public override void _UnhandledInput(InputEvent e)
	{
		if (e is InputEventJoypadButton jb && jb.Pressed && jb.ButtonIndex == JoyButton.Start)
		{
			MenuKey(_state is State.Playing or State.Paused ? Godot.Key.Escape : Godot.Key.Enter);
			return;
		}
		if (e is InputEventKey k && k.Pressed && !k.Echo)
			MenuKey(k.PhysicalKeycode);
		else if (_state == State.Playing && e is InputEventMouseButton mb && mb.Pressed && Input.MouseMode != Input.MouseModeEnum.Captured)
			Input.MouseMode = Input.MouseModeEnum.Captured;
	}

	void MenuKey(Key k)
	{
		bool enter = k is Godot.Key.Enter or Godot.Key.KpEnter;
		switch (_state)
		{
			case State.Title:
				if (k is Godot.Key.Key1 or Godot.Key.Kp1 || enter)
				{
					Sfx.I.Play("menu");
					Solo();
				}
				else if (k is Godot.Key.Key2 or Godot.Key.Kp2 or Godot.Key.H)
				{
					Sfx.I.Play("menu");
					HostGame();
				}
				else if (k is Godot.Key.Key3 or Godot.Key.Kp3 or Godot.Key.J)
				{
					Sfx.I.Play("menu");
					Browse();
				}
				break;
			case State.Browse:
				if (k == Godot.Key.Escape)
					ToTitle();
				else if (k == Godot.Key.L)
					JoinGame("127.0.0.1");
				else if (k >= Godot.Key.Key1 && k <= Godot.Key.Key9)
				{
					int i = (int)(k - Godot.Key.Key1);
					if (i < _browseList.Count)
						JoinGame(_browseList[i]);
				}
				break;
			case State.Lobby:
				if (k == Godot.Key.Escape)
					ToTitle();
				else if (enter && Net.I.IsHost())
					StartFromHost();
				break;
			case State.Playing:
				if (k == Godot.Key.Escape)
					SetPaused(true);
				break;
			case State.Paused:
				if (k == Godot.Key.Escape || enter)
					SetPaused(false);
				else if (k == Godot.Key.Q)
					ToTitle();
				break;
			case State.Win:
			case State.GameOver:
				if (!_endReady)
					return;
				if (k == Godot.Key.Escape)
					ToTitle();
				else if (enter)
				{
					if (!Net.I.IsOnline())
						ToTitle();
					else if (Net.I.IsHost())
						StartFromHost();
				}
				break;
		}
	}

	// --- screens ---------------------------------------------------------------------------

	void ClearOverlay()
	{
		foreach (var c in _overlay.GetChildren())
			c.QueueFree();
		_blinkers.Clear();
	}

	void ShowScreen(string title, IEnumerable<Line> lines, Color? titleColor = null)
	{
		ClearOverlay();
		var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
		root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		_overlay.AddChild(root);
		var shade = new ColorRect { Color = new Color(0.02f, 0.02f, 0.08f, 0.45f), MouseFilter = Control.MouseFilterEnum.Ignore };
		shade.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		root.AddChild(shade);
		var v = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
		v.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		v.AddThemeConstantOverride("separation", 12);
		root.AddChild(v);
		var t = _hud.MakeLabel(title, 110, titleColor ?? new Color(1f, 0.78f, 0.2f));
		t.LabelSettings.OutlineSize = 24;
		t.LabelSettings.OutlineColor = new Color(0.35f, 0.08f, 0.02f);
		t.LabelSettings.ShadowSize = 8;
		t.HorizontalAlignment = HorizontalAlignment.Center;
		v.AddChild(t);
		foreach (var line in lines)
		{
			if (line.Text == "")
			{
				v.AddChild(new Control { CustomMinimumSize = new Vector2(0, line.Size) });
				continue;
			}
			var l = _hud.MakeLabel(line.Text, line.Size, line.Color);
			l.HorizontalAlignment = HorizontalAlignment.Center;
			v.AddChild(l);
			if (line.Blink)
				_blinkers.Add(l);
		}
	}

	void ShowTitle()
	{
		ShowScreen("POGO PATROL", new Line[]
		{
			new("2K27  ·  CANYON OF THE GLORBS", 34, new Color(0.5f, 0.9f, 1f)),
			new("", 24, Colors.White),
			new("[1]  SOLO GAME", 38, Colors.White, true),
			new("[2]  HOST LAN GAME", 38, Colors.White),
			new("[3]  JOIN LAN GAME", 38, Colors.White),
			new("", 24, Colors.White),
			new("Recover the 4 lost parts of your ship, the STAR HOPPER, and blast off!", 22, new Color(0.9f, 0.9f, 0.9f)),
			new("WASD move · Mouse / Q E camera · SPACE jump · SHIFT pogo · CLICK / F fire · ESC menu", 20, new Color(0.8f, 0.85f, 0.9f)),
			new("", 10, Colors.White),
			new(_status != "" ? _status : " ", 24, new Color(1f, 0.55f, 0.45f)),
		});
	}

	void ShowBrowse()
	{
		_browseList = Net.I.Hosts.Keys.OrderBy(k => k).ToList();
		var lines = new List<Line>
		{
			new("Searching the LAN for games...", 30, new Color(0.6f, 0.9f, 1f), true),
			new("", 16, Colors.White),
		};
		if (_browseList.Count == 0)
			lines.Add(new("No games found yet. Ask a friend to pick HOST LAN GAME.", 24, new Color(0.85f, 0.85f, 0.85f)));
		for (int i = 0; i < Mathf.Min(_browseList.Count, 9); i++)
		{
			var ip = _browseList[i];
			var h = Net.I.Hosts[ip];
			lines.Add(new($"[{i + 1}]  {h.Name}   {ip}   {h.Players}/{Net.MaxPlayers} players", 32, Colors.White));
		}
		if (Net.I.ListenError != "")
			lines.Add(new(Net.I.ListenError, 22, new Color(1f, 0.55f, 0.45f)));
		lines.Add(new("", 16, Colors.White));
		lines.Add(new("[L]  join a game on this PC (localhost)        [ESC]  back", 24, new Color(0.85f, 0.85f, 0.85f)));
		ShowScreen("JOIN LAN GAME", lines);
	}

	void ShowLobby()
	{
		int n = Net.I.AllIds().Count;
		if (Net.I.IsHost())
		{
			var addrs = string.Join(", ", Net.I.LanAddresses());
			ShowScreen("HOSTING", new Line[]
			{
				new($"Players connected: {n} / {Net.MaxPlayers}", 40, new Color(0.6f, 1f, 0.7f)),
				new("Others on your network can pick JOIN LAN GAME to find you.", 24, new Color(0.9f, 0.9f, 0.9f)),
				new($"Your LAN address: {(addrs != "" ? addrs : "unknown")}  (UDP port {Net.GamePort})", 22, new Color(0.8f, 0.85f, 0.9f)),
				new("", 16, Colors.White),
				new("[ENTER]  start the game        [ESC]  cancel", 30, Colors.White, true),
			});
		}
		else
		{
			bool waiting = Net.I.IsOnline() && Multiplayer.MultiplayerPeer.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;
			ShowScreen("JOINING", new Line[]
			{
				new(_status, 30, new Color(0.6f, 0.9f, 1f)),
				new(waiting ? $"Waiting for the host to start... ({n} players)" : " ", 30, Colors.White, true),
				new("", 16, Colors.White),
				new("[ESC]  cancel", 26, new Color(0.85f, 0.85f, 0.85f)),
			});
		}
	}

	public override void _Process(double deltaD)
	{
		float delta = (float)deltaD;
		_blink += delta;
		foreach (var l in _blinkers)
			if (IsInstanceValid(l))
				l.Modulate = new Color(1, 1, 1, 0.35f + 0.65f * Mathf.Abs(Mathf.Sin(_blink * 3f)));
		if (_args.ContainsKey("netlog"))
		{
			_netlogT -= delta;
			if (_netlogT <= 0f)
			{
				_netlogT = 2f;
				PrintNetlog();
			}
		}
	}

	// --- debug helpers ---------------------------------------------------------------------

	void ApplyDebugArgs()
	{
		var p = _level.LocalPlayer;
		if (p == null)
			return;
		if (_args.TryGetValue("warp", out var warp))
		{
			var c = warp.Split(',');
			p.GlobalPosition = new Vector3(c[0].ToFloat(), c[1].ToFloat(), c[2].ToFloat());
		}
		if (_args.TryGetValue("yaw", out var yaw))
			p.Rig.Yaw = Mathf.DegToRad(yaw.ToFloat());
		if (_args.ContainsKey("pogo"))
			p.Pogo = true;
		if (_args.ContainsKey("gallery"))
		{
			// Pose a glorb and a drone right in front of the camera for close-up screenshots.
			var fwd = p.Rig.YawBasis().Z * -1f;
			var right = p.Rig.YawBasis().X;
			_level.AddChild(new Glorb { Level = _level, Position = p.GlobalPosition + fwd * 2.6f - right * 1.1f });
			var s = p.GlobalPosition + fwd * 3.2f + right * 1.3f + Vector3.Up * 1.6f;
			_level.AddChild(new Sentry { Level = _level, Position = s, PointA = s, PointB = s });
		}
		p.Rig.Snap();
	}

	async Task Wait(float seconds) =>
		await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

	async void TakeShotLater()
	{
		await Wait(_args.TryGetValue("shotdelay", out var d) ? d.ToFloat() : 5f);
		await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
		var path = _args["shot"];
		GetViewport().GetTexture().GetImage().SavePng(path);
		GD.Print($"SHOT saved {path}");
		if (!_args.ContainsKey("selftest") && !_args.ContainsKey("nettest"))
			GetTree().Quit();
	}

	void PrintNetlog()
	{
		var players = new List<string>();
		if (_level?.GetNodeOrNull("Players") is Node root)
			foreach (var n in root.GetChildren())
				if (n is Player p)
					players.Add($"{p.Name}{(p.IsLocal ? "*" : "")}@{p.GlobalPosition.Snapped(Vector3.One * 0.1f)}");
		var gs = GameState.I;
		GD.Print($"NETLOG me={Net.I.MyId()} host={Net.I.IsHost()} state={_state} players=[{string.Join(", ", players)}] " +
			$"keys=[{string.Join(",", gs.Keys)}] score={gs.Score} lives={gs.Lives} lan_hosts=[{string.Join(",", Net.I.Hosts.Keys)}]");
	}

	async void SelfTest()
	{
		await Wait(1.5f);
		var fails = new List<string>();
		var p = _level.LocalPlayer;
		p.Invuln = 9999f;

		// Blaster knocks out a glorb.
		var g = (Glorb)_level.Enemies[0];
		p.GlobalPosition = g.GlobalPosition + new Vector3(0, 0.2f, 4);
		p.Velocity = Vector3.Zero;
		await Wait(0.1f);
		p.FaceTowards(g.GlobalPosition);
		p.Fire();
		await Wait(0.8f);
		if (IsInstanceValid(g) && g.Alive())
			fails.Add("blaster did not knock out a glorb");

		// Three hits take down a sentry.
		var s = _level.Enemies.OfType<Sentry>().First();
		for (int i = 0; i < 3; i++)
			_level.Request("hit", s.Idx);
		await Wait(0.3f);
		if (s.Alive())
			fails.Add("sentry survived three hits");

		// Collect every keycard and ship part.
		foreach (var pk in _level.Pickups.Where(x => x.PickupKind is Pickup.Kind.Key or Pickup.Kind.Part))
		{
			p.GlobalPosition = pk.GlobalPosition - new Vector3(0, 0.5f, 0);
			p.Velocity = Vector3.Zero;
			await Wait(0.25f);
			if (!pk.Taken)
				fails.Add($"could not collect {pk.Name}");
		}
		if (GameState.I.Parts != 4 || GameState.I.Keys.Count != 3)
			fails.Add($"team state wrong: parts={GameState.I.Parts} keys={string.Join(",", GameState.I.Keys)}");

		// Doors open with the keycards.
		foreach (var d in _level.Doors)
		{
			p.GlobalPosition = d.GlobalPosition + new Vector3(0, -2.5f, 3f);
			p.Velocity = Vector3.Zero;
			await Wait(0.4f);
			if (!d.Opened)
				fails.Add($"{d.KeyColor} door did not open");
		}

		// Dying costs a life and respawns at the checkpoint.
		int lives = GameState.I.Lives;
		p.Die(true, "selftest");
		await Wait(2.2f);
		if (GameState.I.Lives != lives - 1 || p.Dead)
			fails.Add($"death/respawn failed (lives {lives} -> {GameState.I.Lives}, dead={p.Dead})");
		p.Invuln = 9999f;

		// Board the ship to win.
		p.GlobalPosition = _level.Rocket.ToGlobal(new Vector3(0, 0.2f, -3));
		p.Velocity = Vector3.Zero;
		await Wait(0.6f);
		if (_state != State.Win)
			fails.Add("boarding the rocket did not win");

		GD.Print("SELFTEST " + (fails.Count == 0 ? "PASS" : "FAIL: " + string.Join("; ", fails)));
		if (!_args.ContainsKey("shot"))
			GetTree().Quit(fails.Count == 0 ? 0 : 1);
	}

	async void NetTest()
	{
		for (int i = 0; i < 60 && _state != State.Playing; i++)
			await Wait(0.25f);
		await Wait(1.5f);
		var p = _level.LocalPlayer;
		if (p == null)
		{
			GD.Print("NETTEST FAIL: no round started");
			GetTree().Quit(1);
			return;
		}
		p.Invuln = 9999f;
		var key = _level.Pickups.First(x => x.PickupKind == Pickup.Kind.Key && x.KeyColor == "red");
		p.GlobalPosition = key.GlobalPosition - new Vector3(0, 0.5f, 0);
		p.Velocity = Vector3.Zero;
		await Wait(1.5f);
		bool ok = key.Taken && GameState.I.Keys.Contains("red");
		GD.Print($"NETTEST {(ok ? "PASS" : "FAIL")}: red key taken={key.Taken} team keys=[{string.Join(",", GameState.I.Keys)}] peers=[{string.Join(",", Net.I.AllIds())}]");
		if (!_args.ContainsKey("shot"))
			GetTree().Quit(ok ? 0 : 1);
	}
}
