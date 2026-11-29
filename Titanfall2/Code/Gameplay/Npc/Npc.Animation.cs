/// <summary>Hysteresis-stabilized locomotion direction and gait selector preventing diagonal/speed animation chatter.</summary>
internal sealed class Titanfall2LocomotionSelector
{
	internal const float MoveStartSpeed = 12f;
	internal const float MoveStopSpeed = 6f;
	const float GaitHysteresisFraction = 0.12f;
	const float DirectionHysteresisRadians = 12f * (MathF.PI / 180f);

	bool _moving;
	bool _running;
	string _direction = "forward";

	internal bool IsMoving => _moving;
	internal bool IsRunning => _running;
	internal string Direction => _direction;

	internal (bool Moving, string Direction, bool Running) Evaluate( Vector3 localVelocity, float speed, float walkSpeed, float runSpeed )
	{
		if ( !float.IsFinite( speed ) || speed < 0 ) speed = 0;
		_moving = _moving ? speed > MoveStopSpeed : speed > MoveStartSpeed;
		if ( !_moving )
		{
			_running = false;
			return (false, _direction, false);
		}

		var midpoint = (MathF.Max( 1f, walkSpeed ) + MathF.Max( 1f, runSpeed )) * 0.5f;
		var margin = midpoint * GaitHysteresisFraction;
		_running = _running ? speed >= midpoint - margin : speed > midpoint + margin;

		var angle = MathF.Atan2( localVelocity.y, localVelocity.x );
		if ( float.IsFinite( angle ) && localVelocity.WithZ( 0 ).LengthSquared > 1f )
			_direction = ChooseDirection( angle, _direction );

		return (true, _direction, _running);
	}

	static string ChooseDirection( float angle, string current )
	{
		var abs = MathF.Abs( angle );
		const float quarter = MathF.PI * 0.25f;
		const float threeQuarter = MathF.PI * 0.75f;
		var h = DirectionHysteresisRadians;

		return current switch
		{
			"forward" when abs <= quarter + h => "forward",
			"backward" when abs >= threeQuarter - h => "backward",
			"left" when angle > 0 && abs >= quarter - h && abs <= threeQuarter + h => "left",
			"right" when angle < 0 && abs >= quarter - h && abs <= threeQuarter + h => "right",
			_ => abs <= quarter ? "forward" : abs >= threeQuarter ? "backward" : angle > 0 ? "left" : "right"
		};
	}
}

/// <summary>A gameplay-owned clock sampled by the actor's full-body presentation.</summary>
internal readonly record struct Titanfall2NpcBodyPlayback( string Role, float Cycle, bool Loop = false, bool Restart = false );

/// <summary>Owns NPC/Titan renderer playback, locomotion, aim and gun-bone presentation.</summary>
internal sealed class Titanfall2NpcAnimationController
{
	HashSet<string> _actorClips;
	string _attackClip;
	TimeSince _sinceAttackCue;
	Vector3 _lastPosition;
	Vector3 _velocity;
	readonly Titanfall2LocomotionSelector _locomotionSelector = new();
	bool _attackPending;
	bool _usingNativeBody;
	float? _turnReferenceYaw;
	int _titanActionSerial;
	int _playerBurstActionSerial;

	internal BoneCollection.Bone GunBone { get; private set; }
	internal Transform GunBindInverse { get; private set; }
	internal Titanfall2ActorAnimationData AnimationData { get; private set; }
	internal Titanfall2ActorAnimationPlayer LayeredAnimation;

	internal void SetGunBoneBinding( BoneCollection.Bone bone, Transform bindInverse ) { GunBone = bone; GunBindInverse = bindInverse; }
	internal void ClearGunBoneBinding() => GunBone = null;
	internal bool HasClip( string role ) => _actorClips?.Contains( role ) == true;

	internal float GetClipDuration( string role ) =>
		AnimationData?.Clips?.FirstOrDefault( c => string.Equals( c.Role, role, StringComparison.OrdinalIgnoreCase ) ) is { Duration: > 0.1f } clip
			? clip.Duration
			: 0f;

	internal void SetAimDirection( Titanfall2Npc npc, Vector3 direction )
	{
		if ( !Networking.IsHost || npc.IsProxy || direction.LengthSquared < 0.0001f ) return;
		var local = npc.WorldRotation.Inverse * direction.Normal;
		var yaw = MathF.Atan2( local.y, local.x ) * (180f / MathF.PI);
		var pitch = -MathF.Atan2( local.z, MathF.Sqrt( local.x * local.x + local.y * local.y ) ) * (180f / MathF.PI);
		if ( float.IsFinite( yaw ) && float.IsFinite( pitch ) ) npc.SetActorAimAnglesHost( new( yaw, pitch ) );
	}

