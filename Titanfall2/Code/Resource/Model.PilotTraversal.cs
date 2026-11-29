using Titanfall2.Formats;

partial class ModelLoader
{
	internal const string PilotTraversalLibrary = "models/weapons/arms/pov_pete_core.mdl";

	internal static string PilotTraversalSequence( string role ) => role switch
	{
		"low" => "ptpov_WallMantle_HighAbove",
		"medium" => "ptpov_WallMantle_Above",
		"high" => "ptpov_WallMantle_Level",
		"tall" => "ptpov_WallMantle_Below",
		"low_crouch" => "ptpov_WallMantle_HighAbove_Crouch",
		"medium_crouch" => "ptpov_WallMantle_Above_Crouch",
		"high_crouch" => "ptpov_WallMantle_Level_Crouch",
		"tall_crouch" => "ptpov_WallMantle_Below_Crouch",
		_ => null
	};

	ResourceLoader ResolvePilotTraversalChild( string name, out ResourceType type )
	{
		type = default;
		if ( !name.StartsWith( "traversal/", StringComparison.OrdinalIgnoreCase ) || !name.EndsWith( ".anim", StringComparison.OrdinalIgnoreCase ) ) return null;
		var sequence = PilotTraversalSequence( name[10..^5].ToLowerInvariant() );
		if ( sequence is null ) return null;
		type = ResourceType.AnimationClip;
		return new PilotTraversalResource( this, sequence );
	}

	sealed class PilotTraversalResource( ModelLoader owner, string sequenceName ) : ResourceLoader<Titanfall2Mount>
	{
		protected override object Load()
		{
			var target = Titanfall2Mdl53Reader.Parse( owner.ReadAnimationSource( null ).AsSpan(), includeGeometry: false );
			var bytes = owner.ReadAnimationSource( PilotTraversalLibrary );
			var source = Titanfall2Mdl53Reader.Parse( bytes.AsSpan(), includeGeometry: false );
			var sequence = source.Sequences.FirstOrDefault( entry => entry.Label.Equals( sequenceName, StringComparison.OrdinalIgnoreCase ) );
			if ( sequence is null || sequence.AnimationIndices.Length == 0 ) return null;
			var decoded = Titanfall2Mdl53AnimationReader.Decode( bytes, source, sequence.AnimationIndices[0], sequence.Label, sequence.Sequence.Flags );
			if ( decoded.Delta ) throw new InvalidDataException( "Pilot traversal requires an absolute authored pose." );
			var skeleton = Sandbox.Animation.Skeleton.Load( $"{owner.Path}/skeleton.skel" );
			if ( !skeleton.IsValid() ) return null;
			var targetBind = AddSkeleton( null, target );
			var targetParents = Enumerable.Range( 0, target.Bones.Length ).Select( i => GetBoneParent( target, i ) ).ToArray();
			var sourceParents = Enumerable.Range( 0, source.Bones.Length ).Select( i => GetBoneParent( source, i ) ).ToArray();
			var cameraOffset = PilotTraversalCameraAttachment( target, out var cameraBone );
			var camera = Array.FindIndex( source.Bones, bone => bone.Name.Equals( cameraBone, StringComparison.OrdinalIgnoreCase ) );
			if ( camera < 0 ) throw new InvalidDataException( "Retail traversal camera bone is missing." );
			var mapping = target.Bones.Select( bone => Array.FindIndex( source.Bones, entry => entry.Name.Equals( bone.Name, StringComparison.OrdinalIgnoreCase ) ) ).ToArray();
			var builder = Sandbox.Animation.Clip.Builder;
			builder.Skeleton = skeleton;
			builder.FrameRate = decoded.FramesPerSecond;
			builder.IsAdditive = false;
			foreach ( var frame in decoded.Frames )
			{
				var locals = frame.Select( pose => new Transform( ToSandbox( pose.Position ), ToSandbox( pose.Rotation ), ToSandbox( pose.Scale ) ) ).ToArray();
				var pose = RemapPilotTraversalFrame( locals, sourceParents, camera, mapping, targetParents, targetBind.LocalTransforms, cameraOffset );
				for ( var bone = 0; bone < pose.Length; ++bone ) pose[bone] = NormalizeAnimationScale( pose[bone], targetBind.Names[bone] );
				builder.AddFrame( pose );
			}
			return builder.Create( Path );
		}
	}

	internal static Transform PilotTraversalCameraAttachment( Titanfall2Mdl53Reader.ParsedModel model, out string bone )
	{
		var attachment = model.Attachments.FirstOrDefault( entry => entry.Name.Equals( "CAMERA", StringComparison.OrdinalIgnoreCase ) )
			?? throw new InvalidDataException( "Retail traversal CAMERA attachment is missing." );
		bone = model.Bones[attachment.Attachment.LocalBone].Name;
		var m = attachment.Attachment.LocalTransform;
		return new Transform( new Vector3( m.M03, m.M13, m.M23 ), Rotation.LookAt( new Vector3( m.M00, m.M10, m.M20 ), new Vector3( m.M02, m.M12, m.M22 ) ) );
	}

	/// <summary>Keep original hands relative to the authored POV camera. World motion belongs exclusively to the mantle motor.</summary>
	internal static Transform[] RemapPilotTraversalFrame( Transform[] sourceLocal, int[] sourceParents, int camera,
		int[] targetToSource, int[] targetParents, Transform[] targetBind, Transform? cameraAttachment = null )
	{
		var sourceWorld = new Transform[sourceLocal.Length];
		for ( var i = 0; i < sourceLocal.Length; ++i )
			sourceWorld[i] = sourceParents[i] >= 0 && sourceParents[i] < i ? sourceWorld[sourceParents[i]].ToWorld( sourceLocal[i] ) : sourceLocal[i];
		var reference = sourceWorld[camera].ToWorld( cameraAttachment ?? Transform.Zero );
		var targetWorld = new Transform[targetBind.Length];
		var result = new Transform[targetBind.Length];
		for ( var i = 0; i < result.Length; ++i )
		{
			var parent = targetParents[i];
			var hasParent = parent >= 0 && parent < i;
			if ( targetToSource[i] >= 0 )
			{
				targetWorld[i] = reference.ToLocal( sourceWorld[targetToSource[i]] );
				result[i] = hasParent ? targetWorld[parent].ToLocal( targetWorld[i] ) : targetWorld[i];
			}
			else
			{
				result[i] = targetBind[i];
				targetWorld[i] = hasParent ? targetWorld[parent].ToWorld( result[i] ) : result[i];
			}
		}
		return result;
	}
}
