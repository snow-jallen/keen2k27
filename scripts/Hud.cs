using System.Collections.Generic;
using Godot;

namespace PogoPatrol;

/// <summary>
/// In-game heads-up display, laid out like the gameplay concept: lives and score
/// tabs with keycards top-left, blaster charge and pogo boost top-right, the
/// ship-part objective and a radar bottom-right, and centre-screen messages.
/// </summary>
public partial class Hud : CanvasLayer
{
	public Player Player;

	public const string Help = "A D / ARROWS move · SPACE jump · SHIFT pogo (hold SPACE for a super bounce) · CTRL / F fire (hold W / UP to aim up) · S+SPACE drop through · ESC menu";
	public const string TouchHelp = "Left thumb: run (push up to aim up, down + JUMP to drop through) · POGO toggles the pogo stick · hold JUMP on the pogo for a super bounce";

	public static string Controls => TouchControls.Active ? TouchHelp : Help;
	public static readonly Color Frame = new(0.35f, 0.8f, 1f, 0.9f);
	static readonly Color PanelBg = new(0.04f, 0.09f, 0.18f, 0.78f);
	static readonly Color Cyan = new(0.45f, 0.9f, 1f);

	SystemFont _font;
	Label _lives;
	Label _score;
	ColorRect _badge;
	Label _badgeLabel;
	readonly Dictionary<string, Label> _keys = new();
	Label _ammo;
	readonly List<ColorRect> _ammoCells = new();
	Label _pogoLabel;
	ColorRect _pogoFill;
	TextureRect _pogoIcon;
	Label _parts;
	Label _partsList;
	Label _online;
	Label _msg;
	float _msgT;
	Label _help;
	float _helpT;
	Radar _radar;
	VBoxContainer _obj;
	float _boost;