	void UpdateAim( Titanfall2Npc npc )
	{
		if ( Networking.IsHost && !npc.IsProxy && npc.Seat is not { IsOccupied: true } )
		{
			// The native-schedule path owns a last-known contact snapshot. Do not
			// read a hidden enemy's current transform just to drive presentation.
			if ( npc.UsesEngineSchedules && npc.HasCombatContact ) SetAimDirection( npc, npc.LastAimPoint - npc.EyePositionInternal );
			else if ( !npc.UsesEngineSchedules && npc.CanTarget( npc.CurrentTarget ) ) SetAimDirection( npc, Titanfall2Npc.AimAtInternal( npc.CurrentTarget ) - npc.EyePositionInternal );
			else npc.SetActorAimAnglesHost( Vector2.Zero );
		}
		LayeredAnimation?.SetAim( npc.ActorAimAngles.x, npc.ActorAimAngles.y, npc.IsTitan ? 280f : 480f );
	}

	internal void UpdateGunPose( Titanfall2Npc npc )
	{
		if ( GunBone is not null && npc.GunObject.IsValid() && npc.Renderer.IsValid() && npc.Renderer.TryGetBoneTransform( GunBone, out var pose ) )
			npc.GunObject.WorldTransform = pose.ToWorld( GunBindInverse );
	}

	internal void Initialize( Titanfall2Npc npc, Model model )
	{
		Release();
		_actorClips = new( model.AnimationNames, StringComparer.OrdinalIgnoreCase );
		AnimationData = model.GetData<Titanfall2ActorAnimationData>();
		_lastPosition = npc.WorldPosition;
		npc.Renderer.UseAnimGraph = false;
		// Keep Agent/seat motion authoritative; the legacy clip supplies the pose only.
		npc.Renderer.Sequence.Blending = true;
		if ( !Application.IsDedicatedServer && !string.IsNullOrEmpty( AnimationData?.Skeleton ) )
		{
			try { LayeredAnimation = new( npc.Renderer, AnimationData ); }
			catch ( Exception error ) { Titanfall2Log.Warning( $"TF2 layered animation unavailable for '{npc.ModelPath}': {error.Message}" ); }
		}
		PlayLocomotion( npc );
	}

	internal void CueAttack( bool melee )
	{
		_attackClip = melee ? ModelLoader.MeleeRole : ModelLoader.FireRole;
		_sinceAttackCue = 0;
		_attackPending = true;
	}

	static float EffectiveReloadSeconds( Titanfall2Npc npc ) =>
		MathF.Max( 0.1f, npc.ReloadSeconds * (npc.GetComponent<Titanfall2TitanCore>()?.ReloadMultiplier ?? 1f) );

	internal void PlayLocomotion( Titanfall2Npc npc )
	{
		// Paired interactions may bind a foreign graph. The actor must not advance it
		// or toggle native playback until that owner has handed the renderer back.
		if ( npc.Seat is { IsTransitioning: true } || LayeredAnimation is { OwnsRenderer: false } ) return;
		if ( _actorClips is null || !npc.Renderer.IsValid() || !npc.Renderer.SceneModel.IsValid() ) return;
		if ( npc.IsInTermination )
		{
			var role = npc.TerminationClipRole;
			if ( !HasClip( role ) ) return;
			var entering = BeginNativeBody( npc );
			if ( entering ) { _attackClip = null; _attackPending = false; }
			PlaySequence( npc, role, looping: false, restart: entering );
			return;
		}

		UpdateAim( npc );
		if ( UpdateBody( npc ) ) LayeredAnimation?.Tick( npc );
	}

