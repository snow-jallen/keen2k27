using System.Collections.Generic;
using System.Linq;
using Godot;

namespace PogoPatrol;

/// <summary>
/// Run state (autoload). Score, lives, keycards and ship parts are team-wide and
/// owned by the host (mirrored to clients); ammo and checkpoint are per-player.
/// </summary>
public partial class GameState : Node
{
	public static GameState I { get; private set; }

	[Signal] public delegate void ChangedEventHandler();
	[Signal] public delegate void MessageEventHandler(string text);

	public static readonly string[] PartNames = { "Power Cell", "Nav Chip", "Thruster Coil", "Fuel Canister" };
	public const int ExtraLifeEvery = 20000;
	public const int StartLives = 3;
	public const int StartAmmo = 5;

	public int Score;
	public int Lives = StartLives;
	public int Ammo = StartAmmo;
	public HashSet<string> Keys = new();
	public bool[] PartsFound = new bool[4];
	public Vector2 Checkpoint;

	int _nextLife = ExtraLifeEvery;

	public int Parts => PartsFound.Count(p => p);

	public override void _EnterTree() => I = this;

	public void Reset(Vector2 spawn)
	{
		Score = 0;
		Lives = StartLives;
		Ammo = StartAmmo;
		Keys = new HashSet<string>();
		PartsFound = new bool[4];
		Checkpoint = spawn;
		_nextLife = ExtraLifeEvery;
		EmitSignal(SignalName.Changed);
	}

	public void AddScore(int points)
	{
		Score += points;
		while (Score >= _nextLife)
		{
			_nextLife += ExtraLifeEvery;
			Lives++;
			Sfx.I.Play("life");
			Say("EXTRA LIFE!");
		}
		EmitSignal(SignalName.Changed);
	}

	public void AddAmmo(int n)
	{
		Ammo = Mathf.Min(Ammo + n, 99);
		EmitSignal(SignalName.Changed);
	}

	public bool UseAmmo()
	{
		if (Ammo <= 0)
			return false;
		Ammo--;
		EmitSignal(SignalName.Changed);
		return true;
	}

	public void AddKey(string color)
	{
		Keys.Add(color);
		EmitSignal(SignalName.Changed);
	}

	public void AddPart(int i)
	{
		PartsFound[i] = true;
		EmitSignal(SignalName.Changed);
	}

	public void LoseLife()
	{
		Lives--;
		EmitSignal(SignalName.Changed);
	}

	public List<string> MissingParts() =>
		PartNames.Where((_, i) => !PartsFound[i]).ToList();

	public void Say(string text) => EmitSignal(SignalName.Message, text);

	/// <summary>Team state as sent from host to clients.</summary>
	public Godot.Collections.Array ToArray()
	{
		var keys = new Godot.Collections.Array();
		foreach (var k in Keys)
			keys.Add(k);
		var parts = new Godot.Collections.Array();
		foreach (var p in PartsFound)
			parts.Add(p);
		return new Godot.Collections.Array { Score, Lives, keys, parts };
	}

	public void ApplyArray(Godot.Collections.Array a)
	{
		Score = a[0].AsInt32();
		Lives = a[1].AsInt32();
		Keys = new HashSet<string>();
		foreach (var k in a[2].AsGodotArray())
			Keys.Add(k.AsString());
		var parts = a[3].AsGodotArray();
		for (int i = 0; i < PartsFound.Length && i < parts.Count; i++)
			PartsFound[i] = parts[i].AsBool();
		EmitSignal(SignalName.Changed);
	}
}
