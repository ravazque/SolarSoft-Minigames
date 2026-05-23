using Godot;

/// <summary>
/// A visible, solid-colour target square. Characters bounce off it, and the
/// player must drop characters of the matching type onto it. Configure Color
/// and Size directly on the ColorRect in the inspector.
/// </summary>
public partial class Bin : ColorRect
{
	/// <summary>
	/// Identifies which characters belong here. Must be unique per bin
	/// (e.g. 0 for the first bin, 1 for the second).
	/// </summary>
	[Export] public int BinType { get; set; } = 0;

	public override void _Ready()
	{
		// The GameManager handles all mouse picking; do not consume events here.
		MouseFilter = MouseFilterEnum.Ignore;
	}
}