	bool UpdateBody( Titanfall2Npc npc )
	{
		// A gameplay action can reserve the body even when the model lacks its clip.
		if ( npc.TryGetMortarBodyPlayback( out var playback ) || npc.TryGetTraversalBodyPlayback( out playback ) )
			return ApplyTimedBody( npc, playback );
		if ( TryPlayTitanAction( npc, out var advanceGraph ) ) return advanceGraph;
		EndNativeBody( npc );
		var drive = npc.Seat is { IsOccupied: true } or { IsCrouched: true } ? npc.Seat : null;
		var velocity = drive is { IsOccupied: true }
			? drive.DriveVelocity
			: (npc.WorldPosition - _lastPosition) / MathF.Max( Time.Delta, 0.001f );
		_lastPosition = npc.WorldPosition;
		if ( drive is not { IsOccupied: true } && npc.NavigationMode == Titanfall2Npc.Navigation.Ground && npc.Agent.IsValid() && npc.Agent.Velocity.LengthSquared > 1 )
			velocity = npc.Agent.Velocity;
		if ( velocity.Length > MathF.Max( 900, npc.MoveSpeed * 5 ) ) velocity = Vector3.Zero;
		_velocity = Vector3.Lerp( _velocity, velocity.WithZ( 0 ), Math.Clamp( Time.Delta * 14, 0, 1 ) );
		var speed = _velocity.Length;
		var local = npc.WorldRotation.Inverse * _velocity;
		var (moving, direction, running) = _locomotionSelector.Evaluate( local, speed,
			ClipSpeed( "tf2_walk_" + _locomotionSelector.Direction, npc.MoveSpeed * 0.65f ),
			ClipSpeed( "tf2_run_" + _locomotionSelector.Direction, npc.MoveSpeed ) );

		if ( LayeredAnimation is not null )
		{
			PlayLayeredLocomotion( npc, speed, local, moving, direction, running, drive );
			return true;
		}
		PlayNativeLocomotion( npc, speed, moving, direction, running, drive );
		return false;
	}

	void PlayNativeLocomotion( Titanfall2Npc npc, float speed, bool moving, string direction, bool running, Titanfall2TitanSeat drive )
	{
		if ( npc.ThrowingGrenade && _actorClips.Contains( ModelLoader.GrenadeRole ) )
		{
			if ( PlaySequence( npc, ModelLoader.GrenadeRole, looping: false ) )
				npc.Renderer.Sequence.PlaybackRate = Math.Clamp( npc.Renderer.Sequence.Duration / MathF.Max( 0.2f, npc.GrenadeWindupSeconds ), 0.35f, 8 );
			return;
		}
		if ( _attackClip == ModelLoader.MeleeRole && _actorClips.Contains( _attackClip ) )
		{
			var same = npc.Renderer.Sequence.Name == _attackClip;
			if ( same && !npc.Renderer.Sequence.IsFinished ) return;
			if ( _sinceAttackCue < 0.22f )
			{
				PlaySequence( npc, _attackClip, looping: false, restart: same );
				npc.Renderer.Sequence.PlaybackRate = npc.Renderer.Sequence.Duration / npc.MeleeActionSeconds;
				return;
			}
			_attackClip = null;
		}
		if ( npc.Reloading && !moving && _actorClips.Contains( ModelLoader.ReloadRole ) )
		{
			if ( PlaySequence( npc, ModelLoader.ReloadRole, looping: false ) )
				npc.Renderer.Sequence.PlaybackRate = Math.Clamp( npc.Renderer.Sequence.Duration / EffectiveReloadSeconds( npc ), 0.35f, 3f );
			return;
		}
		if ( !moving && _attackClip is not null && _actorClips.Contains( _attackClip ) )
		{
			var same = npc.Renderer.Sequence.Name == _attackClip;
			if ( same && !npc.Renderer.Sequence.IsFinished ) return;
			if ( _sinceAttackCue < 0.22f )
			{
				PlaySequence( npc, _attackClip, looping: false, restart: same );
				return;
			}
			_attackClip = null;
		}
		if ( drive is not null && TitanDriveRole( drive, moving, direction, HasClip ) is { } driveRole )
		{
			var phase = ModelLoader.IsLocomotionRole( npc.Renderer.Sequence.Name ) ? npc.Renderer.Sequence.TimeNormalized : 0;
			if ( PlaySequence( npc, driveRole, looping: true ) ) npc.Renderer.Sequence.TimeNormalized = (float)Titanfall2ActorPhaseRules.NormalizePhase( phase );
			npc.Renderer.Sequence.PlaybackRate = ModelLoader.IsLocomotionRole( driveRole ) ? LocomotionRate( speed, driveRole, drive.NominalGaitSpeed ) : 1;
			return;
		}
		if ( moving )
		{
			var walk = "tf2_walk_" + direction;
			var run = "tf2_run_" + direction;
			var clip = running ? run : walk;
			if ( !_actorClips.Contains( clip ) ) clip = _actorClips.Contains( walk ) ? walk : _actorClips.Contains( run ) ? run : ModelLoader.MoveRole;
			var phase = ModelLoader.IsLocomotionRole( npc.Renderer.Sequence.Name ) ? npc.Renderer.Sequence.TimeNormalized : 0;
			if ( PlaySequence( npc, clip, looping: true ) ) npc.Renderer.Sequence.TimeNormalized = (float)Titanfall2ActorPhaseRules.NormalizePhase( phase );
			npc.Renderer.Sequence.PlaybackRate = Math.Clamp( speed / MathF.Max( 1, ClipSpeed( clip, npc.MoveSpeed ) ), 0.2f, 2.2f );
			return;
		}
		PlaySequence( npc, ModelLoader.IdleRole, looping: true );
	}

