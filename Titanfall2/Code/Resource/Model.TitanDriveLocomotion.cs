partial class ModelLoader
{
	internal const string TitanDriveWalkPrefix = "tf2_titan_drive_walk_";
	internal const string TitanDriveCrouchWalkPrefix = "tf2_titan_drive_crouch_walk_";
	internal const string TitanDriveCrouchIdle = "tf2_titan_drive_crouch_idle";
	internal const string TitanDriveSprint = "tf2_titan_drive_sprint";

	internal static bool IsTitanDriveGaitRole( string role ) => role == TitanDriveSprint
		|| role?.StartsWith( TitanDriveWalkPrefix, StringComparison.OrdinalIgnoreCase ) == true
		|| role?.StartsWith( TitanDriveCrouchWalkPrefix, StringComparison.OrdinalIgnoreCase ) == true;

	// Match the authored player sequences from each Titan's MDL include graph. A
	// generic MP activity can also mean ADS, doomed, a sword or a core pose.
	internal static (string Role, int Score) TitanDriveAnimationRank( string model, string source, string sequence, string animation, int cellsFromCenter )
	{
		if ( model?.StartsWith( "models/titans/", StringComparison.OrdinalIgnoreCase ) != true || string.IsNullOrEmpty( source ) ) return default;
		var label = sequence?.ToLowerInvariant();
		// BT's MP idle is a one-frame hold; its own SP core contains a proper crouch loop.
		if ( string.Equals( source, "models/titans/buddy/titan_buddy_sp_core.mdl", StringComparison.OrdinalIgnoreCase ) && label == "at_crouchidle" ) return (TitanDriveCrouchIdle, 150);
		if ( !source.StartsWith( "models/titans/", StringComparison.OrdinalIgnoreCase ) || !source.EndsWith( "_mp_core.mdl", StringComparison.OrdinalIgnoreCase ) ) return default;
		var legion = string.Equals( model, "models/titans/heavy/titan_heavy_deadbolt.mdl", StringComparison.OrdinalIgnoreCase );
		var (role, score, sided) = label switch
		{
			"cqb_crouchidle_mp" => (TitanDriveCrouchIdle, 120, false),
			"walk_forward_mp" => (TitanDriveWalkPrefix + "forward", 120, true),
			"walk_backward_mp" => (TitanDriveWalkPrefix + "backward", 120, false),
			"walk_crouch_forward_mp" => (TitanDriveCrouchWalkPrefix + "forward", 120, true),
			"walk_crouch_backward_mp" => (TitanDriveCrouchWalkPrefix + "backward", 120, false),
			"sprint_mp_forward" => (TitanDriveSprint, 120, false),
			"htgat_crouch_idle_mp" when legion => (TitanDriveCrouchIdle, 180, false),
			"htgat_mp_walk_forward" when legion => (TitanDriveWalkPrefix + "forward", 180, true),
			"htgat_mp_walk_backward_mp" when legion => (TitanDriveWalkPrefix + "backward", 180, false),
			"htgat_crouchwalk_forward_mp" when legion => (TitanDriveCrouchWalkPrefix + "forward", 180, true),
			"htgat_crouchwalk_backward_mp" when legion => (TitanDriveCrouchWalkPrefix + "backward", 180, false),
			"htgat_mp_sprint_forward" when legion => (TitanDriveSprint, 180, false),
			_ => (null, 0, false)
		};
		if ( cellsFromCenter == 0 || role is null ) return (role, score);
		if ( !sided ) return default;
		var side = animation?.EndsWith( "_L", StringComparison.OrdinalIgnoreCase ) == true ? "left"
			: animation?.EndsWith( "_R", StringComparison.OrdinalIgnoreCase ) == true ? "right" : null;
		return side is null ? default : ((role.StartsWith( TitanDriveCrouchWalkPrefix, StringComparison.OrdinalIgnoreCase ) ? TitanDriveCrouchWalkPrefix : TitanDriveWalkPrefix) + side, score);
	}
}
