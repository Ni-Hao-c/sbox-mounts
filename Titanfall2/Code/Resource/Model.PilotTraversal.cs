using System.Collections.Concurrent;
using Titanfall2.Formats;

/// <summary>CPU-only metadata published alongside a warmed traversal clip. No native handles are retained.</summary>
internal sealed class Titanfall2PilotTraversalClip( string sequence, float frameRate, Rotation[] camera,
	Titanfall2Mdl53Reader.EventInfo[] events, int? handContactFrame, Vector3[] rootOffsets = null )
{
	internal string Sequence => sequence;
	internal int FrameCount => camera.Length;
	internal float FrameRate => frameRate;
	internal float Duration => FrameCount > 1 && float.IsFinite( frameRate ) && frameRate > 0f ? (FrameCount - 1) / frameRate : 0f;
	internal IReadOnlyList<Titanfall2Mdl53Reader.EventInfo> Events => events;
	// Inferred from the first frame where both retail wrists settle, not an authored event.
	internal int? HandContactFrame => handContactFrame;
	internal bool HasRootMotion => rootOffsets is { Length: > 1 };
	internal Vector3 TotalRootOffset => HasRootMotion ? rootOffsets[^1] : Vector3.Zero;

	internal Rotation SampleCamera( float progress )
	{
		if ( FrameCount <= 0 ) return Rotation.Identity;
		if ( FrameCount == 1 ) return camera[0];
		var frame = (float.IsFinite( progress ) ? Math.Clamp( progress, 0f, 1f ) : 0f) * (FrameCount - 1);
		var left = (int)frame;
		return Rotation.Slerp( camera[left], camera[Math.Min( left + 1, FrameCount - 1 )], frame - left );
	}

	internal Vector3 SampleRootOffset( float progress )
	{
		if ( !HasRootMotion ) return Vector3.Zero;
		var frame = (float.IsFinite( progress ) ? Math.Clamp( progress, 0f, 1f ) : 0f) * (rootOffsets.Length - 1);
		var left = (int)frame;
		var right = Math.Min( left + 1, rootOffsets.Length - 1 );
		return Vector3.Lerp( rootOffsets[left], rootOffsets[right], frame - left, true );
	}
}

partial class ModelLoader
{
	internal const string PilotTraversalLibrary = "models/weapons/arms/pov_pete_core.mdl";
	readonly ConcurrentDictionary<string, Titanfall2PilotTraversalClip> _pilotTraversalClips = new( StringComparer.Ordinal );