	float ClipSpeed( string role, float fallback ) => AnimationData?.Clips?.FirstOrDefault( x => x.Role == role ) is { Speed: > 1 } clip ? clip.Speed : fallback;

	bool TryPlayTitanAction( Titanfall2Npc npc, out bool advanceGraph )
	{
		advanceGraph = false;
		var kit = npc.GetComponent<Titanfall2TitanKit>();
		var core = npc.GetComponent<Titanfall2TitanCore>();
		var rearm = Titanfall2RearmPresentation.Sample( kit?.RearmVisualElapsed ?? float.PositiveInfinity, firstPerson: false );
		var aiRole = kit is { AiPhase: not Titanfall2TitanAiPhase.Idle } ? kit.AiAnimationRole : null;
		string burstRole = null;
		var burstCycle = 0f;
		var burstSerial = 0;
		var hasPlayerBurst = rearm.Clip is null && string.IsNullOrEmpty( aiRole )
			&& kit.IsValid() && kit.TrySamplePlayerBurstAction( Time.NowDouble, out burstRole, out burstCycle, out burstSerial );
		var playerRole = rearm.Clip is null && string.IsNullOrEmpty( aiRole ) && !hasPlayerBurst ? PlayerTitanActionRole( kit, core ) : null;
		var role = rearm.Clip ?? aiRole ?? burstRole ?? playerRole;
		if ( string.IsNullOrEmpty( role ) || !HasClip( role ) )
		{
			LayeredAnimation?.ClearActionOverlay();
			return false;
		}
		var restart = hasPlayerBurst
			? _playerBurstActionSerial != burstSerial
			: playerRole is null && _titanActionSerial != (kit?.AiActionSerial ?? 0);
		if ( hasPlayerBurst ) _playerBurstActionSerial = burstSerial;
		else if ( kit.IsValid() ) _titanActionSerial = kit.AiActionSerial;
		var cycle = rearm.Clip is not null ? rearm.Cycle
			: aiRole is not null ? Math.Clamp( kit.AiActionProgress, 0, 1 )
			: hasPlayerBurst ? burstCycle
			: (float)Titanfall2ActorPhaseRules.NormalizePhase( Time.NowDouble );
		if ( LayeredAnimation is { } layered && layered.Has( role ) )
		{
			EndNativeBody( npc );
			if ( layered.SetActionOverlay( role, cycle, restart ) ) return false;
		}
		LayeredAnimation?.ClearActionOverlay();
		advanceGraph = ApplyTimedBody( npc, new( role, cycle, Loop: playerRole is not null, Restart: restart ),
			keepCombatLayers: kit is not { AiBlocksPrimary: true } && core is not { BlocksPrimary: true } );
		if ( advanceGraph ) _attackPending = false;
		return true;
	}

	static string PlayerTitanActionRole( Titanfall2TitanKit kit, Titanfall2TitanCore core )
	{
		if ( !kit.IsValid() ) return null;
		if ( core is { IsValid: true } && (core.IsCharging || core.IsActive) )
		{
			return kit.Kit switch
			{
				Titanfall2TitanKit.Chassis.Ion => core.IsCharging ? "ai_ion_core_prepare" : "ai_ion_core",
				Titanfall2TitanKit.Chassis.Tone => core.IsCharging ? "ai_tone_core_prepare" : "ai_tone_core",
				Titanfall2TitanKit.Chassis.Northstar => "ai_northstar_core",
				Titanfall2TitanKit.Chassis.Scorch => "ai_scorch_core",
				_ => null
			};
		}
		if ( kit.Kit == Titanfall2TitanKit.Chassis.Northstar && kit.IsHovering ) return "ai_northstar_utility";
		if ( kit.GuardRemaining <= 0f ) return null;
		return kit.Kit switch
		{
			Titanfall2TitanKit.Chassis.Ion => "ai_ion_defense",
			Titanfall2TitanKit.Chassis.Scorch => "ai_scorch_defense",
			Titanfall2TitanKit.Chassis.Ronin when kit.RoninBlocking => "ai_ronin_defense",
			Titanfall2TitanKit.Chassis.Legion when kit.GunShieldHealth > 0f => "ai_legion_defense",
			_ => null
		};
	}

