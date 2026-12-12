using System.Collections.Generic;
using Godot;

namespace PogoPatrol;

/// <summary>
/// On-screen controls for phones and tablets. A floating thumb stick on the left
/// half runs left and right (push up to aim up, down to drop through ledges), and
/// JUMP, POGO and FIRE buttons sit under the right thumb, plus a pause button.
/// They press the same input actions as the keyboard. The controls show on mobile,
/// and on any device once the screen is touched; a keyboard or gamepad hides them.
/// </summary>
public partial class TouchControls : Control
{
	/// <summary>True while the player is using the touch screen.</summary>
	public static bool Active { get; private set; }
	public static event System.Action ActiveChanged;

	public event System.Action PausePressed;

	/// <summary>Set by Main: draw and handle the in-game controls.</summary>
	public bool InGame;
	public Player Player;

	record Btn(string Action, string Text, float Radius, Color Color);

	const float StickR = 95f;
	static readonly Btn Jump = new("jump", "JUMP", 86f, new Color(0.35f, 0.85f, 1f));
	static readonly Btn Pogo = new("pogo", "POGO", 64f, new Color(1f, 0.6f, 0.2f));
	static readonly Btn Fire = new("fire", "FIRE", 64f, new Color(1f, 0.35f, 0.3f));
	static readonly Btn[] Buttons = { Jump, Pogo, Fire };
	const float PauseR = 36f;

	static InputEventMouseButton _fireClick;

	readonly Dictionary<int, Btn> _held = new();
	int _stickIdx = -1;
	Vector2 _stickOrigin;
	Vector2 _stickKnob;
	readonly HashSet<string> _stickDirs = new();
	float _t;

	public static void Init(bool start)
	{
		foreach (var e in InputMap.ActionGetEvents("fire"))
			if (e is InputEventMouseButton mb)
				_fireClick = mb;
		SetActive(start);
	}

	static void SetActive(bool on)
	{
		if (on == Active)
			return;
		Active = on;
		// Every tap also arrives as an emulated mouse click, which would fire the blaster.
		if (_fireClick != null)
		{
			if (on)
				InputMap.ActionEraseEvent("fire", _fireClick);
			else
				InputMap.ActionAddEvent("fire", _fireClick);
		}
		ActiveChanged?.Invoke();
	}

	public override void _Ready()
	{
		MouseFilter = MouseFilterEnum.Ignore;
		ProcessMode = ProcessModeEnum.Always;
		SetAnchorsPreset(LayoutPreset.FullRect);
	}

	// --- layout -----------------------------------------------------------------------

	/// <summary>Screen insets (notches, rounded corners) in canvas units.</summary>
	Rect2 Safe()
	{
		var view = GetViewportRect().Size;
		var win = DisplayServer.WindowGetSize();
		var safe = DisplayServer.GetDisplaySafeArea();
		if (win.X <= 0 || win.Y <= 0 || safe.Size.X <= 0 || !OS.HasFeature("mobile"))
			return new Rect2(Vector2.Zero, view);
		var k = view / (Vector2)win;
		var pos = (Vector2)safe.Position * k;
		var end = (Vector2)safe.End * k;
		return new Rect2(pos, end - pos).Intersection(new Rect2(Vector2.Zero, view));
	}

	Vector2 Corner()
	{
		var s = Safe();
		return s.End - new Vector2(28, 22);
	}

	Vector2 PosOf(Btn b)
	{
		var c = Corner();
		if (b == Jump)
			return c + new Vector2(-Jump.Radius - 20f, -Jump.Radius - 20f);
		if (b == Fire)
			return c + new Vector2(-Jump.Radius * 2f - 120f, -Fire.Radius - 10f);
		return c + new Vector2(-Pogo.Radius - 26f, -Jump.Radius * 2f - Pogo.Radius - 60f);
	}

	Vector2 StickHome()
	{
		var s = Safe();
		return new Vector2(s.Position.X + 220f, s.End.Y - 200f);
	}

	public Vector2 PausePos()
	{
		var s = Safe();
		return new Vector2(s.End.X - 470f, s.Position.Y + 58f);
	}

	/// <summary>Where a finger would press for an action (used by the scripted demo).</summary>
	public Vector2 TouchPointFor(string action)
	{
		foreach (var b in Buttons)
			if (b.Action == action)
				return PosOf(b);
		var dir = action switch
		{
			"move_left" => Vector2.Left,
			"move_right" => Vector2.Right,
			"look_up" => Vector2.Up,
			_ => Vector2.Down,
		};
		return StickHome() + dir * StickR * 0.8f;
	}

