/// <summary>Client playback of exact Miles events, preserving simultaneous sound layers.</summary>
[Hide]
public sealed class Titanfall2SoundEventEmitter : Component
{
	const float LateDecodeWindowSeconds = 0.5f;

	sealed class Voice
	{
		internal MilesSoundLayer Layer;
		internal string Source;
		internal string EventName;
		internal string Bank, AuthoredEventName;
		internal Titanfall2Mount Mount;
		internal SoundHandle Handle;
		internal TimeSince Age = 0;
		internal TimeSince PlaybackAge;
		internal double SampleDuration;
		internal float Delay, VolumeRandom, PitchRandom, InitialSeek, MixGain;
		internal bool FirstPerson, Sustain, Loop, Started, Stopping;
		internal int Remaining;
	}
	readonly List<Voice> _voices = [];
	readonly MilesSoundSelection _selection = new();
	Vector3 _localPosition;
	float _ammoPercent = 100;
	bool _transient;
	GameObject _owner;
	internal GameObject Owner => _owner ?? GameObject;
	internal void SetOwner( GameObject owner ) => _owner = owner;
	internal bool HasSustain => _voices.Any( voice => voice.Sustain );
	internal int VoiceCount => _voices.Count;
	internal int LoopVoiceCount => _voices.Count( voice => voice.Loop );
	internal Vector3 SourcePosition => GameObject.WorldTransform.PointToWorld( _localPosition );

	internal void SetSource( Vector3 position, float ammoPercent = 100 )
	{
		_localPosition = GameObject.WorldTransform.PointToLocal( position ); _ammoPercent = Math.Clamp( ammoPercent, 0, 100 );
	}

	Vector3 ListenerPosition()
	{
		var listener = Sound.Listener.Position;
		if ( listener.IsFinite && listener != Vector3.Zero ) return listener;
		return Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : SourcePosition;
	}

	MilesSoundContext Context( bool firstPerson ) => new( firstPerson ? 0f : ListenerPosition().Distance( SourcePosition ), _ammoPercent );