	bool ApplyTimedBody( Titanfall2Npc npc, Titanfall2NpcBodyPlayback playback, bool keepCombatLayers = false )
	{
		if ( !HasClip( playback.Role ) ) return false;
		_turnReferenceYaw = null;
		var elapsed = float.IsFinite( playback.Cycle ) ? MathF.Max( 0, playback.Cycle ) : 0;
		var graphCycle = playback.Loop ? elapsed : Math.Clamp( elapsed, 0, 1 );
		if ( LayeredAnimation is { } layered && layered.Has( playback.Role ) )
		{
			EndNativeBody( npc );
			if ( !keepCombatLayers ) layered.ClearOverlays();
			else
			{
				if ( _attackPending && _attackClip == ModelLoader.FireRole && !npc.Reloading ) layered.Fire( restart: true );
				layered.Reload( npc.Reloading, EffectiveReloadSeconds( npc ) );
			}
			layered.Play( playback.Role, loop: playback.Loop, restart: playback.Restart );
			layered.SetCycle( graphCycle );
			return true;
		}

		// A native-only clip must actually own the renderer, rather than seek an
		// unrelated AG2 pose. Retain the actor graph for the handoff back.
		var entering = BeginNativeBody( npc );
		PlaySequence( npc, playback.Role, playback.Loop, restart: entering || playback.Restart );
		npc.Renderer.Sequence.PlaybackRate = 0;
		npc.Renderer.Sequence.TimeNormalized = playback.Loop ? (float)Titanfall2ActorPhaseRules.NormalizePhase( elapsed ) : graphCycle;
		return false;
	}

	bool BeginNativeBody( Titanfall2Npc npc )
	{
		if ( _usingNativeBody ) return false;
		_usingNativeBody = true;
		_turnReferenceYaw = null;
		npc.Renderer.UseAnimGraph = false;
		return true;
	}

	void EndNativeBody( Titanfall2Npc npc )
	{
		if ( !_usingNativeBody ) return;
		_usingNativeBody = false;
		_lastPosition = npc.WorldPosition;
		_velocity = Vector3.Zero;
		if ( LayeredAnimation is not { } layered ) return;
		layered.ResetAfterNativeBody();
		npc.Renderer.Sequence.PlaybackRate = 1;
		npc.Renderer.UseAnimGraph = true;
	}

	void PlayLayeredLocomotion( Titanfall2Npc npc, float speed, Vector3 local, bool moving, string direction, bool running, Titanfall2TitanSeat drive )
	{
		var animation = LayeredAnimation;
		var reloadSeconds = EffectiveReloadSeconds( npc );
		if ( moving || npc.Reloading || npc.ThrowingGrenade || _attackPending || npc.IsAirborne ) _turnReferenceYaw = null;
		if ( npc.ThrowingGrenade && animation.Has( ModelLoader.GrenadeRole ) )
		{
			animation.ClearOverlays();
			animation.Play( ModelLoader.GrenadeRole, animation.Duration( ModelLoader.GrenadeRole ) / MathF.Max( 0.2f, npc.GrenadeWindupSeconds ) );
		}
		else if ( _attackPending && _attackClip == ModelLoader.MeleeRole && animation.Has( _attackClip ) )
		{
			animation.ClearOverlays();
			animation.Play( _attackClip, animation.Duration( _attackClip ) / npc.MeleeActionSeconds, restart: true );
			_attackPending = false;
		}
		else if ( animation.Current != ModelLoader.MeleeRole || animation.Finished )
		{
			var role = ModelLoader.IdleRole;
			var authoredSpeed = 0f;
			if ( drive is not null && TitanDriveRole( drive, moving, direction, animation.Has ) is { } driveRole ) role = driveRole;
			else if ( moving )
			{
				if ( !animation.TrySelectMovement( local, running, out role, out authoredSpeed ) )
				{
					var walk = "tf2_walk_" + direction;
					var run = "tf2_run_" + direction;
					role = running ? run : walk;
					if ( !animation.Has( role ) ) role = animation.Has( walk ) ? walk : animation.Has( run ) ? run : ModelLoader.MoveRole;
				}
			}
			else if ( !npc.Reloading && !_attackPending && !npc.IsAirborne && TrySelectTurn( npc.WorldRotation.Yaw(), animation ) is { } turn ) role = turn;
			if ( !animation.HasUpperMask && npc.Reloading && animation.Has( ModelLoader.ReloadRole ) )
				animation.Play( ModelLoader.ReloadRole, animation.Duration( ModelLoader.ReloadRole ) / reloadSeconds );
			else if ( !animation.HasUpperMask && _attackPending && animation.Has( _attackClip ) )
				animation.Play( _attackClip, restart: true );
			else if ( animation.HasUpperMask || animation.Current != ModelLoader.FireRole || animation.Finished )
				animation.Play( role, moving && role != ModelLoader.TitanDriveCrouchIdle ? LocomotionRate( speed, role, drive?.NominalGaitSpeed ?? npc.MoveSpeed, authoredSpeed ) : 1,
					loop: !ModelLoader.IsGruntTurnRole( role ) );
			if ( _attackPending && _attackClip == ModelLoader.FireRole && !npc.Reloading ) animation.Fire( restart: true );
			animation.Reload( npc.Reloading, reloadSeconds );
			_attackPending = false;
		}
	}

