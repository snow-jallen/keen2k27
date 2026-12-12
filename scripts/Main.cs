using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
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
///   --browse             open the LAN game browser (--address: the join-by-address screen)
///   --warp=x,y --pogo    place the local player (tile coordinates)
///   --gallery            pose a glorb, a klanker and a drone next to the player
///   --shot=file.png [--shotdelay=s]  save a screenshot and quit
///   --selftest           scripted solo playthrough; prints SELFTEST PASS/FAIL
///   --nettest            client: grab the red keycard via the host, then report
///   --netlog             print network status every 2 seconds
///   --touch              show the touch controls (a --demo then taps them instead of pressing keys)
/// </summary>
public partial class Main : Node
{
	enum State { Title, Browse, Address, Lobby, Playing, Paused, Win, GameOver }

	/// <summary>One line on a menu screen. Lines with a Tap key can be clicked or tapped.</summary>
	record Line(string Text, int Size, Color Color, bool Blink = false, Key? Tap = null);

	const string LastAddressFile = "user://last_address.txt";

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
	TouchControls _touch;
	System.Action _screen;
	LineEdit _address;

	public override void _Ready()
	{
		ProcessMode = ProcessModeEnum.Always;
		SetupInput();
		foreach (var a in OS.GetCmdlineUserArgs())
		{
			var kv = a.TrimPrefix("--").Split('=', 2);
			_args[kv[0]] = kv.Length > 1 ? kv[1] : "1";
		}
		TouchControls.Init(OS.HasFeature("mobile") || _args.ContainsKey("touch"));
		var touchLayer = new CanvasLayer { Layer = 6 };
		AddChild(touchLayer);
		_touch = new TouchControls();
		touchLayer.AddChild(_touch);
		_touch.PausePressed += () => MenuKey(Godot.Key.Escape);
		TouchControls.ActiveChanged += () =>
		{
			// Menus swap "[1]" key hints for buttons, so redraw the one showing.
			if (_screen != null && _state != State.Address)
				_screen();
		};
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
		if (_args.ContainsKey("address"))
			ShowAddress();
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
		Action("look_up", Key(Godot.Key.W), Key(Godot.Key.Up), Axis(JoyAxis.LeftY, -1f), Joy(JoyButton.DpadUp));
		Action("look_down", Key(Godot.Key.S), Key(Godot.Key.Down), Axis(JoyAxis.LeftY, 1f), Joy(JoyButton.DpadDown));
		Action("move_left", Key(Godot.Key.A), Key(Godot.Key.Left), Axis(JoyAxis.LeftX, -1f), Joy(JoyButton.DpadLeft));
		Action("move_right", Key(Godot.Key.D), Key(Godot.Key.Right), Axis(JoyAxis.LeftX, 1f), Joy(JoyButton.DpadRight));
		Action("jump", Key(Godot.Key.Space), Key(Godot.Key.Z), Joy(JoyButton.A));
		Action("pogo", Key(Godot.Key.Shift), Key(Godot.Key.Alt), Key(Godot.Key.X), Joy(JoyButton.B));
		Action("fire", new InputEventMouseButton { ButtonIndex = MouseButton.Left }, Key(Godot.Key.Ctrl), Key(Godot.Key.F), Key(Godot.Key.C),
			Joy(JoyButton.X), Axis(JoyAxis.TriggerRight, 1f));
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
		Sfx.I.Play("start");
		if (!_args.ContainsKey("demo"))
			GameState.I.Say("Your ship, the STAR HOPPER, crash-landed at the far end of the canyon\nand lost 4 parts on the way down. Find them and fly home!");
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
			ShowPaused();
		}
		else
		{
			_state = State.Playing;
			GetTree().Paused = false;
			if (p != null)
				p.ControlsEnabled = true;
			ClearOverlay();
		}
	}

	void ShowPaused()
	{
		ShowScreen("PAUSED", new Line[]
		{
			new("[ESC]  resume", 34, Colors.White, Tap: Godot.Key.Escape),
			new("[Q]  quit to title", 34, Colors.White, Tap: Godot.Key.Q),
		});
		_screen = ShowPaused;
	}

	async void OnWon()
	{
		_state = State.Win;
		_endReady = false;
		ClearOverlay();
		await Wait(5f);
		if (_state != State.Win)
			return;
		_endReady = true;
		ShowWin();
	}

	void ShowWin()
	{
		ShowScreen("MISSION COMPLETE!", new Line[]
		{
			new("The STAR HOPPER blasts off for home.", 34, new Color(0.6f, 0.95f, 1f)),
			new($"FINAL SCORE  {GameState.I.Score:N0}", 48, new Color(1f, 0.95f, 0.6f)),
		}.Concat(EndPrompt()));
		_screen = ShowWin;
	}

	async void OnLost()
	{
		_state = State.GameOver;
		_endReady = false;
		if (_level.LocalPlayer != null)
			_level.LocalPlayer.ControlsEnabled = false;
		await Wait(1.5f);
		if (_state != State.GameOver)
			return;
		_endReady = true;
		ShowGameOver();
	}

	void ShowGameOver()
	{
		ShowScreen("GAME OVER", new Line[]
		{
			new($"FINAL SCORE  {GameState.I.Score:N0}", 44, new Color(1f, 0.95f, 0.6f)),
		}.Concat(EndPrompt()), new Color(1f, 0.35f, 0.25f));
		_screen = ShowGameOver;
	}

	static IEnumerable<Line> EndPrompt()
	{
		if (!Net.I.IsOnline())
			return new Line[] { new("[ENTER]  back to title", 30, Colors.White, true, Godot.Key.Enter) };
		return Net.I.IsHost()
			? new Line[]
			{
				new("[ENTER]  play again with everyone", 30, Colors.White, true, Godot.Key.Enter),
				new("[ESC]  quit to title", 26, Colors.White, Tap: Godot.Key.Escape),
			}
			: new Line[]
			{
				new("Waiting for the host to start another round...", 30, Colors.White, true),
				new("[ESC]  leave", 26, Colors.White, Tap: Godot.Key.Escape),
			};
	}

	// --- input ---------------------------------------------------------------------------

	public override void _Notification(int what)
	{
		// Android back button and app switching.
		if (what == NotificationWMGoBackRequest)
		{
			if (_state == State.Title)
				GetTree().Quit();
			else
				MenuKey(Godot.Key.Escape);
		}
		else if (what == NotificationApplicationPaused && _state == State.Playing)
		{
			SetPaused(true);
		}
	}

	public override void _UnhandledInput(InputEvent e)
	{
		if (e is InputEventJoypadButton jb && jb.Pressed && jb.ButtonIndex == JoyButton.Start)
		{
			MenuKey(_state is State.Playing or State.Paused ? Godot.Key.Escape : Godot.Key.Enter);
			return;
		}
		if (e is InputEventKey k && k.Pressed && !k.Echo)
			MenuKey(k.PhysicalKeycode);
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
				else if (k == Godot.Key.A)
					ShowAddress();
				else if (k >= Godot.Key.Key1 && k <= Godot.Key.Key9)
				{
					int i = (int)(k - Godot.Key.Key1);
					if (i < _browseList.Count)
						JoinGame(_browseList[i]);
				}
				break;
			case State.Address:
				if (k == Godot.Key.Escape)
					Browse();
				else if (enter && _address != null)
					JoinAddress(_address.Text);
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
		_screen = null;
		_address = null;
	}

	VBoxContainer ShowScreen(string title, IEnumerable<Line> lines, Color? titleColor = null)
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
			bool button = TouchControls.Active && line.Tap != null;
			// On a touch screen the options become buttons, without the "[1]" key hints.
			var text = button ? Regex.Replace(line.Text, @"^\[[^\]]+\]\s+", "").ToUpper() : line.Text;
			var l = _hud.MakeLabel(text, line.Size, line.Color);
			l.HorizontalAlignment = HorizontalAlignment.Center;
			Control hit = l;
			if (button)
			{
				var panel = Hud.MakePanel(new Vector2(480, 0));
				panel.AddChild(l);
				var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
				center.AddChild(panel);
				v.AddChild(center);
				hit = panel;
			}
			else
			{
				v.AddChild(l);
			}
			if (line.Tap is Key tap)
			{
				hit.MouseFilter = Control.MouseFilterEnum.Stop;
				hit.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
				hit.GuiInput += ev =>
				{
					if (ev is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
					{
						hit.AcceptEvent();
						MenuKey(tap);
					}
				};
			}
			if (line.Blink && !button)
				_blinkers.Add(l);
		}
		return v;
	}

	void ShowTitle()
	{
		ShowScreen("POGO PATROL", new Line[]
		{
			new("2K27  ·  CANYON OF THE GLORBS", 34, new Color(0.5f, 0.9f, 1f)),
			new("", 24, Colors.White),
			new("[1]  SOLO GAME", 38, Colors.White, true, Godot.Key.Key1),
			new("[2]  HOST LAN GAME", 38, Colors.White, Tap: Godot.Key.Key2),
			new("[3]  JOIN LAN GAME", 38, Colors.White, Tap: Godot.Key.Key3),
			new("", 24, Colors.White),
			new("Pogo across the canyon, find the 4 lost parts of the STAR HOPPER, and blast off!", 22, new Color(0.9f, 0.9f, 0.9f)),
			new(Hud.Controls, 20, new Color(0.8f, 0.85f, 0.9f)),
			new("", 10, Colors.White),
			new(_status != "" ? _status : " ", 24, new Color(1f, 0.55f, 0.45f)),
		});
		_screen = ShowTitle;
	}

	void ShowBrowse()
	{
		_browseList = Net.I.Hosts.Keys.OrderBy(k => k).ToList();
		var lines = new List<Line>
		{
			new("Searching the LAN for games...", 30, new Color(0.6f, 0.9f, 1f), true),
			new("", 16, Colors.White),
		};
		// iOS blocks LAN broadcasts unless Apple grants the multicast entitlement.
		if (_browseList.Count == 0 && OS.HasFeature("ios"))
			lines.Add(new("iPhones and iPads can't search the LAN. Type in the host's address below.", 24, new Color(0.85f, 0.85f, 0.85f)));
		else if (_browseList.Count == 0)
			lines.Add(new("No games found yet. Ask a friend to pick HOST LAN GAME.", 24, new Color(0.85f, 0.85f, 0.85f)));
		for (int i = 0; i < Mathf.Min(_browseList.Count, 9); i++)
		{
			var ip = _browseList[i];
			var h = Net.I.Hosts[ip];
			lines.Add(new($"[{i + 1}]  {h.Name}   {ip}   {h.Players}/{Net.MaxPlayers} players", 32, Colors.White, Tap: Godot.Key.Key1 + i));
		}
		if (Net.I.ListenError != "")
			lines.Add(new(Net.I.ListenError, 22, new Color(1f, 0.55f, 0.45f)));
		lines.Add(new("", 16, Colors.White));
		lines.Add(new("[A]  type in the host's address", 26, new Color(0.85f, 0.85f, 0.85f), Tap: Godot.Key.A));
		if (!TouchControls.Active)
			lines.Add(new("[L]  join a game on this PC (localhost)", 24, new Color(0.85f, 0.85f, 0.85f), Tap: Godot.Key.L));
		lines.Add(new("[ESC]  back", 24, new Color(0.85f, 0.85f, 0.85f), Tap: Godot.Key.Escape));
		ShowScreen("JOIN LAN GAME", lines);
		_screen = ShowBrowse;
	}

	/// <summary>Join by typing the host's IP, for networks that block the LAN search.</summary>
	void ShowAddress()
	{
		_state = State.Address;
		Net.I.StopListening();
		var v = ShowScreen("JOIN BY ADDRESS", new Line[]
		{
			new("Type the LAN address shown on the host's HOSTING screen:", 28, new Color(0.6f, 0.9f, 1f)),
			new("", 90, Colors.White),
			new("[ENTER]  join", 32, Colors.White, Tap: Godot.Key.Enter),
			new("[ESC]  back", 26, new Color(0.85f, 0.85f, 0.85f), Tap: Godot.Key.Escape),
		});
		var last = FileAccess.FileExists(LastAddressFile) ? FileAccess.GetFileAsString(LastAddressFile).StripEdges() : "";
		if (last == "" && Net.I.LanAddresses().FirstOrDefault() is string mine)
			last = mine[..(mine.LastIndexOf('.') + 1)];
		_address = new LineEdit
		{
			Text = last,
			PlaceholderText = "192.168.1.20",
			CustomMinimumSize = new Vector2(520, 76),
			Alignment = HorizontalAlignment.Center,
			VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.Url,
		};
		_address.AddThemeFontOverride("font", Kit.Font);
		_address.AddThemeFontSizeOverride("font_size", 40);
		_address.TextSubmitted += JoinAddress;
		var center = new CenterContainer();
		center.AddChild(_address);
		// Put the field in place of the spacer under the prompt.
		var spacer = v.GetChild(2);
		v.AddChild(center);
		v.MoveChild(center, 2);
		v.RemoveChild(spacer);
		spacer.QueueFree();
		_address.GrabFocus();
		_address.CaretColumn = last.Length;
	}

	void JoinAddress(string text)
	{
		var ip = text.StripEdges();
		if (!ip.IsValidIPAddress())
		{
			Sfx.I.Play("denied");
			return;
		}
		using (var f = FileAccess.Open(LastAddressFile, FileAccess.ModeFlags.Write))
			f?.StoreString(ip);
		Sfx.I.Play("menu");
		JoinGame(ip);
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
				new("[ENTER]  start the game", 30, Colors.White, true, Godot.Key.Enter),
				new("[ESC]  cancel", 26, Colors.White, Tap: Godot.Key.Escape),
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
				new("[ESC]  cancel", 26, new Color(0.85f, 0.85f, 0.85f), Tap: Godot.Key.Escape),
			});
		}
		_screen = ShowLobby;
	}

	public override void _Process(double deltaD)
	{
		float delta = (float)deltaD;
		_blink += delta;
		_touch.InGame = _state == State.Playing && _level?.LocalPlayer != null;
		_touch.Player = _level?.LocalPlayer;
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
			p.GlobalPosition = new Vector2((c[0].ToFloat() + 0.5f) * Kit.T, (c[1].ToFloat() + 1f) * Kit.T);
		}
		if (_args.ContainsKey("pogo"))
			p.Pogo = true;
		_level.SnapCamera();
		if (_args.ContainsKey("gallery"))
		{
			// Pose one of each enemy next to the player for close-up screenshots.
			p.Invuln = 9999f;
			var at = p.GlobalPosition;
			var actors = _level.GetNode("Actors");
			actors.AddChild(new Glorb { Level = _level, Position = at + new Vector2(170, 0) });
			actors.AddChild(new Klanker { Level = _level, Position = at + new Vector2(330, 0) });
			var s = at + new Vector2(250, -230);
			actors.AddChild(new Sentry { Level = _level, Position = s, Home = s, Range = 0f });
		}
		if (_args.TryGetValue("give", out var give))
		{
			foreach (var item in give.Split(','))
			{
				if (item == "parts")
					for (int i = 0; i < 4; i++)
						GameState.I.AddPart(i);
				else
					GameState.I.AddKey(item);
			}
		}
		if (_args.TryGetValue("demo", out var demo))
			RunDemo(demo);
		if (_args.TryGetValue("icon", out var icon))
			MakeIcon(icon);
	}

	/// <summary>Saves a close-up of the hero as the app icon (--icon=file.png), then quits.</summary>
	async void MakeIcon(string path)
	{
		_hud.Visible = false;
		GetViewport().GetCamera2D().Zoom = Vector2.One * 3.2f;
		await Wait(1.5f);
		await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
		var img = GetViewport().GetTexture().GetImage();
		var p = _level.LocalPlayer;
		var c = p.GetGlobalTransformWithCanvas() * new Vector2(0, -80);
		int side = 300;
		var r = new Rect2I((int)c.X - side / 2, (int)c.Y - side / 2, side, side);
		img = img.GetRegion(r.Intersection(new Rect2I(Vector2I.Zero, img.GetSize())));
		img.Resize(512, 512, Image.Interpolation.Lanczos);
		img.SavePng(path);
		GD.Print($"ICON saved {path}");
		GetTree().Quit();
	}

	/// <summary>
	/// Plays a scripted run by pressing the real input actions, e.g.
	/// <c>--demo=right:1.2,right+jump:0.4,wait:0.5,fire:0.05</c>. With --shots=dir it saves a
	/// screenshot every --shotevery seconds (default 0.5) and quits when the script ends.
	/// </summary>
	async void RunDemo(string script)
	{
		var names = new Dictionary<string, string>
		{
			["left"] = "move_left", ["right"] = "move_right", ["up"] = "look_up", ["down"] = "look_down",
			["jump"] = "jump", ["pogo"] = "pogo", ["fire"] = "fire",
		};
		bool running = true;
		if (_args.TryGetValue("shots", out var dir))
			DemoShots(dir, () => running);
		foreach (var step in script.Split(','))
		{
			var parts = step.Split(':');
			var acts = parts[0].Split('+').Where(names.ContainsKey).Select(a => names[a]).ToList();
			bool touch = TouchControls.Active;
			for (int i = 0; i < acts.Count; i++)
			{
				if (touch)
					Tap(i, _touch.TouchPointFor(acts[i]), true);
				else
					Input.ActionPress(acts[i]);
			}
			await Wait(parts.Length > 1 ? parts[1].ToFloat() : 0.1f);
			for (int i = 0; i < acts.Count; i++)
			{
				if (touch)
					Tap(i, _touch.TouchPointFor(acts[i]), false);
				else
					Input.ActionRelease(acts[i]);
			}
			await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
		}
		await Wait(1f);
		running = false;
		if (dir != null)
		{
			await Wait(0.2f);
			GetTree().Quit();
		}
	}

	/// <summary>Sends a finger press or release at a canvas position, as the touch screen would.</summary>
	void Tap(int finger, Vector2 canvasPos, bool pressed)
	{
		var pos = GetViewport().GetFinalTransform() * canvasPos;
		Input.ParseInputEvent(new InputEventScreenTouch { Index = finger, Position = pos, Pressed = pressed });
	}

	async void DemoShots(string dir, System.Func<bool> running)
	{
		float every = _args.TryGetValue("shotevery", out var e) ? e.ToFloat() : 0.5f;
		for (int n = 0; running(); n++)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			var p = _level.LocalPlayer;
			GetViewport().GetTexture().GetImage().SavePng($"{dir}/demo_{n:000}.png");
			GD.Print($"DEMO {n:000} t={n * every:0.0} pos=({p.GlobalPosition.X / Kit.T:0.0},{p.GlobalPosition.Y / Kit.T:0.0}) dead={p.Dead} pogo={p.Pogo}");
			await Wait(every);
		}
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
					players.Add($"{p.Name}{(p.IsLocal ? "*" : "")}@{p.GlobalPosition.Snapped(Vector2.One)}");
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
		var g = _level.Enemies.OfType<Glorb>().First();
		g.Stomp(); // stunned glorbs stop hopping, so the shot can't miss
		await Wait(0.8f);
		p.Facing = -1;
		p.GlobalPosition = g.GlobalPosition + new Vector2(220, 0);
		p.Velocity = Vector2.Zero;
		await Wait(0.05f);
		p.Fire();
		await Wait(0.6f);
		if (IsInstanceValid(g) && g.Alive())
			fails.Add("blaster did not knock out a glorb");

		// Two hits scrap a klanker, three take down a sentry.
		var k = _level.Enemies.OfType<Klanker>().First();
		for (int i = 0; i < 2; i++)
			_level.Request("hit", k.Idx);
		var s = _level.Enemies.OfType<Sentry>().First();
		for (int i = 0; i < 3; i++)
			_level.Request("hit", s.Idx);
		await Wait(0.3f);
		if (k.Alive() || s.Alive())
			fails.Add($"klanker alive={k.Alive()} sentry alive={s.Alive()} after their hits");

		// Collect every keycard and ship part.
		foreach (var pk in _level.Pickups.Where(x => x.PickupKind is Pickup.Kind.Key or Pickup.Kind.Part))
		{
			p.GlobalPosition = pk.GlobalPosition + new Vector2(0, 40);
			p.Velocity = Vector2.Zero;
			await Wait(0.25f);
			if (!pk.Taken)
				fails.Add($"could not collect {pk.PickupKind} {pk.KeyColor}{pk.PartIndex}");
		}
		if (GameState.I.Parts != 4 || GameState.I.Keys.Count != 3)
			fails.Add($"team state wrong: parts={GameState.I.Parts} keys={string.Join(",", GameState.I.Keys)}");

		// Doors open with the keycards.
		foreach (var d in _level.Doors)
		{
			p.GlobalPosition = d.GlobalPosition + new Vector2(-60, d.Cells * Kit.T);
			p.Velocity = Vector2.Zero;
			await Wait(0.4f);
			if (!d.Opened)
				fails.Add($"{d.KeyColor} door did not open");
		}

		// Acid costs a life and respawns at the checkpoint.
		int lives = GameState.I.Lives;
		p.Invuln = 0f;
		p.GlobalPosition = new Vector2(64 * Kit.T, 24 * Kit.T);
		p.Velocity = Vector2.Zero;
		await Wait(2.4f);
		if (GameState.I.Lives != lives - 1 || p.Dead)
			fails.Add($"acid death/respawn failed (lives {lives} -> {GameState.I.Lives}, dead={p.Dead})");
		p.Invuln = 9999f;

		// Board the ship to win.
		p.GlobalPosition = _level.Rocket.GlobalPosition;
		p.Velocity = Vector2.Zero;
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
		p.GlobalPosition = key.GlobalPosition + new Vector2(0, 40);
		p.Velocity = Vector2.Zero;
		await Wait(1.5f);
		bool ok = key.Taken && GameState.I.Keys.Contains("red");
		GD.Print($"NETTEST {(ok ? "PASS" : "FAIL")}: red key taken={key.Taken} team keys=[{string.Join(",", GameState.I.Keys)}] peers=[{string.Join(",", Net.I.AllIds())}]");
		if (!_args.ContainsKey("shot"))
			GetTree().Quit(ok ? 0 : 1);
	}
}
