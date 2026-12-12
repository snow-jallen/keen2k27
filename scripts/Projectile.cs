using Godot;

namespace PogoPatrol;

/// <summary>
/// Blaster bolt or drone shot. Every peer simulates every bolt; only the shooter's
/// copy ("authoritative") reports enemy hits to the host, and each peer checks
/// enemy shots against its own player.
/// </summary>
public partial class Projectile : Node2D
{
	public Vector2 Velocity;
	public bool FromPlayer = true;
	public bool Authoritative;
	public Level Level;

	float _life = 1.6f;
	float _t;

	public override void _Ready()
	{
		ZIndex = 15;
		Rotation = Velocity.Angle();
		Kit.Halo(this, FromPlayer ? new Color(0.4f, 0.9f, 1f, 0.8f) : new Color(1f, 0.35f, 0.2f, 0.8f), FromPlayer ? 70f : 60f);
	}

	public override void _PhysicsProcess(double deltaD)
	{
		float delta = (float)deltaD;
		_t += delta;
		_life -= delta;
		var next = GlobalPosition + Velocity * delta;
		if (_life <= 0f || Level.SolidAt(next) || Level.DoorAt(next))
		{
			Pop();
			return;
		}
		GlobalPosition = next;
		var hitbox = new Rect2(GlobalPosition - new Vector2(8, 8), new Vector2(16, 16));
		if (FromPlayer)
		{
			for (int i = 0; i < Level.Enemies.Count; i++)
			{
				if (!IsInstanceValid(Level.Enemies[i]))
					continue;
				var e = (IEnemy)Level.Enemies[i];
				if (!e.Alive() || !hitbox.Intersects(e.Hitbox()))
					continue;
				if (Authoritative)
					Level.Request("hit", i);
				Pop();
				return;
			}
		}
		else if (Level.LocalPlayer is Player p && IsInstanceValid(p) && !p.Dead && hitbox.Intersects(p.Hitbox))
		{
			p.HitByShot();
			Pop();
		}
	}

	void Pop()
	{
		Kit.Burst(GetParent(), GlobalPosition, FromPlayer ? new Color(0.6f, 1f, 1f) : new Color(1f, 0.55f, 0.3f), 10, 260f, 5f, 0.35f);
		QueueFree();
	}

	public override void _Process(double delta) => QueueRedraw();

	public override void _Draw()
	{
		if (FromPlayer)
		{
			// Crackling stun bolt.
			var pts = new Vector2[6];
			for (int i = 0; i < pts.Length; i++)
				pts[i] = new Vector2(-34 + i * 8, Mathf.Sin(_t * 70f + i * 2.1f) * 4f);
			DrawPolyline(pts, new Color(0.4f, 0.85f, 1f, 0.7f), 6f, true);
			DrawPolyline(pts, new Color(0.9f, 1f, 1f), 2.5f, true);
			Kit.Ellipse(this, Vector2.Zero, new Vector2(11, 6), new Color(0.85f, 1f, 1f), 0f);
		}
		else
		{
			DrawCircle(Vector2.Zero, 10f, new Color(1f, 0.35f, 0.15f, 0.7f));
			DrawCircle(Vector2.Zero, 6f, new Color(1f, 0.85f, 0.5f));
		}
	}
}