	// --- input -----------------------------------------------------------------------

	public override void _Input(InputEvent e)
	{
		switch (e)
		{
			case InputEventScreenTouch or InputEventScreenDrag:
				SetActive(true);
				break;
			case InputEventKey { Pressed: true }:
				// Typing an address on the on-screen keyboard isn't a switch to the keyboard.
				if (GetViewport().GuiGetFocusOwner() is not LineEdit)
					SetActive(false);
				return;
			case InputEventJoypadButton { Pressed: true }:
				SetActive(false);
				return;
			default:
				return;
		}
		if (!InGame)
		{
			ReleaseAll();
			return;
		}
		if (e is InputEventScreenTouch t)
		{
			if (t.Pressed)
				Press(t.Index, t.Position);
			else
				Lift(t.Index);
		}
		else if (e is InputEventScreenDrag d)
		{
			Drag(d.Index, d.Position);
		}
	}

	void Press(int idx, Vector2 pos)
	{
		if (pos.DistanceTo(PausePos()) < PauseR * 1.4f)
		{
			ReleaseAll();
			PausePressed?.Invoke();
			GetViewport().SetInputAsHandled();
			return;
		}
		var b = ButtonAt(pos, 1.3f);
		if (b != null)
		{
			Hold(idx, b);
			return;
		}
		var view = GetViewportRect().Size;
		if (pos.X < view.X * 0.45f && _stickIdx < 0)
		{
			_stickIdx = idx;
			var home = StickHome();
			// The stick appears under the thumb, kept fully on screen.
			_stickOrigin = new Vector2(Mathf.Clamp(pos.X, StickR + 20f, view.X * 0.45f), Mathf.Clamp(pos.Y, StickR + 160f, view.Y - StickR - 10f));
			if (pos.DistanceTo(home) < StickR * 1.6f)
				_stickOrigin = home;
			_stickKnob = pos - _stickOrigin;
			UpdateStick();
		}
	}

	void Drag(int idx, Vector2 pos)
	{
		if (idx == _stickIdx)
		{
			var off = pos - _stickOrigin;
			// Drag the base along when the thumb goes past the rim, so reversing is quick.
			if (off.Length() > StickR)
			{
				_stickOrigin = pos - off.LimitLength(StickR);
				off = off.LimitLength(StickR);
			}
			_stickKnob = off;
			UpdateStick();
			return;
		}
		if (!_held.TryGetValue(idx, out var cur))
			return;
		// Sliding a thumb from one button onto another switches to it.
		var b = ButtonAt(pos, 1f);
		if (b != null && b != cur)
		{
			Lift(idx);
			Hold(idx, b);
		}
	}

	void Lift(int idx)
	{
		if (idx == _stickIdx)
		{
			_stickIdx = -1;
			_stickKnob = Vector2.Zero;
			UpdateStick();
			return;
		}
		if (_held.Remove(idx, out var b) && !_held.ContainsValue(b))
			Input.ActionRelease(b.Action);
	}

	void Hold(int idx, Btn b)
	{
		_held[idx] = b;
		Input.ActionPress(b.Action);
	}

	Btn ButtonAt(Vector2 pos, float slack)
	{
		Btn best = null;
		float bestD = float.MaxValue;
		foreach (var b in Buttons)
		{
			float d = pos.DistanceTo(PosOf(b));
			if (d < b.Radius * slack && d < bestD)
			{
				best = b;
				bestD = d;
			}
		}
		return best;
	}

	void UpdateStick()
	{
		var want = new HashSet<string>();
		var k = _stickKnob / StickR;
		if (_stickIdx >= 0)
		{
			if (k.X > 0.3f)
				want.Add("move_right");
			else if (k.X < -0.3f)
				want.Add("move_left");
			if (k.Y < -0.55f)
				want.Add("look_up");
			else if (k.Y > 0.55f)
				want.Add("look_down");
		}
		foreach (var a in _stickDirs)
			if (!want.Contains(a))
				Input.ActionRelease(a);
		foreach (var a in want)
			if (!_stickDirs.Contains(a))
				Input.ActionPress(a);
		_stickDirs.Clear();
		_stickDirs.UnionWith(want);
	}

	public void ReleaseAll()
	{
		foreach (var b in _held.Values)
			Input.ActionRelease(b.Action);
		_held.Clear();
		_stickIdx = -1;
		_stickKnob = Vector2.Zero;
		UpdateStick();
	}

