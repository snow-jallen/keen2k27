using System.Collections.Generic;
using Godot;

namespace PogoPatrol;

/// <summary>
/// The level layout: a tile grid for the terrain plus a list of things to spawn.
///
/// Tiles: '#' rock, 'M' metal block, '=' one-way metal ledge, '~' acid, '^' crystal
/// spikes, ' ' open air. Carved cave cells also get rock wall drawn behind them.
///
/// Things: 'P' spawn, 'S' the ship, 'C' checkpoint, 'c'..'g' candy (tiers 0-4),
/// 'a' blaster charge, 'r' 'y' 'n' red/yellow/green keycards, '1'..'4' ship parts,
/// 'R' 'Y' 'N' doors (Range.Y = height), 'o' glorb, 'k' klanker, 's' sentry drone
/// (Range.X = patrol half-width), 'h' 'v' hover platforms (Range = travel in tiles).
/// </summary>
public class LevelMap
{
	public record Thing(char Kind, Vector2I Cell, Vector2I Range);

	public const int W = 220;
	public const int H = 30;

	public readonly char[,] Tiles = new char[W, H];
	public readonly bool[,] Cave = new bool[W, H];
	public readonly List<Thing> Things = new();

	public LevelMap()
	{
		Fill(0, 0, W - 1, H - 1, ' ');
		Landing();
		AcidCanyon();
		Mountain();
		Climb();
		ShipPad();
	}

	public char At(int x, int y) => x < 0 || y < 0 || x >= W || y >= H ? '#' : Tiles[x, y];

	public bool Solid(int x, int y) => At(x, y) is '#' or 'M';

	// --- sections (each is 30 tiles tall; the surface is row 22) -----------------------

	void Landing()
	{
		Rock(0, 22, 47, 29);
		Rock(0, 6, 1, 21);
		Rock(10, 21, 12, 21);
		Rock(20, 14, 27, 21); // mesa
		Rock(31, 10, 33, 21); // spire with the first part on top
		Ledge(14, 20, 4);
		Ledge(16, 17, 4);
		Add('P', 4, 21);
		Add('a', 8, 21);
		Row('c', 21, 25, 13, 2);
		Add('d', 29, 10);
		Add('1', 32, 9);
		Add('g', 32, 3); // super-bounce secret above the spire
		Row('c', 37, 45, 21, 2);
		Add('o', 16, 21);
		Add('o', 42, 21);
	}

	void AcidCanyon()
	{
		Rock(48, 22, 51, 29);
		Rock(52, 27, 89, 29);
		Fill(52, 25, 89, 26, '~');
		Rock(58, 21, 59, 26);
		Rock(70, 20, 71, 26);
		Rock(82, 22, 83, 26);
		Rock(90, 22, 97, 29);
		Add('C', 49, 21);
		Add('h', 53, 22, 2);
		Add('h', 61, 20, 5);
		Add('h', 73, 21, 5);
		Add('h', 85, 22, 2);
		Add('s', 65, 15, 6);
		Row('d', 62, 66, 17, 2);
		Row('e', 75, 77, 17, 2);
		Add('a', 70, 19);
		Add('o', 93, 21);
		// Red keycard on a high shelf at the far side.
		Rock(94, 16, 97, 21);
		Ledge(91, 19, 3);
		Ledge(88, 13, 6);
		Add('r', 90, 12);
		Add('f', 92, 12);
	}

	void Mountain()
	{
		Rock(98, 22, 147, 29);
		Rock(100, 0, 147, 21); // the mountain
		Carve(100, 18, 107, 21);
		Carve(106, 7, 140, 21);
		Carve(141, 18, 147, 21);
		Add('R', 101, 18, 0, 4);
		Add('Y', 145, 18, 0, 4);
		Add('C', 104, 21);
		Fill(124, 21, 127, 21, '^');
		Ledge(110, 19, 4);
		Ledge(116, 16, 4);
		Ledge(112, 13, 3);
		Ledge(106, 10, 5);
		Ledge(122, 13, 5);
		Ledge(129, 12, 3);
		Ledge(134, 10, 6);
		Rock(129, 16, 131, 21);
		Add('2', 107, 9);
		Add('e', 109, 9);
		Add('y', 138, 9);
		Add('a', 130, 15);
		Row('c', 111, 113, 18, 2);
		Row('d', 117, 119, 15, 2);
		Row('e', 123, 125, 12, 2);
		Row('d', 125, 126, 19, 1);
		Add('k', 118, 21);
		Add('o', 135, 21);
	}

	void Climb()
	{
		Rock(148, 22, 187, 29);
		Rock(184, 0, 187, 17);
		Add('N', 185, 18, 0, 4);
		Add('C', 149, 21);
		Add('v', 150, 21, 0, -8);
		Rock(154, 20, 155, 21);
		Ledge(157, 17, 4);
		Ledge(162, 14, 4);
		Ledge(168, 11, 4);
		Ledge(161, 8, 4);
		Add('h', 166, 7, 5);
		Rock(174, 5, 183, 5);
		Add('3', 171, 10);
		Add('d', 169, 10);
		Add('n', 180, 4);
		Add('f', 182, 4);
		Add('s', 166, 4, 5);
		Add('s', 176, 13, 5);
		Add('k', 172, 21);
		Row('c', 160, 169, 21, 3);
		Row('c', 158, 160, 16, 2);
	}

	void ShipPad()
	{
		Rock(188, 22, 219, 29);
		Fill(194, 22, 203, 22, ' ');
		Fill(194, 23, 203, 24, '~');
		Rock(198, 19, 199, 24);
		Rock(219, 0, 219, 21);
		Add('C', 190, 21);
		Add('4', 198, 18);
		Add('d', 195, 20);
		Add('d', 202, 20);
		Add('s', 206, 14, 4);
		Add('k', 210, 21);
		Add('S', 214, 21);
	}

	// --- helpers --------------------------------------------------------------------

	void Fill(int x0, int y0, int x1, int y1, char c)
	{
		for (int x = x0; x <= x1; x++)
			for (int y = y0; y <= y1; y++)
				Tiles[x, y] = c;
	}

	void Rock(int x0, int y0, int x1, int y1) => Fill(x0, y0, x1, y1, '#');

	/// <summary>Hollow out a cave: open space with rock wall behind it.</summary>
	void Carve(int x0, int y0, int x1, int y1)
	{
		Fill(x0, y0, x1, y1, ' ');
		for (int x = x0; x <= x1; x++)
			for (int y = y0; y <= y1; y++)
				Cave[x, y] = true;
	}

	void Ledge(int x, int y, int len) => Fill(x, y, x + len - 1, y, '=');

	void Add(char kind, int x, int y, int rx = 0, int ry = 0) => Things.Add(new Thing(kind, new Vector2I(x, y), new Vector2I(rx, ry)));

	void Row(char kind, int x0, int x1, int y, int step)
	{
		for (int x = x0; x <= x1; x += step)
			Add(kind, x, y);
	}
}
