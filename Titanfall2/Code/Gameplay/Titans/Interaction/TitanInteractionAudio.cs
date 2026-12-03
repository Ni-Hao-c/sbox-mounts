using Titanfall2.Formats;

internal enum Titanfall2InteractionAudioKind { Sound, TypedSound, Startup }

internal readonly record struct Titanfall2InteractionAudioCue( Titanfall2InteractionAudioKind Kind, string Name );

internal static class Titanfall2InteractionAudioRules
{
	internal static bool IsBoardingSequence( string sequence ) => sequence is not null
		&& (sequence.StartsWith( "at_mount_", StringComparison.OrdinalIgnoreCase )
			|| sequence.StartsWith( "at_dismount_", StringComparison.OrdinalIgnoreCase ));

	internal static bool TryClassify( Titanfall2Mdl53Reader.EventInfo evt, out Titanfall2InteractionAudioCue cue )
	{
		cue = default;
		if ( !Titanfall2AnimEventCodec.TryDecode( evt, out var decoded ) ) return false;
		if ( decoded.Kind == Titanfall2AnimEventKind.ServerVScript && decoded.PrimaryToken == "play_startup_sound" )
		{
			cue = new( Titanfall2InteractionAudioKind.Startup, decoded.PrimaryToken );
			return true;
		}
		if ( decoded.Kind == Titanfall2AnimEventKind.Sound && evt.Name.Equals( "AE_CL_PLAYSOUND", StringComparison.OrdinalIgnoreCase ) )
		{
			cue = new( Titanfall2InteractionAudioKind.Sound, decoded.PrimaryToken );
			return true;
		}
		if ( decoded.Kind == Titanfall2AnimEventKind.TypedSound )
		{
			cue = new( Titanfall2InteractionAudioKind.TypedSound, decoded.PrimaryToken );
			return true;
		}
		return false;
	}

	internal static bool TryResolveSound( Titanfall2InteractionAudioCue cue, string soundType, out string sound )
	{
		sound = null;
		if ( cue.Kind == Titanfall2InteractionAudioKind.Sound ) { sound = cue.Name; return true; }
		if ( cue.Kind != Titanfall2InteractionAudioKind.TypedSound ) return false;
		return Titanfall2AnimEventCodec.TryResolveTypedSound( cue.Name, soundType, out sound );
	}

	internal static bool IsDriverOnly( string sound ) => sound == "bt_sp_player_1p_dismount";

	internal static bool CanHear( bool localPilot, bool firstPersonTrack, bool pilotBodyTrack, bool hasFirstPersonTrack, bool driverOnly )
	{
		if ( driverOnly ) return localPilot;
		if ( firstPersonTrack ) return localPilot;
		return !pilotBodyTrack || !localPilot || !hasFirstPersonTrack;
	}
}

internal struct Titanfall2InteractionAudioCursor
{
	double _lastCycle;
	bool _started;

	internal void Visit( Titanfall2Mdl53Reader.EventInfo[] events, float elapsed, float duration, Action<Titanfall2Mdl53Reader.EventInfo> visit )
	{
		if ( !float.IsFinite( elapsed ) || !float.IsFinite( duration ) || duration <= 0 ) return;
		var to = Math.Clamp( (double)elapsed / duration, 0, 1 );
		var from = _started ? _lastCycle : -double.Epsilon;
		if ( to <= from ) return;
		_started = true;
		_lastCycle = to;
		foreach ( var evt in events )
			if ( float.IsFinite( evt.Cycle ) && evt.Cycle >= 0 && evt.Cycle <= 1 && evt.Cycle > from && evt.Cycle <= to ) visit( evt );
	}
}

internal sealed partial class Titanfall2TitanInteractionPresentation
{
	PlayerController _audioPilot;
	Titanfall2Npc _audioActor;
	bool _boardingAudio;
	bool _startupPlayed;
	readonly HashSet<string> _audioErrors = new( StringComparer.Ordinal );

	void InitializeAudio( GameObject pilot, string titanSequence )
	{
		_boardingAudio = Titanfall2InteractionAudioRules.IsBoardingSequence( titanSequence );
		_audioPilot = pilot.GetComponent<PlayerController>();
		_audioActor = _titan.GetComponentInParent<Titanfall2Npc>();
	}

	void TickAudio( float elapsed )
	{
		if ( !_boardingAudio || Application.IsHeadless || Application.IsDedicatedServer ) return;
		if ( _audioActor is not { Active: true, TitanCanAct: true, IsInTermination: false }
			|| !Titanfall2PilotBattery.IsPilotAlive( _audioPilot ) ) return;
		var local = _audioPilot is { IsValid: true, IsProxy: false };
		_pilotTrack?.TickAudio( elapsed, evt => PlayAudioEvent( _pilotTrack, evt, local, pilotBody: true, firstPerson: false ) );
		_titanTrack?.TickAudio( elapsed, evt => PlayAudioEvent( _titanTrack, evt, local, pilotBody: false, firstPerson: false ) );
		_firstPersonTrack?.TickAudio( elapsed, evt => PlayAudioEvent( _firstPersonTrack, evt, local, pilotBody: false, firstPerson: true ) );
	}

	void PlayAudioEvent( Track track, Titanfall2Mdl53Reader.EventInfo evt, bool local, bool pilotBody, bool firstPerson )
	{
		if ( !Titanfall2InteractionAudioRules.TryClassify( evt, out var cue ) ) return;
		var driverOnly = cue.Kind == Titanfall2InteractionAudioKind.Startup || Titanfall2InteractionAudioRules.IsDriverOnly( cue.Name );
		if ( !Titanfall2InteractionAudioRules.CanHear( local, firstPerson, pilotBody, HasFirstPersonAnimation, driverOnly ) ) return;
		var sound = cue.Name;
		if ( cue.Kind == Titanfall2InteractionAudioKind.Startup )
		{
			if ( track != _titanTrack || _startupPlayed ) return;
			_startupPlayed = true;
			var kit = _audioActor?.GetComponent<Titanfall2TitanKit>();
			if ( kit is null ) { AudioFailure( "startup sound has no Titan kit" ); return; }
			sound = Titanfall2TitanInteractionAssets.StartupSound( kit.Kit );
		}
		if ( cue.Kind == Titanfall2InteractionAudioKind.TypedSound
			&& !Titanfall2InteractionAudioRules.TryResolveSound( cue, _audioActor.AiProfile?.FootstepType, out sound ) )
		{
			AudioFailure( "typed interaction sound has no authored footstep_type: " + cue.Name );
			return;
		}
		var mount = _audioActor?.MountIdent ?? "titanfall2";
		if ( !track.PlayAudio( mount, sound, firstPerson || driverOnly, _audioActor.GameObject ) ) AudioFailure( "interaction sound unavailable: " + sound );
	}

	void AudioFailure( string message )
	{
		if ( !_audioErrors.Add( message ) ) return;
		_diagnostics.Add( message );
		Titanfall2Log.Warning( message );
	}
}