	internal bool Play( string mountIdent, string name, bool firstPerson, Vector3 position, bool sustain = false, float ammoPercent = 100, float seekSeconds = 0, float mixGain = 0.65f, Func<string, bool> loopSource = null, Func<string, bool> skipSource = null )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || string.IsNullOrWhiteSpace( name )
			|| Sandbox.Mounting.Directory.Get( mountIdent ?? "titanfall2" ) is not Titanfall2Mount mount ) return false;
		SetSource( position, ammoPercent );
		if ( !mount.TryGetSoundEvent( name, out var definition ) )
		{
			// Some existing NPC voice cues explicitly name a raw source. Accept
			// that exact source only; never run the map soundscape token resolver.
			if ( !mount.HasExactSoundSource( name ) ) return false;
			definition = new( name, [new( new( name, 100, 0, [] ), new( 0, null ), new( 0, null ),
				new( 0, null ), null, 1, 0, 0, 0, 1, 0 )] );
		}
		var context = Context( firstPerson );
		var accepted = false;
		if ( definition.Actions is null )
		{
			foreach ( var layer in definition.Layers ) AddPlay( layer, null, definition.Name );
		}
		else
		{
			foreach ( var action in definition.Actions )
			{
				if ( action is MilesSoundPlayAction play ) AddPlay( play.Layer, play.Bank, play.EventName );
				else if ( action is MilesSoundStopAction stop )
				{
					StopOwnedEvent( mount, stop );
					accepted = true;
				}
				else throw new InvalidDataException( "Unsupported parsed Miles sound action" );
			}
		}
		return accepted;

		void AddPlay( MilesSoundLayer layer, string bank, string eventName )
		{
			// Native +4 is a priority/culling hint; zero does not mute the layer.
			if ( _voices.Count >= 192 ) return;
			var source = _selection.Select( layer.Choice );
			if ( string.IsNullOrEmpty( source ) || skipSource?.Invoke( source ) == true ) return;
			var voice = new Voice { Layer = layer, Source = source, EventName = definition.Name, Bank = bank, AuthoredEventName = eventName,
				Mount = mount, FirstPerson = firstPerson, Sustain = sustain,
				Loop = sustain && (loopSource is null || loopSource( source )),
				Delay = Math.Clamp( (layer.Delay.Evaluate( context, 0, float.MaxValue ) + RandomSigned( layer.DelayRandom )) / 1000f, 0, 10 ),
				VolumeRandom = RandomSigned( layer.VolumeRandom ), PitchRandom = RandomSigned( layer.PitchRandom ),
				Remaining = Math.Clamp( layer.Repeats, 1, 8 ), InitialSeek = float.IsFinite( seekSeconds ) ? MathF.Max( 0, seekSeconds ) : 0,
				MixGain = float.IsFinite( mixGain ) ? Math.Clamp( mixGain, 0f, 4f ) : 0.65f };
			if ( !UpdateVoice( voice ) ) return;
			_voices.Add( voice );
			accepted = true;
		}
	}

	void StopOwnedEvent( Titanfall2Mount mount, MilesSoundStopAction stop )
	{
		foreach ( var emitter in Scene.GetAllComponents<Titanfall2SoundEventEmitter>() )
			if ( emitter.Owner == Owner ) emitter.StopEvent( mount, stop );
	}

	void StopEvent( Titanfall2Mount mount, MilesSoundStopAction stop )
	{
		for ( var i = _voices.Count - 1; i >= 0; i-- )
		{
			var voice = _voices[i];
			if ( voice.Mount != mount || voice.Stopping
				|| !string.Equals( voice.Bank, stop.Bank, StringComparison.OrdinalIgnoreCase )
				|| !string.Equals( voice.AuthoredEventName, stop.EventName, StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !voice.Started || !voice.Handle.IsValid() ) { _voices.RemoveAt( i ); continue; }
			var fadeMilliseconds = stop.FadeOutMilliseconds ?? voice.Layer.FadeOut.Evaluate( Context( voice.FirstPerson ), 0, float.MaxValue );
			voice.Handle.Stop( MathF.Max( 0, fadeMilliseconds ) / 1000f );
			voice.Stopping = true;
		}
	}

	static float RandomSigned( float range ) => (Random.Shared.NextSingle() * 2 - 1) * MathF.Abs( range );
	bool UpdateVoice( Voice voice )
	{
		if ( voice.Stopping ) return voice.Handle.IsValid() && !voice.Handle.Finished;
		if ( voice.Age < voice.Delay ) return true;
		var context = Context( voice.FirstPerson );
		var layer = voice.Layer;
		var volumeDb = Math.Clamp( layer.Volume.Evaluate( context, -96, 24 ), -96, 24 );
		var falloffDb = layer.Distance is not null
			? Math.Clamp( layer.Distance.Evaluate( context.Value( layer.Distance.Controller ) * layer.DistanceScale, -96, 24 ), -96, 24 )
			: 0f;
		var db = volumeDb + voice.VolumeRandom + falloffDb;
		var volume = db <= -94 ? 0 : Math.Clamp( MathF.Pow( 10, Math.Clamp( db, -96, 24 ) / 20f ) * layer.Gain * voice.MixGain, 0, 16 );
		var semitones = Math.Clamp( layer.Pitch.Evaluate( context, -30, 30 ) + voice.PitchRandom, -40, 40 );
		var pitch = layer.PitchRatio * MathF.Pow( 2, semitones / 12f );
		if ( !voice.Started )
		{
			var mono = !voice.FirstPerson;
			if ( !voice.Mount.TryGetCachedOrQueueExactSound( voice.Source, voice.Loop, mono, out var file, out var pending ) )
			{
				// Allow cold unprewarmed sources up to LateDecodeWindowSeconds to finish decoding off the main thread.
				return pending && (voice.Age - voice.Delay) <= LateDecodeWindowSeconds;
			}
			if ( layer.VolumeEnvelope?.Clock == MilesSoundEnvelopeClock.SampleFraction )
			{
				file.Preload();
				voice.SampleDuration = file.Duration;
				if ( voice.SampleDuration <= 0 )
				{
					if ( voice.Age - voice.Delay <= LateDecodeWindowSeconds ) return true;
					Titanfall2Log.Warning( $"Audio envelope requires loaded sample duration: {voice.Source}" );
					return false;
				}
			}
			var fadeIn = Math.Clamp( layer.FadeIn.Evaluate( context, 0, float.MaxValue ) / 1000f, 0f, 10f );
			var initialEnvelope = Titanfall2SoundEnvelopeRules.Evaluate( layer.VolumeEnvelope, voice.InitialSeek, voice.SampleDuration, 0 );
			if ( initialEnvelope.Finished ) return false;
			voice.Handle = Sound.PlayFile( file, volume * initialEnvelope.Gain, pitch, 0, fadeIn );
			voice.PlaybackAge = 0;
			voice.Started = true;
			if ( !voice.Handle.IsValid() ) return false;
			if ( voice.InitialSeek > 0 ) { voice.Handle.Time = voice.InitialSeek; voice.InitialSeek = 0; }
			voice.Handle.ListenLocal = voice.FirstPerson;
			voice.Handle.SpacialBlend = voice.FirstPerson ? 0 : 1;
			if ( layer.Distance is not null )
			{
				// The event already supplies attenuation via its Miles falloff graph.
				voice.Handle.DistanceAttenuation = false;
			}
		}
		if ( !voice.Handle.IsValid() || voice.Handle.Finished )
		{
			if ( !voice.Loop && --voice.Remaining > 0 ) { voice.Started = false; return UpdateVoice( voice ); }
			return false;
		}
		// ListenLocal uses an origin-space listener. A world-space muzzle here
		// would make a local gun pan/attenuate relative to the map's origin.
		var envelope = Titanfall2SoundEnvelopeRules.Evaluate( layer.VolumeEnvelope, voice.Handle.Time, voice.SampleDuration, voice.PlaybackAge );
		if ( envelope.Finished ) return false;
		voice.Handle.Position = voice.FirstPerson ? Vector3.Zero : SourcePosition;
		voice.Handle.Volume = volume * envelope.Gain;
		voice.Handle.Pitch = pitch;
		return true;
	}

	protected override void OnUpdate()
	{
		if ( _owner is not null && (!_owner.IsValid() || !_owner.Active) ) StopAll();
		for ( var i = _voices.Count - 1; i >= 0; i-- )
			if ( !UpdateVoice( _voices[i] ) ) { _voices[i].Handle?.Stop( 0 ); _voices.RemoveAt( i ); }
		if ( _transient && _voices.Count == 0 ) GameObject.Destroy();
	}
	internal void StopByName( string eventName )
	{
		if ( string.IsNullOrWhiteSpace( eventName ) ) return;
		for ( var i = _voices.Count - 1; i >= 0; i-- )
		{
			var voice = _voices[i];
			if ( voice.Stopping ) continue;
			if ( !string.Equals( voice.EventName, eventName, StringComparison.OrdinalIgnoreCase )
				&& !string.Equals( voice.AuthoredEventName, eventName, StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !voice.Started || !voice.Handle.IsValid() ) { _voices.RemoveAt( i ); continue; }
			voice.Handle.Stop( 0.025f );
			voice.Stopping = true;
		}
	}

	internal void StopSustain()
	{
		for ( var i = _voices.Count - 1; i >= 0; i-- )
			if ( _voices[i].Sustain ) { _voices[i].Handle?.Stop( 0.025f ); _voices.RemoveAt( i ); }
	}
	internal void ReleaseWhenFinished()
	{
		_transient = true;
		if ( _voices.Count == 0 ) GameObject.Destroy();
	}

	internal void StopAll()
	{
		foreach ( var voice in _voices )
		{
			voice.Handle?.Stop( 0 );
			if ( voice.Stopping ) voice.Handle?.Dispose();
		}
		_voices.Clear();
	}
	protected override void OnDisabled() => StopAll();
	protected override void OnDestroy() => StopAll();

	internal static bool OneShot( Scene scene, string mount, string name, Vector3 position, bool firstPerson = false, float mixGain = 0.65f )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || !scene.IsValid() || string.IsNullOrWhiteSpace( name ) ) return false;
		var go = new GameObject( scene, false, "TF2 Sound Event" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = position;
		var emitter = go.AddComponent<Titanfall2SoundEventEmitter>();
		emitter._transient = true;
		if ( !emitter.Play( mount, name, firstPerson, position, mixGain: mixGain ) ) { go.Destroy(); return false; }
		go.Enabled = true;
		return true;
	}
}