	// A pure cache read: callers cannot accidentally decode on a traversal trigger.
	internal bool TryGetPilotTraversalClip( string role, out Titanfall2PilotTraversalClip clip ) =>
		_pilotTraversalClips.TryGetValue( role, out clip );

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
		"hang" => "ptpov_Mantle_Idle",
		_ => null
	};

	ResourceLoader ResolvePilotTraversalChild( string name, out ResourceType type )
	{
		type = default;
		if ( !name.StartsWith( "traversal/", StringComparison.OrdinalIgnoreCase ) || !name.EndsWith( ".anim", StringComparison.OrdinalIgnoreCase ) ) return null;
		var role = name[10..^5].ToLowerInvariant();
		var sequence = PilotTraversalSequence( role );
		if ( sequence is null ) return null;
		type = ResourceType.AnimationClip;
		return new PilotTraversalResource( this, role, sequence );
	}

	sealed class PilotTraversalResource( ModelLoader owner, string role, string sequenceName ) : ResourceLoader<Titanfall2Mount>
	{
		protected override object Load()
		{
			var target = Titanfall2Mdl53Reader.Parse( owner.ReadAnimationSource( null ).AsSpan(), includeGeometry: false );
			var bytes = owner.ReadAnimationSource( PilotTraversalLibrary );
			var source = Titanfall2Mdl53Reader.Parse( bytes.AsSpan(), includeGeometry: false );
			var sequence = source.Sequences.FirstOrDefault( entry => entry.Label.Equals( sequenceName, StringComparison.OrdinalIgnoreCase ) );
			// The idle sequence has angular left/center/right cells, not three actions.
			var cell = role == "hang" ? 1 : 0;
			if ( sequence is null || sequence.AnimationIndices.Length <= cell ) return null;
			var animation = sequence.AnimationIndices[cell];
			if ( role == "hang" && ((uint)animation >= (uint)source.Animations.Length ||
				!source.Animations[animation].Name.Equals( "a_ptpov_Mantle_Idle", StringComparison.OrdinalIgnoreCase )) )
				throw new InvalidDataException( "Retail traversal idle center cell is missing." );
			var decoded = Titanfall2Mdl53AnimationReader.Decode( bytes, source, animation, sequence.Label, sequence.Sequence.Flags );
			if ( decoded.Delta ) throw new InvalidDataException( "Pilot traversal requires an absolute authored pose." );
			if ( decoded.Frames.Length == 0 || !float.IsFinite( decoded.FramesPerSecond ) || decoded.FramesPerSecond <= 0f ) return null;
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
			var cameraTrack = new Rotation[decoded.Frames.Length];
			var rootTrack = new Vector3[decoded.Frames.Length];
			Vector3 rootOrigin = default;
			for ( var frame = 0; frame < decoded.Frames.Length; ++frame )
			{
				var locals = decoded.Frames[frame].Select( pose => new Transform( ToSandbox( pose.Position ), ToSandbox( pose.Rotation ), ToSandbox( pose.Scale ) ) ).ToArray();
				var pose = RemapPilotTraversalFrame( locals, sourceParents, camera, mapping, targetParents, targetBind.LocalTransforms, cameraOffset, out var authoredCamera );
				cameraTrack[frame] = authoredCamera.Rotation;
				if ( frame == 0 ) rootOrigin = authoredCamera.Position;
				rootTrack[frame] = authoredCamera.Position - rootOrigin;
				for ( var bone = 0; bone < pose.Length; ++bone ) pose[bone] = NormalizeAnimationScale( pose[bone], targetBind.Names[bone] );
				builder.AddFrame( pose );
			}
			var clip = builder.Create( Path );
			if ( clip is not null )
			{
				var events = sequence.Events.Where( evt => float.IsFinite( evt.Cycle ) && evt.Cycle is >= 0 and <= 1 ).ToArray();
				int? contact = (role is "tall" or "tall_crouch") && decoded.Frames.Length == 41 && decoded.FramesPerSecond == 30f ? 13 : null;
				owner._pilotTraversalClips[role] = new( sequence.Label, decoded.FramesPerSecond, cameraTrack, events, contact, rootTrack );
			}
			return clip;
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
		int[] targetToSource, int[] targetParents, Transform[] targetBind, Transform? cameraAttachment = null ) =>
		RemapPilotTraversalFrame( sourceLocal, sourceParents, camera, targetToSource, targetParents, targetBind, cameraAttachment, out _ );

	static Transform[] RemapPilotTraversalFrame( Transform[] sourceLocal, int[] sourceParents, int camera,
		int[] targetToSource, int[] targetParents, Transform[] targetBind, Transform? cameraAttachment, out Transform authoredCamera )
	{
		var sourceWorld = new Transform[sourceLocal.Length];
		for ( var i = 0; i < sourceLocal.Length; ++i )
			sourceWorld[i] = sourceParents[i] >= 0 && sourceParents[i] < i ? sourceWorld[sourceParents[i]].ToWorld( sourceLocal[i] ) : sourceLocal[i];
		authoredCamera = sourceWorld[camera].ToWorld( cameraAttachment ?? Transform.Zero );
		var targetWorld = new Transform[targetBind.Length];
		var result = new Transform[targetBind.Length];
		for ( var i = 0; i < result.Length; ++i )
		{
			var parent = targetParents[i];
			var hasParent = parent >= 0 && parent < i;
			if ( targetToSource[i] >= 0 )
			{
				targetWorld[i] = authoredCamera.ToLocal( sourceWorld[targetToSource[i]] );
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
