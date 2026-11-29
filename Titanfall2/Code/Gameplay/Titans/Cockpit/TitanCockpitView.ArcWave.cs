using Chassis = Titanfall2TitanKit.Chassis;

internal static class Titanfall2ArcWaveViewRules
{
	internal const string ModelPath = "models/weapons/titan_sword/atpov_titan_sword_emp_wave.mdl";
	internal const string Draw = "draw_seq", Swing = "attack_seq", Holster = "holster_seq";
	internal const string Blade = "P_xo_sword_arcwave_blade_FP", Tip = "P_xo_sword_arcwave_tip_FP";
	internal const string DrawSound = "ronin_sword_draw_02", HolsterSound = "ronin_sword_holster";
	// Timing anchored to the third-person directed-fire event. The retail 1P clip has
	// blade FX events but no fire event; use the swing's early follow-through for release.
	internal const float ReleasePose = 0.36f;
	internal const float BladeOn = 1f / 22f, BladeOff = 16f / 22f;

	internal static (string Clip, float Cycle) Sample( float elapsed, float commit, float duration )
	{
		if ( !float.IsFinite( elapsed ) || !float.IsFinite( commit ) || !float.IsFinite( duration )
			|| elapsed < 0f || elapsed >= duration || commit <= 0f || duration <= commit ) return default;
		var drawEnd = MathF.Min( 8f / 30f, commit * 0.64f );
		var swingEnd = duration - MathF.Min( 7f / 40f, (duration - commit) * 0.4f );
		if ( elapsed < drawEnd ) return (Draw, elapsed / drawEnd);
		if ( elapsed < commit ) return (Swing, (elapsed - drawEnd) / (commit - drawEnd) * ReleasePose);
		if ( elapsed < swingEnd ) return (Swing, float.Lerp( ReleasePose, 1f, (elapsed - commit) / (swingEnd - commit) ));
		return (Holster, (elapsed - swingEnd) / (duration - swingEnd));
	}
}

public sealed partial class Titanfall2TitanCockpitView
{
	readonly Titanfall2TitanFirstPersonRig _arcWaveRig = new();
	GameObject _arcWaveBlade, _arcWaveTip;
	Model _arcWaveModel;
	Titanfall2Mount _arcWavePrewarmMount;
	Titanfall2WeaponPrewarmRequest _arcWavePrewarm;
	TimeUntil _arcWaveRetry;
	string _arcWaveMount, _arcWaveClip;
	bool _arcWaveFxWanted;
	bool _arcWaveFxPending;

