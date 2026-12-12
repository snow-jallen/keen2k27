using Godot;

namespace PogoPatrol;

/// <summary>
/// Shared contract for enemies. The host runs their AI and streams NetState();
/// clients mirror it with ApplyNetState().
/// </summary>
public interface IEnemy
{
	int Idx { get; }
	Level Level { get; }
	bool Alive();

	/// <summary>World-space box used for touching players and blaster bolts.</summary>
	Rect2 Hitbox();

	/// <summary>Host only: hit by a blaster bolt.</summary>
	void ApplyHit();

	Godot.Collections.Array NetState();

	/// <summary>Nil means the host has already removed this enemy.</summary>
	void ApplyNetState(Variant s);
}
