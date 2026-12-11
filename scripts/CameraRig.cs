using Godot;

namespace PogoPatrol;

/// <summary>Third-person orbit camera that follows the local player.</summary>
public partial class CameraRig : Node3D
{
	public Node3D Target;
	public float Yaw;
	public float Pitch = -0.32f;
	public float Sensitivity = 0.0025f;
	public Camera3D Camera;

	SpringArm3D _arm;

	public override void _Ready()
	{
		TopLevel = true;
		_arm = new SpringArm3D
		{
			SpringLength = 7f,
			CollisionMask = 1,
			Margin = 0.3f,
			Shape = new SphereShape3D { Radius = 0.3f },
		};
		AddChild(_arm);
		Camera = new Camera3D { Fov = 70f, Far = 700f };
		_arm.AddChild(Camera);
		Camera.Current = true;
		Snap();
	}

	public void Snap()
	{
		if (Target != null)
			GlobalPosition = Target.GlobalPosition + new Vector3(0, 1.6f, 0);
		Rotation = new Vector3(Pitch, Yaw, 0f);
	}

	public Basis YawBasis() => new(Vector3.Up, Yaw);

	public override void _UnhandledInput(InputEvent e)
	{
		if (e is InputEventMouseMotion mm && Input.MouseMode == Input.MouseModeEnum.Captured)
		{
			Yaw -= mm.Relative.X * Sensitivity;
			Pitch = Mathf.Clamp(Pitch - mm.Relative.Y * Sensitivity, -1.25f, 0.45f);
		}
	}

	public override void _Process(double deltaD)
	{
		float delta = (float)deltaD;
		Yaw += Input.GetAxis("cam_right", "cam_left") * 2.4f * delta;
		float jx = Input.GetJoyAxis(0, JoyAxis.RightX);
		float jy = Input.GetJoyAxis(0, JoyAxis.RightY);
		if (Mathf.Abs(jx) > 0.15f)
			Yaw -= jx * 2.6f * delta;
		if (Mathf.Abs(jy) > 0.15f)
			Pitch = Mathf.Clamp(Pitch - jy * 1.8f * delta, -1.25f, 0.45f);
		if (Target != null)
		{
			var goal = Target.GlobalPosition + new Vector3(0, 1.6f, 0);
			GlobalPosition = GlobalPosition.Lerp(goal, 1f - Mathf.Exp(-14f * delta));
		}
		Rotation = new Vector3(Pitch, Yaw, 0f);
	}
}