	void UpdateArcWaveVisual( Titanfall2Npc actor, Titanfall2TitanKit kit )
	{
		if ( kit is not { Kit: Chassis.Ronin } ) { ClearArcWaveVisual( clearModel: true ); return; }
		if ( _arcWaveMount != actor.MountIdent )
		{
			ClearArcWaveVisual( clearModel: true );
			_arcWaveMount = actor.MountIdent;
			_arcWaveRetry = 0;
			if ( Sandbox.Mounting.Directory.Get( _arcWaveMount ) is Titanfall2Mount mount )
			{
				_arcWavePrewarmMount = mount;
				_arcWavePrewarm = mount.QueueWeaponPrewarm( [new( Titanfall2WeaponPrewarmKind.Event, Titanfall2ArcWaveViewRules.DrawSound ),
					new( Titanfall2WeaponPrewarmKind.Event, Titanfall2ArcWaveViewRules.HolsterSound ),
					new( Titanfall2WeaponPrewarmKind.Particle, Titanfall2ArcWaveViewRules.Blade ),
					new( Titanfall2WeaponPrewarmKind.Particle, Titanfall2ArcWaveViewRules.Tip )] );
			}
		}
		if ( _arcWavePrewarm is { Finished: false, Cancelled: false } ) _arcWavePrewarmMount?.PumpWeaponPrewarm();
		if ( _arcWaveModel is not { IsError: false } && _arcWaveRetry <= 0 )
		{
			_arcWaveRetry = 3f;
			// Resolve the small offhand rig on embark rather than stalling the first skill cast.
			_arcWaveModel = Titanfall2GameplayVisuals.GetModel( $"mount://{_arcWaveMount}/{Titanfall2ArcWaveViewRules.ModelPath}.vmdl" );
		}
		var pose = kit.RoninArcWavePresenting
			? Titanfall2ArcWaveViewRules.Sample( kit.RoninArcWaveElapsed, kit.RoninArcWaveCommitSeconds, kit.RoninArcWaveDuration )
			: default;
		if ( pose.Clip is null ) { ClearArcWaveVisual(); return; }
		if ( _arcWaveModel is not { IsError: false } || _arcWaveModel.Attachments.Get( "CAMERA_BASE" )?.Bone is null
			|| !_arcWaveModel.AnimationNames.Contains( pose.Clip ) ) return;

		if ( !_arcWaveRig.IsValid )
		{
			var arms = _armsRenderer.IsValid() && _armsRenderer.Model is { IsError: false } m ? m : null;
			_arcWaveRig.Create( Scene, "TF2 Ronin Arc Wave POV", _arcWaveModel, arms, blending: false, createAttachments: true );
		}
		var oldClip = _arcWaveClip;
		_arcWaveClip = pose.Clip;
		if ( oldClip != pose.Clip )
		{
			var sound = pose.Clip == Titanfall2ArcWaveViewRules.Draw && kit.RoninArcWaveElapsed <= 0.12f ? Titanfall2ArcWaveViewRules.DrawSound
				: pose.Clip == Titanfall2ArcWaveViewRules.Holster && oldClip is not null ? Titanfall2ArcWaveViewRules.HolsterSound : null;
			if ( sound is not null ) Titanfall2GameplayVisuals.PlayViewSound( Scene, actor.MountIdent, sound, Scene.Camera?.WorldPosition ?? actor.WorldPosition );
		}
		_arcWaveRig.SeekClip( pose.Clip, pose.Cycle );
		var bladeOn = pose.Clip == Titanfall2ArcWaveViewRules.Swing && pose.Cycle is >= Titanfall2ArcWaveViewRules.BladeOn and < Titanfall2ArcWaveViewRules.BladeOff;
		if ( bladeOn == _arcWaveFxWanted ) return;
		_arcWaveFxWanted = bladeOn;
		if ( bladeOn ) _arcWaveFxPending = true;
		else StopArcWaveFx();
	}

	bool HasArcWaveCameraAnchor() => _arcWaveRig.HasCameraAnchor;

	bool PlaceArcWaveVisual( bool active, in Transform viewModelCamera )
	{
		var ready = _arcWaveRig.Place( active, viewModelCamera, visible =>
		{
			if ( _arcWaveBlade.IsValid() ) _arcWaveBlade.Enabled = visible;
			if ( _arcWaveTip.IsValid() ) _arcWaveTip.Enabled = visible;
		} );
		// Spawn blade/tip FX strictly after PostCameraSetup aligns the sword rig for this frame.
		if ( ready && _arcWaveFxPending && _arcWaveFxWanted && _arcWaveRig.Renderer.IsValid() && Seat?.Actor is { IsValid: true } actor )
		{
			_arcWaveFxPending = false;
			_arcWaveBlade = Titanfall2WeaponStateEffects.Spawn( _arcWaveRig.Renderer, actor.MountIdent, Titanfall2ArcWaveViewRules.Blade, "sword_edge", firstPerson: true );
			_arcWaveTip = Titanfall2WeaponStateEffects.Spawn( _arcWaveRig.Renderer, actor.MountIdent, Titanfall2ArcWaveViewRules.Tip, "sword_tip", firstPerson: true );
		}
		return ready;
	}

	void StopArcWaveFx()
	{
		_arcWaveFxPending = false;
		if ( _arcWaveBlade.IsValid() ) _arcWaveBlade.Destroy();
		if ( _arcWaveTip.IsValid() ) _arcWaveTip.Destroy();
		_arcWaveBlade = _arcWaveTip = null;
	}

	void ClearArcWaveVisual( bool clearModel = false )
	{
		StopArcWaveFx();
		_arcWaveRig.Destroy();
		_arcWaveClip = null;
		_arcWaveFxWanted = false;
		if ( !clearModel ) return;
		_arcWaveMount = null;
		_arcWaveModel = null;
		_arcWavePrewarmMount = null;
		_arcWavePrewarm = null;
		_arcWaveRetry = 0;
	}
}
