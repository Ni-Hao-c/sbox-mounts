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
		if ( !float.IsFinite( evt.Cycle ) || evt.Cycle is < 0 or > 1 || string.IsNullOrWhiteSpace( evt.Options ) ) return false;
		if ( evt.Name == "AE_SV_VSCRIPT_CALLBACK" && evt.Options == "play_startup_sound" )
		{
			cue = new( Titanfall2InteractionAudioKind.Startup, evt.Options );
			return true;
		}
		var kind = evt.Name switch
		{
			"AE_CL_PLAYSOUND" => Titanfall2InteractionAudioKind.Sound,
			"AE_CL_PLAYSOUND_FOR_TYPE" => Titanfall2InteractionAudioKind.TypedSound,
			_ => (Titanfall2InteractionAudioKind?)null
		};
		if ( kind is null ) return false;
		var name = evt.Options.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).FirstOrDefault();
		if ( string.IsNullOrWhiteSpace( name ) ) return false;
		cue = new( kind.Value, name );
		return true;
	}

	internal static bool TryResolveSound( Titanfall2InteractionAudioCue cue, string soundType, out string sound )
	{
		sound = null;
		if ( cue.Kind == Titanfall2InteractionAudioKind.Sound ) { sound = cue.Name; return true; }
		if ( cue.Kind != Titanfall2InteractionAudioKind.TypedSound || string.IsNullOrWhiteSpace( soundType ) ) return false;
		// AE_CL_PLAYSOUND_FOR_TYPE formats the authored footstep_type and option as "%s.%s".
		sound = (soundType + "." + cue.Name).Replace( '.', '_' );
		return true;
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
