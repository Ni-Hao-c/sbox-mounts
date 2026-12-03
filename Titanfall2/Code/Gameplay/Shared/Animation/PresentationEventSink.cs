using Titanfall2.Formats;

/// <summary>
/// Reusable client-side presentation executor for decoded MDL53 animation events.
/// Owns stoppable audio, attachment-bound PCF particles, and control-point followers with bounded caps.
/// </summary>
internal sealed class Titanfall2PresentationEventSink : IDisposable
{
	internal readonly record struct Context(
		GameObject Owner,
		SkinnedModelRenderer Renderer,
		string MountIdent,
		string SoundType,
		bool FirstPerson,
		float MaxAudibleDistance,
		int MaxActiveParticles,
		float DefaultParticleLifetime,
		Action<bool> SetClipVisible = null,
		Action<string> OnFootContact = null,
		Action<string> OnClientVScript = null );

	readonly List<GameObject> _particles = [];
	Titanfall2SoundEventEmitter _audio;

	internal void Execute( in Context ctx, in Titanfall2DecodedAnimEvent evt )
	{
		if ( Application.IsDedicatedServer || Application.IsHeadless ) return;

		switch ( evt.Kind )
		{
			case Titanfall2AnimEventKind.HideClip:
				ctx.SetClipVisible?.Invoke( false );
				return;

			case Titanfall2AnimEventKind.ShowClip:
				ctx.SetClipVisible?.Invoke( true );
				return;

			case Titanfall2AnimEventKind.StopSound:
				if ( _audio.IsValid() ) _audio.StopByName( evt.PrimaryToken );
				return;

			case Titanfall2AnimEventKind.StopParticle:
				StopParticleByName( evt.PrimaryToken );
				return;

			case Titanfall2AnimEventKind.ClientVScript:
				ctx.OnClientVScript?.Invoke( evt.PrimaryToken );
				return;
		}

		if ( !WithinDistance( ctx ) ) return;

		switch ( evt.Kind )
		{
			case Titanfall2AnimEventKind.Sound:
				PlaySound( ctx, evt.PrimaryToken );
				return;

			case Titanfall2AnimEventKind.TypedSound:
				if ( Titanfall2AnimEventCodec.TryResolveTypedSound( evt.PrimaryToken, ctx.SoundType, out var resolved ) )
					PlaySound( ctx, resolved );
				return;

			case Titanfall2AnimEventKind.FootContact:
				ctx.OnFootContact?.Invoke( evt.PrimaryToken );
				return;

			case Titanfall2AnimEventKind.CreateParticle:
				SpawnParticle( ctx, evt );
				return;

			case Titanfall2AnimEventKind.AddParticleControlPoint:
				BindParticleControlPoint( ctx, evt );
				return;
		}
	}

	static bool WithinDistance( in Context ctx )
	{
		if ( ctx.FirstPerson || ctx.MaxAudibleDistance <= 0f || !ctx.Owner.IsValid() ) return true;
		var camera = ctx.Owner.Scene?.Camera;
		if ( !camera.IsValid() ) return true;
		return camera.WorldPosition.DistanceSquared( ctx.Owner.WorldPosition ) <= ctx.MaxAudibleDistance * ctx.MaxAudibleDistance;
	}

	void PlaySound( in Context ctx, string soundName )
	{
		if ( string.IsNullOrWhiteSpace( soundName ) || string.IsNullOrWhiteSpace( ctx.MountIdent ) || !ctx.Owner.IsValid() ) return;
		var emitter = EnsureAudio( ctx.Owner );
		if ( !emitter.IsValid() ) return;
		var pos = ctx.FirstPerson && ctx.Owner.Scene?.Camera is { IsValid: true } cam
			? cam.WorldPosition : ctx.Owner.WorldPosition;
		emitter.Play( ctx.MountIdent, soundName, ctx.FirstPerson, pos );
	}

	void SpawnParticle( in Context ctx, in Titanfall2DecodedAnimEvent evt )
	{
		if ( !ctx.Renderer.IsValid() || string.IsNullOrWhiteSpace( evt.PrimaryToken ) ) return;
		var isSupportedMode = string.Equals( evt.AttachmentMode, "follow_attachment", StringComparison.OrdinalIgnoreCase )
			|| string.Equals( evt.AttachmentMode, "start_at_attachment", StringComparison.OrdinalIgnoreCase );
		if ( !isSupportedMode || string.IsNullOrWhiteSpace( evt.AttachmentName ) ) return;

		_particles.RemoveAll( static p => !p.IsValid() );
		var cap = ctx.MaxActiveParticles > 0 ? ctx.MaxActiveParticles : 8;
		while ( _particles.Count >= cap )
		{
			if ( _particles[0].IsValid() ) _particles[0].Destroy();
			_particles.RemoveAt( 0 );
		}

		var lifetime = ctx.DefaultParticleLifetime > 0f ? ctx.DefaultParticleLifetime : 15f;
		var particle = Titanfall2WeaponStateEffects.Spawn( ctx.Renderer, ctx.MountIdent, evt.PrimaryToken, evt.AttachmentName, ctx.FirstPerson, lifetime );
		if ( particle.IsValid() ) _particles.Add( particle );
	}

	void StopParticleByName( string effectName )
	{
		if ( string.IsNullOrWhiteSpace( effectName ) ) return;
		for ( var i = _particles.Count - 1; i >= 0; i-- )
		{
			var particle = _particles[i];
			if ( !particle.IsValid() ) { _particles.RemoveAt( i ); continue; }
			if ( !string.Equals( particle.Name, effectName, StringComparison.OrdinalIgnoreCase ) ) continue;
			particle.Destroy();
			_particles.RemoveAt( i );
		}
	}

	void BindParticleControlPoint( in Context ctx, in Titanfall2DecodedAnimEvent evt )
	{
		if ( !ctx.Renderer.IsValid() || !string.Equals( evt.AttachmentMode, "follow_attachment", StringComparison.OrdinalIgnoreCase ) ) return;
		if ( string.IsNullOrWhiteSpace( evt.AttachmentName ) || evt.Index is < 0 or >= 64 ) return;
		var anchor = ctx.Renderer.GetAttachmentObject( evt.AttachmentName );
		if ( !anchor.IsValid() ) return;
		_particles.RemoveAll( static p => !p.IsValid() );
		foreach ( var particle in _particles )
		{
			if ( !string.Equals( particle.Name, evt.PrimaryToken, StringComparison.OrdinalIgnoreCase ) ) continue;
			particle.GetOrAddComponent<Titanfall2WeaponParticleFollow>().Set( evt.Index, anchor );
		}
	}

	Titanfall2SoundEventEmitter EnsureAudio( GameObject owner )
	{
		if ( _audio.IsValid() ) return _audio;
		var go = new GameObject( owner, true, "TF2 Presentation Audio" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_audio = go.AddComponent<Titanfall2SoundEventEmitter>();
		_audio.SetOwner( owner );
		return _audio;
	}

	internal void StopParticles()
	{
		foreach ( var particle in _particles )
			if ( particle.IsValid() ) particle.Destroy();
		_particles.Clear();
	}

	internal void StopAudio()
	{
		if ( !_audio.IsValid() ) { _audio = null; return; }
		_audio.StopAll();
		_audio.GameObject.Destroy();
		_audio = null;
	}

	internal void StopAll()
	{
		StopParticles();
		StopAudio();
	}

	public void Dispose() => StopAll();
}