	public override void _Notification(int what)
	{
		if (what == NotificationApplicationFocusOut || what == NotificationApplicationPaused)
			ReleaseAll();
	}

	// --- drawing -----------------------------------------------------------------------

	public override void _Process(double delta)
	{
		_t += (float)delta;
		if (!InGame && (_held.Count > 0 || _stickIdx >= 0))
			ReleaseAll();
		Visible = Active && InGame;
		if (Visible)
			QueueRedraw();
	}

	public override void _Draw()
	{
		var bg = new Color(0.04f, 0.09f, 0.18f, 0.42f);

		// Thumb stick: a ring with direction marks and a knob.
		var origin = _stickIdx >= 0 ? _stickOrigin : StickHome();
		float a = _stickIdx >= 0 ? 0.9f : 0.5f;
		DrawCircle(origin, StickR + 8f, bg);
		DrawArc(origin, StickR + 8f, 0f, Mathf.Tau, 64, new Color(Hud.Frame, 0.6f * a), 4f, true);
		foreach (var (dir, act) in new[] { (Vector2.Left, "move_left"), (Vector2.Right, "move_right"), (Vector2.Up, "look_up"), (Vector2.Down, "look_down") })
		{
			bool on = _stickDirs.Contains(act);
			var tip = origin + dir * (StickR - 6f);
			var side = dir.Orthogonal() * 13f;
			var back = tip - dir * 18f;
			DrawColoredPolygon(new[] { tip, back + side, back - side }, on ? new Color(1f, 0.85f, 0.3f) : new Color(1, 1, 1, 0.45f * a));
		}
		var knob = origin + _stickKnob;
		DrawCircle(knob, 46f, new Color(0.6f, 0.85f, 1f, 0.28f * a + 0.1f));
		DrawArc(knob, 46f, 0f, Mathf.Tau, 48, new Color(1, 1, 1, 0.55f * a), 3f, true);

		// Action buttons.
		foreach (var b in Buttons)
		{
			bool down = _held.ContainsValue(b);
			bool lit = down || (b == Pogo && Player != null && IsInstanceValid(Player) && Player.Pogo);
			var c = PosOf(b);
			float r = b.Radius * (down ? 0.93f : 1f);
			DrawCircle(c, r, down ? new Color(b.Color, 0.55f) : bg);
			DrawArc(c, r, 0f, Mathf.Tau, 56, new Color(b.Color, lit ? 1f : 0.7f), lit ? 6f : 4f, true);
			if (b == Pogo && lit && !down)
				DrawArc(c, r + 9f, 0f, Mathf.Tau, 56, new Color(b.Color, 0.35f + 0.25f * Mathf.Sin(_t * 6f)), 4f, true);
			DrawIcon(b, c, r);
			int size = b == Jump ? 26 : 22;
			DrawString(Kit.Font, c + new Vector2(-r, r * 0.62f), b.Text, HorizontalAlignment.Center, r * 2f, size, new Color(1, 1, 1, 0.9f));
		}

		// Pause.
		var pp = PausePos();
		DrawCircle(pp, PauseR, bg);
		DrawArc(pp, PauseR, 0f, Mathf.Tau, 40, new Color(Hud.Frame, 0.8f), 3f, true);
		DrawRect(new Rect2(pp + new Vector2(-12, -14), new Vector2(8, 28)), new Color(1, 1, 1, 0.85f));
		DrawRect(new Rect2(pp + new Vector2(4, -14), new Vector2(8, 28)), new Color(1, 1, 1, 0.85f));
	}

	void DrawIcon(Btn b, Vector2 c, float r)
	{
		var white = new Color(1, 1, 1, 0.9f);
		if (b == Jump)
		{
			// Double chevron.
			for (int i = 0; i < 2; i++)
			{
				float y = -r * 0.32f + i * 22f;
				DrawPolyline(new[] { c + new Vector2(-26, y + 14), c + new Vector2(0, y - 10), c + new Vector2(26, y + 14) }, white, 9f, true);
			}
			return;
		}
		var tex = Kit.Tex(b == Pogo ? "res://assets/ui/pogo.png" : "res://assets/ui/raygun.png");
		var box = b == Pogo ? new Vector2(34, 50) : new Vector2(78, 46);
		var ts = (Vector2)tex.GetSize();
		float s = Mathf.Min(box.X / ts.X, box.Y / ts.Y);
		var size = ts * s;
		DrawTextureRect(tex, new Rect2(c + new Vector2(0, -r * 0.14f) - size / 2f, size), false);
	}
}