	public override void _Ready()
	{
		Layer = 5;
		_font = Kit.Font;
		var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
		root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		AddChild(root);

		// Top-left: player badge, lives and score tabs, keycards.
		var tl = new VBoxContainer { Position = new Vector2(22, 18) };
		tl.AddThemeConstantOverride("separation", 6);
		root.AddChild(tl);
		var top = new HBoxContainer();
		top.AddThemeConstantOverride("separation", 8);
		tl.AddChild(top);
		var badge = MakePanel(new Vector2(104, 104), 0f);
		_badge = new ColorRect { CustomMinimumSize = new Vector2(76, 76), MouseFilter = Control.MouseFilterEnum.Ignore };
		badge.AddChild(_badge);
		_badgeLabel = MakeLabel("P1", 40);
		_badgeLabel.HorizontalAlignment = HorizontalAlignment.Center;
		_badgeLabel.VerticalAlignment = VerticalAlignment.Center;
		_badge.AddChild(_badgeLabel);
		_badgeLabel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		top.AddChild(badge);
		var tabs = new VBoxContainer();
		tabs.AddThemeConstantOverride("separation", 6);
		top.AddChild(tabs);
		var livesTab = MakePanel(new Vector2(200, 0));
		_lives = MakeLabel("LIVES x 3", 30);
		livesTab.AddChild(_lives);
		tabs.AddChild(livesTab);
		var scoreTab = MakePanel(new Vector2(290, 0));
		_score = MakeLabel("SCORE: 0", 30);
		scoreTab.AddChild(_score);
		var scoreRow = new HBoxContainer();
		scoreRow.AddChild(new Control { CustomMinimumSize = new Vector2(26, 0) });
		scoreRow.AddChild(scoreTab);
		tabs.AddChild(scoreRow);
		tl.AddChild(MakeLabel("KEYCARDS:", 26));
		var kh = new HBoxContainer();
		kh.AddThemeConstantOverride("separation", 0);
		string[] colors = { "red", "yellow", "green" };
		for (int i = 0; i < colors.Length; i++)
		{
			var l = MakeLabel(colors[i].ToUpper() + (i < colors.Length - 1 ? ", " : ""), 24, Pickup.KeyColors[colors[i]].Lightened(0.15f));
			kh.AddChild(l);
			_keys[colors[i]] = l;
		}
		tl.AddChild(kh);

		// Top-right: blaster charge and pogo boost.
		var tr = new VBoxContainer();
		tr.AddThemeConstantOverride("separation", 6);
		tr.SetAnchorsPreset(Control.LayoutPreset.TopRight);
		tr.GrowHorizontal = Control.GrowDirection.Begin;
		tr.OffsetRight = -24;
		tr.OffsetTop = 18;
		root.AddChild(tr);
		var gh = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
		gh.AddThemeConstantOverride("separation", 10);
		gh.AddChild(Icon("res://assets/ui/raygun.png", new Vector2(84, 48)));
		_ammo = MakeLabel("BLASTER: 05/10", 32);
		gh.AddChild(_ammo);
		tr.AddChild(gh);
		var cellsPanel = MakePanel(new Vector2(330, 0));
		var cells = new HBoxContainer();
		cells.AddThemeConstantOverride("separation", 4);
		for (int i = 0; i < 10; i++)
		{
			var r = new ColorRect { CustomMinimumSize = new Vector2(26, 16), MouseFilter = Control.MouseFilterEnum.Ignore };
			cells.AddChild(r);
			_ammoCells.Add(r);
		}
		cellsPanel.AddChild(cells);
		tr.AddChild(cellsPanel);
		tr.AddChild(new Control { CustomMinimumSize = new Vector2(0, 8) });
		var ph = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
		ph.AddThemeConstantOverride("separation", 10);
		_pogoIcon = Icon("res://assets/ui/pogo.png", new Vector2(30, 44));
		ph.AddChild(_pogoIcon);
		_pogoLabel = MakeLabel("POGO BOOST", 30);
		ph.AddChild(_pogoLabel);
		tr.AddChild(ph);
		var boostPanel = MakePanel(new Vector2(330, 0));
		var boostTrack = new ColorRect { CustomMinimumSize = new Vector2(298, 14), Color = new Color(0.1f, 0.14f, 0.22f), MouseFilter = Control.MouseFilterEnum.Ignore };
		_pogoFill = new ColorRect { Color = new Color(1f, 0.55f, 0.15f), MouseFilter = Control.MouseFilterEnum.Ignore };
		_pogoFill.SetAnchorsPreset(Control.LayoutPreset.LeftWide);
		boostTrack.AddChild(_pogoFill);
		boostPanel.AddChild(boostTrack);
		tr.AddChild(boostPanel);

		// Bottom-right: radar with the objective bar beside it.
		// (With touch controls the thumbs need the bottom corners, so Layout() moves these.)
		_radar = new Radar { HudRef = this };
		root.AddChild(_radar);
		_obj = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
		_obj.AddThemeConstantOverride("separation", 4);
		root.AddChild(_obj);
		_partsList = MakeLabel("", 17, new Color(0.85f, 0.9f, 1f));
		_obj.AddChild(_partsList);
		var objPanel = MakePanel(new Vector2(0, 0));
		_parts = MakeLabel("RECOVER SHIP PARTS: 0/4", 26);
		objPanel.AddChild(_parts);
		_obj.AddChild(objPanel);

		// Top-centre: online status.
		_online = MakeLabel("", 20, new Color(0.6f, 0.9f, 1f));
		_online.HorizontalAlignment = HorizontalAlignment.Center;
		_online.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
		_online.OffsetTop = 20;
		_online.GrowHorizontal = Control.GrowDirection.Both;
		root.AddChild(_online);

		// Centre message.
		_msg = MakeLabel("", 34);
		_msg.HorizontalAlignment = HorizontalAlignment.Center;
		_msg.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_msg.AnchorLeft = 0.15f;
		_msg.AnchorRight = 0.85f;
		_msg.AnchorTop = 0.24f;
		_msg.AnchorBottom = 0.24f;
		root.AddChild(_msg);

		// Bottom-left: controls help.
		_help = MakeLabel(Help, 18, new Color(0.9f, 0.9f, 0.9f));
		_help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		root.AddChild(_help);

		GameState.I.Changed += Refresh;
		GameState.I.Message += ShowMessage;
		TouchControls.ActiveChanged += Layout;
		Layout();
		Refresh();
	}