	float LocomotionRate( float speed, string role, float fallbackSpeed, float authoredSpeed = 0 ) =>
		Math.Clamp( speed / MathF.Max( 1, authoredSpeed > 1 ? authoredSpeed : ClipSpeed( role, fallbackSpeed ) ), 0.2f, 2.2f );

	static string TitanDriveRole( Titanfall2TitanSeat seat, bool moving, string direction, Func<string, bool> has )
	{
		if ( seat.IsCrouched )
		{
			var crouchWalk = ModelLoader.TitanDriveCrouchWalkPrefix + direction;
			if ( moving && has( crouchWalk ) ) return crouchWalk;
			if ( has( ModelLoader.TitanDriveCrouchIdle ) ) return ModelLoader.TitanDriveCrouchIdle;
		}
		if ( !moving ) return null;
		if ( seat.IsSprinting && has( ModelLoader.TitanDriveSprint ) ) return ModelLoader.TitanDriveSprint;
		var walk = ModelLoader.TitanDriveWalkPrefix + direction;
		return has( walk ) ? walk : null;
	}

	string TrySelectTurn( float yaw, Titanfall2ActorAnimationPlayer animation )
	{
		if ( !animation.Has( ModelLoader.GruntTurnLeft ) || !animation.Has( ModelLoader.GruntTurnRight ) ) return null;
		if ( ModelLoader.IsGruntTurnRole( animation.Current ) && !animation.Finished ) return animation.Current;
		var difference = Angles.NormalizeAngle( yaw - (_turnReferenceYaw ?? yaw) );
		_turnReferenceYaw ??= yaw;
		var role = Titanfall2GruntPresentationRules.TurnRole( difference );
		if ( role is null ) return null;
		_turnReferenceYaw = yaw;
		return animation.Has( role ) ? role : (difference > 0 ? ModelLoader.GruntTurnLeft : ModelLoader.GruntTurnRight);
	}

	internal void Release()
	{
		LayeredAnimation?.Dispose();
		LayeredAnimation = null;
		_usingNativeBody = false;
		_turnReferenceYaw = null;
	}

	internal void PlayDeath( Titanfall2Npc npc )
	{
		Release();
		if ( npc.Renderer.IsValid() && (npc.Renderer.UseAnimGraph || npc.Renderer.Animation.Graph is not null) )
		{
			// Detach a foreign interaction graph without disposing it. Its own track
			// will dispose it, but must not restore a previous graph to a dead actor.
			npc.Renderer.Animation.Graph = null;
			npc.Renderer.UseAnimGraph = false;
		}
		PlaySequence( npc, ModelLoader.DeathRole, looping: false );
	}

	bool PlaySequence( Titanfall2Npc npc, string name, bool looping, bool restart = false )
	{
		if ( _actorClips?.Contains( name ) != true || !npc.Renderer.IsValid() || !npc.Renderer.SceneModel.IsValid() ) return false;
		var seq = npc.Renderer.Sequence;
		if ( !restart && seq.Name == name ) return false;
		seq.PlaybackRate = 1;
		seq.Name = name;
		seq.Looping = looping;
		seq.Time = 0;
		return true;
	}
}
