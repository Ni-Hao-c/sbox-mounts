public sealed partial class Titanfall2TitanCockpitView
{
	readonly Titanfall2TitanFirstPersonRig _rearmRig = new();
	string _rearmModelPath;
	Model _rearmModel;

	bool IsRearmActive => _rearmRig.IsValid;
	bool HasRearmCameraAnchor() => _rearmRig.HasCameraAnchor;

	void UpdateRearmVisual( Titanfall2Npc actor, Titanfall2TitanKit kit )
	{
		var pose = Titanfall2RearmPresentation.Sample( kit?.RearmVisualElapsed ?? float.PositiveInfinity, firstPerson: true );
		if ( pose.Clip is null ) { ClearRearmVisual(); return; }
		var path = $"mount://{actor.MountIdent}/{Titanfall2RearmPresentation.ViewModel}.vmdl";
		if ( _rearmModelPath != path )
		{
			ClearRearmVisual();
			_rearmModelPath = path;
			_rearmModel = Titanfall2GameplayVisuals.GetModel( path );
		}
		if ( _rearmModel is null || _rearmModel.IsError || !_rearmModel.AnimationNames.Contains( pose.Clip )
			|| _rearmModel.Attachments.Get( "CAMERA_BASE" )?.Bone is null ) return;
		if ( !_rearmRig.IsValid )
			_rearmRig.Create( Scene, "TF2 Monarch Rearm Pods POV", _rearmModel, armsModel: null, blending: false, createAttachments: false );
		_rearmRig.SeekClip( pose.Clip, pose.Cycle );
	}

	bool PlaceRearmVisual( bool active, in Transform viewModelCamera ) =>
		_rearmRig.Place( active, viewModelCamera );

	void ClearRearmVisual()
	{
		_rearmRig.Destroy();
		// A failed lookup may retry on the next activation, not every frame.
		if ( _rearmModel is null || _rearmModel.IsError ) _rearmModelPath = null;
	}
}