	public override void _ExitTree()
	{
		GameState.I.Changed -= Refresh;
		GameState.I.Message -= ShowMessage;
		TouchControls.ActiveChanged -= Layout;
	}

	/// <summary>
	/// Keyboard: radar and objective bottom-right, help bottom-left. Touch: radar under the
	/// top-right panels, objective bottom-centre and help between the thumbs.
	/// </summary>
	void Layout()
	{
		bool touch = TouchControls.Active;
		float rs = touch ? 180f : 230f;
		_radar.SetAnchorsPreset(Control.LayoutPreset.TopRight);
		_radar.AnchorTop = _radar.AnchorBottom = touch ? 0f : 1f;
		_radar.OffsetRight = -24;
		_radar.OffsetLeft = -24 - rs;
		_radar.OffsetTop = touch ? 236 : -24 - rs;
		_radar.OffsetBottom = _radar.OffsetTop + rs;

		_obj.SetAnchorsPreset(touch ? Control.LayoutPreset.CenterBottom : Control.LayoutPreset.BottomRight);
		_obj.GrowHorizontal = touch ? Control.GrowDirection.Both : Control.GrowDirection.Begin;
		_obj.GrowVertical = Control.GrowDirection.Begin;
		_obj.OffsetLeft = 0;
		_obj.OffsetTop = 0;
		_obj.OffsetRight = touch ? 0 : -262;
		_obj.OffsetBottom = touch ? -18 : -34;
		_obj.Alignment = BoxContainer.AlignmentMode.End;
		_partsList.HorizontalAlignment = touch ? HorizontalAlignment.Center : HorizontalAlignment.Right;

		_help.Text = Controls;
		_help.HorizontalAlignment = touch ? HorizontalAlignment.Center : HorizontalAlignment.Left;
		_help.AnchorLeft = touch ? 0.28f : 0f;
		_help.AnchorRight = touch ? 0.72f : 0f;
		_help.AnchorTop = _help.AnchorBottom = touch ? 0.6f : 1f;
		_help.OffsetLeft = touch ? 0 : 20;
		_help.OffsetRight = touch ? 0 : 760;
		_help.OffsetTop = touch ? 0 : -70;
		_help.OffsetBottom = touch ? 0 : -10;
	}

	public void StartRound()
	{
		_helpT = 16f;
		_msgT = 0f;
		Refresh();
	}

	public Label MakeLabel(string text, int size, Color? c = null)
	{
		return new Label
		{
			Text = text,
			MouseFilter = Control.MouseFilterEnum.Ignore,
			LabelSettings = new LabelSettings
			{
				Font = _font,
				FontSize = size,
				FontColor = c ?? Colors.White,
				OutlineSize = 7,
				OutlineColor = new Color(0, 0, 0, 0.85f),
				ShadowSize = 3,
				ShadowColor = new Color(0, 0, 0, 0.45f),
				ShadowOffset = new Vector2(2, 2),
			},
		};
	}

	static TextureRect Icon(string path, Vector2 size) => new()
	{
		Texture = GD.Load<Texture2D>(path),
		ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
		StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
		CustomMinimumSize = size,
		MouseFilter = Control.MouseFilterEnum.Ignore,
	};

