using System.Collections.Generic;
using Godot;

namespace PogoPatrol;

/// <summary>
/// In-game heads-up display: lives, score, keycards, blaster charge, pogo state,
/// ship parts and centre-screen messages.
/// </summary>
public partial class Hud : CanvasLayer
{
	public Player Player;

	SystemFont _font;
	Label _lives;
	Label _score;
	Label _ammo;
	readonly List<ColorRect> _ammoCells = new();
	readonly Dictionary<string, ColorRect> _keys = new();
	Label _parts;
	Label _partsList;
	TextureRect _pogoIcon;
	Label _pogoLabel;
	Label _online;
	Label _msg;
	float _msgT;
	Label _help;
	float _helpT;

	public override void _Ready()
	{
		Layer = 5;
		_font = new SystemFont { FontNames = new[] { "Bahnschrift", "Segoe UI", "Arial" }, FontWeight = 700 };
		var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
		root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		AddChild(root);

		// Top-left: lives, score, keycards.
		var tl = MakePanel();
		Anchor(tl, false, false);
		root.AddChild(tl);
		var tlv = new VBoxContainer();
		tl.AddChild(tlv);
		_lives = MakeLabel("LIVES x 3", 30);
		_score = MakeLabel("SCORE 0", 30, new Color(1f, 0.95f, 0.6f));
		tlv.AddChild(_lives);
		tlv.AddChild(_score);
		var kh = new HBoxContainer();
		kh.AddThemeConstantOverride("separation", 8);
		kh.AddChild(MakeLabel("KEYCARDS", 20, new Color(0.8f, 0.9f, 1f)));
		foreach (var c in new[] { "red", "yellow", "green" })
		{
			var r = new ColorRect { CustomMinimumSize = new Vector2(34, 22), Color = Pickup.KeyColors[c] };
			kh.AddChild(r);
			_keys[c] = r;
		}
		tlv.AddChild(kh);

		// Top-right: blaster and pogo.
		var tr = MakePanel();
		Anchor(tr, true, false);
		root.AddChild(tr);
		var trv = new VBoxContainer();
		tr.AddChild(trv);
		var gh = new HBoxContainer();
		gh.AddThemeConstantOverride("separation", 10);
		gh.AddChild(Icon("res://assets/ui/raygun.png", new Vector2(84, 52)));
		_ammo = MakeLabel("BLASTER 05", 28);
		gh.AddChild(_ammo);
		trv.AddChild(gh);
		var cells = new HBoxContainer();
		cells.AddThemeConstantOverride("separation", 4);
		for (int i = 0; i < 10; i++)
		{
			var r = new ColorRect { CustomMinimumSize = new Vector2(20, 10) };
			cells.AddChild(r);
			_ammoCells.Add(r);
		}
		trv.AddChild(cells);
		var ph = new HBoxContainer();
		ph.AddThemeConstantOverride("separation", 10);
		_pogoIcon = Icon("res://assets/ui/pogo.png", new Vector2(36, 52));
		ph.AddChild(_pogoIcon);
		_pogoLabel = MakeLabel("POGO  [SHIFT]", 22);
		ph.AddChild(_pogoLabel);
		trv.AddChild(ph);

		// Bottom-right: ship parts.
		var br = MakePanel();
		Anchor(br, true, true);
		root.AddChild(br);
		var brv = new VBoxContainer();
		br.AddChild(brv);
		_parts = MakeLabel("SHIP PARTS 0/4", 28, new Color(0.6f, 1f, 0.7f));
		_partsList = MakeLabel("", 16, new Color(0.85f, 0.9f, 1f));
		brv.AddChild(_parts);
		brv.AddChild(_partsList);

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
		_help = MakeLabel("WASD move · MOUSE / Q E camera · SPACE jump · SHIFT pogo (hold SPACE = super bounce) · CLICK / F fire · ESC menu", 18, new Color(0.9f, 0.9f, 0.9f));
		_help.AnchorTop = 1f;
		_help.AnchorBottom = 1f;
		_help.OffsetLeft = 20;
		_help.OffsetTop = -44;
		root.AddChild(_help);

		GameState.I.Changed += Refresh;
		GameState.I.Message += ShowMessage;
		Refresh();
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
	};

	static PanelContainer MakePanel()
	{
		var p = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
		var sb = new StyleBoxFlat
		{
			BgColor = new Color(0.05f, 0.08f, 0.16f, 0.72f),
			BorderColor = new Color(0.3f, 0.8f, 1f, 0.8f),
			Skew = new Vector2(-0.08f, 0),
		};
		sb.SetBorderWidthAll(2);
		sb.SetCornerRadiusAll(10);
		sb.SetContentMarginAll(14);
		p.AddThemeStyleboxOverride("panel", sb);
		return p;
	}

	static void Anchor(Control c, bool right, bool bottom)
	{
		const float m = 20f;
		c.AnchorLeft = c.AnchorRight = right ? 1f : 0f;
		c.AnchorTop = c.AnchorBottom = bottom ? 1f : 0f;
		c.GrowHorizontal = right ? Control.GrowDirection.Begin : Control.GrowDirection.End;
		c.GrowVertical = bottom ? Control.GrowDirection.Begin : Control.GrowDirection.End;
		c.OffsetLeft = c.OffsetRight = right ? -m : m;
		c.OffsetTop = c.OffsetBottom = bottom ? -m : m;
	}

	public void Refresh()
	{
		if (_lives == null)
			return;
		var gs = GameState.I;
		_lives.Text = $"LIVES x {Mathf.Max(gs.Lives, 0)}";
		_score.Text = $"SCORE {gs.Score:N0}";
		_ammo.Text = $"BLASTER {gs.Ammo:00}";
		for (int i = 0; i < _ammoCells.Count; i++)
			_ammoCells[i].Color = i < gs.Ammo ? new Color(0.3f, 0.9f, 1f) : new Color(0.15f, 0.2f, 0.3f, 0.8f);
		foreach (var (c, r) in _keys)
			r.Modulate = gs.Keys.Contains(c) ? Colors.White : new Color(1, 1, 1, 0.15f);
		_parts.Text = $"SHIP PARTS {gs.Parts}/4";
		var lines = new List<string>();
		for (int i = 0; i < GameState.PartNames.Length; i++)
			lines.Add((gs.PartsFound[i] ? "[x] " : "[ ] ") + GameState.PartNames[i]);
		_partsList.Text = string.Join("\n", lines);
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
		bool pogo = Player != null && IsInstanceValid(Player) && Player.Pogo;
		_pogoIcon.Modulate = pogo ? Colors.White : new Color(1, 1, 1, 0.3f);
		_pogoLabel.Modulate = pogo ? new Color(1f, 0.9f, 0.3f) : new Color(1, 1, 1, 0.5f);
		_pogoLabel.Text = pogo ? "POGO ON" : "POGO  [SHIFT]";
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