// Choice modes come from the bank, never from tokens in a source name.
sealed class MilesSoundSelection
{
	sealed class State { internal int Previous = -1; internal HashSet<int> Used = []; }
	readonly Dictionary<MilesSoundChoice, State> _states = [];
	internal string Select( MilesSoundChoice choice )
	{
		if ( choice.Source is not null ) return choice.Source;
		var children = choice.Children;
		if ( children.Length == 0 ) return null;
		if ( !_states.TryGetValue( choice, out var state ) ) _states[choice] = state = new();
		int selected;
		if ( choice.Mode == 2 ) selected = (state.Previous + 1) % children.Length;
		else if ( choice.Mode == 3 )
		{
			if ( state.Used.Count >= children.Length ) state.Used.Clear();
			var available = Enumerable.Range( 0, children.Length ).Where( i => !state.Used.Contains( i ) ).ToArray();
			selected = available[Random.Shared.Next( available.Length )];
			state.Used.Add( selected );
		}
		else
		{
			var total = children.Sum( child => child.Weight );
			var roll = total > 0 ? Random.Shared.Next( total ) : 0;
			selected = 0;
			while ( selected < children.Length - 1 && roll >= children[selected].Weight ) roll -= children[selected++].Weight;
			// Retail mode 1 advances a repeated weighted pick by one (wrapping).
			if ( choice.Mode == 1 && selected == state.Previous ) selected = (selected + 1) % children.Length;
		}
		state.Previous = selected;
		return Select( children[selected] );
	}
}