	/// <summary>Slanted dark-blue tab with a cyan edge, as in the concept HUD.</summary>
	public static PanelContainer MakePanel(Vector2 minSize, float skew = -0.25f)
	{
		var p = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = minSize };
		var sb = new StyleBoxFlat
		{
			BgColor = PanelBg,
			BorderColor = Frame,
			Skew = new Vector2(skew, 0),
			ShadowColor = new Color(0, 0, 0, 0.35f),
			ShadowSize = 6,
		};
		sb.SetBorderWidthAll(3);
		sb.SetCornerRadiusAll(4);
		sb.ContentMarginLeft = 18;
		sb.ContentMarginRight = 18;
		sb.ContentMarginTop = 6;
		sb.ContentMarginBottom = 6;
		p.AddThemeStyleboxOverride("panel", sb);
		return p;
	}

	public void Refresh()
	{
		if (_lives == null)
			return;
		var gs = GameState.I;
		_lives.Text = $"LIVES x {Mathf.Max(gs.Lives, 0)}";
		_score.Text = $"SCORE: {gs.Score:N0}";
		_ammo.Text = $"BLASTER: {gs.Ammo:00}/10";
		for (int i = 0; i < _ammoCells.Count; i++)
			_ammoCells[i].Color = i < gs.Ammo ? Cyan.Lerp(new Color(0.2f, 0.6f, 1f), i / 10f) : new Color(0.12f, 0.17f, 0.26f, 0.9f);
		foreach (var (c, l) in _keys)
			l.Modulate = gs.Keys.Contains(c) ? Colors.White : new Color(1, 1, 1, 0.4f);
		_parts.Text = $"RECOVER SHIP PARTS: {gs.Parts}/4";
		var lines = new List<string>();
		for (int i = 0; i < GameState.PartNames.Length; i++)
			if (!gs.PartsFound[i])
				lines.Add(GameState.PartNames[i]);
		_partsList.Text = lines.Count > 0 ? "missing: " + string.Join(" · ", lines) : "all parts found - get to the ship!";
	}

	public void ShowMessage(string text)
	{
		_msg.Text = text;
		_msgT = 4f;
	}

	public override void _Process(double deltaD)
	{
		float delta = (float)deltaD;
		_msgT -= delta;
		_msg.Modulate = new Color(1, 1, 1, Mathf.Clamp(_msgT, 0f, 1f));
		_helpT -= delta;
		_help.Modulate = new Color(1, 1, 1, Mathf.Clamp(_helpT / 2f, 0f, 1f));
		bool havePlayer = Player != null && IsInstanceValid(Player);
		bool pogo = havePlayer && Player.Pogo;
		if (havePlayer)
		{
			var suit = Player.SuitColors[Player.ColorIndex % Player.SuitColors.Length];
			_badge.Color = suit.Darkened(0.15f);
			_badgeLabel.Text = $"P{Player.ColorIndex + 1}";
		}
		// The boost bar shows pogo mode, and fills right up while SPACE is held for a super bounce.
		float target = !pogo ? 0f : Input.IsActionPressed("jump") ? 1f : 0.35f;
		_boost = Mathf.MoveToward(_boost, target, delta * 2.5f);
		_pogoFill.AnchorRight = _boost;
		_pogoFill.Color = _boost > 0.9f ? new Color(1f, 0.85f, 0.3f) : new Color(1f, 0.55f, 0.15f);
		_pogoIcon.Modulate = pogo ? Colors.White : new Color(1, 1, 1, 0.35f);
		_pogoLabel.Text = pogo ? (_boost > 0.9f ? "SUPER BOUNCE!" : "POGO BOOST") : (TouchControls.Active ? "POGO" : "POGO  [SHIFT]");
		_pogoLabel.Modulate = pogo ? Colors.White : new Color(1, 1, 1, 0.6f);
		if (Net.I.IsOnline())
		{
			int n = Net.I.AllIds().Count;
			_online.Text = $"LAN {(Net.I.IsHost() ? "HOST" : "CLIENT")} · {n} player{(n == 1 ? "" : "s")} · you are P{Net.I.PlayerIndex(Net.I.MyId()) + 1}";
		}
		else
		{
			_online.Text = "";
		}
	}

}

/// <summary>Round radar like the concept HUD: enemies, keycards, doors, ship parts and teammates (up is up).</summary>
public partial class Radar : Control
{
	public Hud HudRef;
	const float Range = 1800f;
	float _sweep;

