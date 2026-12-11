using Godot;

namespace PogoPatrol;

/// <summary>
/// Tech platform that eases back and forth between two points. Motion is driven
/// by the level's shared network clock so every peer sees it in the same place.
/// </summary>
public partial class MovingPlatform : AnimatableBody3D
{
	public Level Level;
	public Vector3 PointA;
	public Vector3 PointB;
	public float Period = 6f;
	public Vector3 Size = new(3.5f, 0.5f, 3.5f);

	public override void _Ready()
	{
		SyncToPhysics = true;
		CollisionLayer = 1;
		CollisionMask = 0;
		AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = Size } });
		var metal = Kit.Col(new Color(0.33f, 0.35f, 0.4f), 0.45f, 0.8f);
		var trim = Kit.Col(new Color(0.95f, 0.7f, 0.1f), 0.4f, 0.5f);
		Kit.Mi(this, Kit.Box(Size), metal);
		// Deck plate straightened out of the platform in the gameplay concept.
		var deck = Kit.Mi(this, new PlaneMesh { Size = new Vector2(Size.X, Size.Z) }, Kit.Tex("res://assets/textures/deck.png", 0.45f, 0.55f), new Vector3(0, Size.Y * 0.5f + 0.01f, 0));
		deck.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		foreach (float sx in new[] { -1f, 1f })
			foreach (float sz in new[] { -1f, 1f })
				Kit.Mi(this, Kit.Box(new Vector3(0.5f, Size.Y + 0.04f, 0.5f)), trim, new Vector3(sx * (Size.X * 0.5f - 0.25f), 0, sz * (Size.Z * 0.5f - 0.25f)));
		foreach (float sz in new[] { -1f, 1f })
			Kit.Mi(this, Kit.Box(new Vector3(Size.X * 0.6f, 0.08f, 0.1f)), Kit.Glow(new Color(0.3f, 1f, 0.4f), 3f), new Vector3(0, -0.1f, sz * (Size.Z * 0.5f + 0.01f)));
		GlobalPosition = PointA;
	}

	public override void _PhysicsProcess(double delta)
	{
		double t = Level?.NetTime() ?? Time.GetTicksMsec() / 1000.0;
		float k = (1f - Mathf.Cos((float)(t / Period * Mathf.Tau))) * 0.5f;
		GlobalPosition = PointA.Lerp(PointB, k);
	}
}
