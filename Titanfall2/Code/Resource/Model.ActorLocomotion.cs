using Titanfall2.Formats;

partial class ModelLoader
{
	const string GruntAnimationSource = "models/humans/pete/pete_core.mdl";
	const string ImcGruntModel = "models/humans/grunts/imc_grunt_rifle.mdl";
	internal const string GruntTurnLeft = "tf2_turn_left", GruntTurnRight = "tf2_turn_right";
	internal const string GruntTurnBackLeft = "tf2_turn_back_left", GruntTurnBackRight = "tf2_turn_back_right";
	bool IsGruntActor => string.Equals( NormalizeAssetPath( _source.Description ), ImcGruntModel, StringComparison.OrdinalIgnoreCase );

	internal static bool IsGruntTurnRole( string role ) => role is GruntTurnLeft or GruntTurnRight or GruntTurnBackLeft or GruntTurnBackRight;
	static string GruntTurnRole( string label ) => label?.ToLowerInvariant() switch
	{
		"turn_90l" => GruntTurnLeft, "turn_90r" => GruntTurnRight,
		"turn_180l" => GruntTurnBackLeft, "turn_180r" => GruntTurnBackRight, _ => null
	};

	static readonly (string Role, string Label, string Axis)[] GruntGaits =
	[
		(WalkForwardRole, "Walk_forward_mp", "move_yaw"), (WalkBackwardRole, "Walk_Backward_mp", "move_yaw_backward"),
		(RunForwardRole, "Run_forward_mp", "move_yaw"), (RunBackwardRole, "Run_Backward_mp", "move_yaw_backward")
	];

	Titanfall2ActorAnimationData.MovementGrid[] BuildGruntMovement( List<AnimationSourceData> sources,
		Dictionary<string, int> targetBones, List<Titanfall2ActorAnimationData.Clip> fallback )
	{
		if ( !IsGruntActor || sources.FirstOrDefault( s => s.Description == GruntAnimationSource ) is not { } source ) return [];
		var sourceToTarget = source.Model.Bones.Select( b => targetBones.GetValueOrDefault( b.Name ?? "", -1 ) ).ToArray();
		if ( sourceToTarget.Count( b => b >= 0 ) < targetBones.Count * 0.8f
			|| GruntGaits.Any( gait => !fallback.Any( c => c.Role == gait.Role ) ) ) return [];
		var pending = new List<AnimationEntry>();
		var result = new List<Titanfall2ActorAnimationData.MovementGrid>();
		try
		{
			foreach ( var (role, label, axis) in GruntGaits )
			{
				var info = source.Model.Sequences.FirstOrDefault( s => string.Equals( s.Label, label, StringComparison.OrdinalIgnoreCase ) );
				if ( info is null ) return [];
				var sequence = Titanfall2SequenceRuntimeData.Read( source.Data, source.Model, info );
				if ( sequence.Width != 3 || sequence.Height != 1 || sequence.Axes[0]?.Name != axis || (info.Sequence.Flags & 5) != 1
					|| !sequence.Keys[0].SequenceEqual( new float[] { -90, 0, 90 } )
					|| sequence.AnimationIndices.Length != 3 || sequence.AnimationIndices.Distinct().Count() != 3 ) return [];
				var grid = new Titanfall2ActorAnimationData.MovementGrid { Role = role, Label = label, Keys = sequence.Keys[0], Cells = new string[3], Events = sequence.Events };
				for ( var i = 0; i < grid.Cells.Length; ++i )
				{
					var index = sequence.AnimationIndices[i];
					if ( index < 0 || index >= source.Model.Animations.Length ) return [];
					var desc = source.Model.Animations[index].Animation;
					if ( !IsInfantryFrameCount( role, desc.FrameCount ) || (desc.Flags & 4) != 0 || !float.IsFinite( desc.FramesPerSecond ) || desc.FramesPerSecond <= 0 ) return [];
					// Keep the locomotion role prefix: actor .anim export strips horizontal root travel.
					var key = $"{role}_grid_{i}";
					pending.Add( new( key, source.Description, index, info.Sequence.Flags, desc.Flags, desc.FrameCount, desc.FramesPerSecond ) );
					grid.Cells[i] = $"{Path}/actor/{key}.anim";
					if ( i == 1 ) grid.Speed = InfantryRootSpeed( Titanfall2Mdl53AnimationReader.Decode( source.Data, source.Model, index, key, info.Sequence.Flags ) );
				}
				result.Add( grid );
			}
		}
		catch ( Exception error )
		{
			Titanfall2Log.Warning( $"TF2 Grunt movement grid unavailable for '{ImportPath}': {error.Message}" );
			return [];
		}
		foreach ( var entry in pending ) _actorAnimationEntries[entry.Name] = entry;
		return result.ToArray();
	}
}