	public Radar() => MouseFilter = MouseFilterEnum.Ignore;

	public override void _Process(double delta)
	{
		_sweep = Mathf.PosMod(_sweep + (float)delta * 1.8f, Mathf.Tau);
		QueueRedraw();
	}

	public override void _Draw()
	{
		var c = Size * 0.5f;
		float R = Mathf.Min(Size.X, Size.Y) * 0.5f - 4f;
		DrawCircle(c, R + 3f, new Color(0, 0, 0, 0.35f));
		DrawCircle(c, R, new Color(0.03f, 0.1f, 0.18f, 0.82f));
		for (int i = 1; i <= 3; i++)
			DrawArc(c, R * i / 3f, 0, Mathf.Tau, 48, new Color(0.3f, 0.75f, 1f, 0.35f), 1.5f, true);
		DrawLine(c - new Vector2(R, 0), c + new Vector2(R, 0), new Color(0.3f, 0.75f, 1f, 0.25f), 1.5f);
		DrawLine(c - new Vector2(0, R), c + new Vector2(0, R), new Color(0.3f, 0.75f, 1f, 0.25f), 1.5f);
		for (int i = 0; i < 14; i++)
		{
			float a = _sweep - i * 0.05f;
			DrawLine(c, c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * R, new Color(0.35f, 0.9f, 1f, 0.22f * (1f - i / 14f)), 3f, true);
		}
		DrawArc(c, R, 0, Mathf.Tau, 64, Hud.Frame, 3f, true);

		var player = HudRef.Player;
		if (player != null && IsInstanceValid(player) && player.Level != null)
		{
			var origin = player.GlobalPosition + new Vector2(0, -50);
			Vector2? Map(Vector2 p)
			{
				var v = (p - origin) / Range * R;
				return v.Length() > R - 6f ? null : c + v;
			}
			var level = player.Level;
			foreach (var p in level.Pickups)
			{
				if (p.Taken || p.PickupKind is not (Pickup.Kind.Key or Pickup.Kind.Part))
					continue;
				if (Map(p.GlobalPosition) is Vector2 q)
				{
					var col = p.PickupKind == Pickup.Kind.Key ? Pickup.KeyColors[p.KeyColor] : new Color(1f, 0.35f, 0.95f);
					DrawCircle(q, 6f, new Color(0, 0, 0, 0.6f));
					DrawCircle(q, 4.5f, col);
				}
			}
			foreach (var e in level.Enemies)
			{
				if (!IsInstanceValid(e) || !((IEnemy)e).Alive())
					continue;
				if (Map(e.GlobalPosition) is Vector2 q)
					DrawCircle(q, 4f, new Color(1f, 0.3f, 0.25f));
			}
			foreach (var d in level.Doors)
			{
				if (!d.Opened && Map(d.GlobalPosition + new Vector2(0, d.Cells * Kit.T / 2f)) is Vector2 q)
					DrawRect(new Rect2(q - new Vector2(2, 7), new Vector2(4, 14)), Pickup.KeyColors[d.KeyColor]);
			}
			if (Map(level.Rocket.GlobalPosition + new Vector2(0, -150)) is Vector2 rq)
				DrawRect(new Rect2(rq - new Vector2(5, 5), new Vector2(10, 10)), new Color(1f, 0.85f, 0.3f));
			foreach (var n in GetTree().GetNodesInGroup("player"))
			{
				if (n is Player other && other != player && Map(other.GlobalPosition + new Vector2(0, -50)) is Vector2 q)
					DrawCircle(q, 5f, Player.SuitColors[other.ColorIndex % Player.SuitColors.Length]);
			}
		}
		// You are the arrow in the middle, pointing the way you face.
		float f = player != null && IsInstanceValid(player) ? player.Facing : 1f;
		DrawColoredPolygon(new[] { c + new Vector2(11 * f, 0), c + new Vector2(-8 * f, 8), c + new Vector2(-3 * f, 0), c + new Vector2(-8 * f, -8) }, Colors.White);
	}
}
