using Titanfall2.Formats;

internal enum Titanfall2ActorEventKind
{
	FootContact,
	Sound,
	TypedSound,
	StopSound,
	CreateParticle,
	StopParticle,
	AddParticleControlPoint,
	HideClip,
	ShowClip
}

/// <summary>Pure deterministic rules for filtering and stepping retail TF2 MDL53 actor presentation events.</summary>
internal static class Titanfall2ActorEventRules
{
	internal static bool IsFootContact( string name ) => Titanfall2AnimEventCodec.IsFootContactName( name );

	internal static bool ShouldRegisterRole( string role ) =>
		!string.IsNullOrEmpty( role )
		&& role is not (ModelLoader.FireRole or ModelLoader.FlinchRole or ModelLoader.MortarAttackRole)
		&& !ModelLoader.IsTitanActionRole( role );

	internal static bool TryClassify( Titanfall2Mdl53Reader.EventInfo evt, out Titanfall2ActorEventKind kind, out string soundName )
	{
		kind = default;
		soundName = null;
		if ( !Titanfall2AnimEventCodec.TryDecode( evt, out var decoded ) ) return false;

		switch ( decoded.Kind )
		{
			case Titanfall2AnimEventKind.FootContact:
				kind = Titanfall2ActorEventKind.FootContact;
				return true;
			case Titanfall2AnimEventKind.HideClip:
				kind = Titanfall2ActorEventKind.HideClip;
				return true;
			case Titanfall2AnimEventKind.ShowClip:
				kind = Titanfall2ActorEventKind.ShowClip;
				return true;
			case Titanfall2AnimEventKind.Sound:
				kind = Titanfall2ActorEventKind.Sound;
				soundName = decoded.PrimaryToken;
				return true;
			case Titanfall2AnimEventKind.TypedSound:
				kind = Titanfall2ActorEventKind.TypedSound;
				soundName = decoded.PrimaryToken;
				return true;
			case Titanfall2AnimEventKind.StopSound:
				kind = Titanfall2ActorEventKind.StopSound;
				soundName = decoded.PrimaryToken;
				return true;
			case Titanfall2AnimEventKind.CreateParticle:
				kind = Titanfall2ActorEventKind.CreateParticle;
				soundName = decoded.PrimaryToken;
				return true;
			case Titanfall2AnimEventKind.StopParticle:
				kind = Titanfall2ActorEventKind.StopParticle;
				soundName = decoded.PrimaryToken;
				return true;
			case Titanfall2AnimEventKind.AddParticleControlPoint:
				kind = Titanfall2ActorEventKind.AddParticleControlPoint;
				soundName = decoded.PrimaryToken;
				return true;
			default:
				return false;
		}
	}

	internal static Titanfall2Mdl53Reader.EventInfo[] FilterEvents( Titanfall2Mdl53Reader.EventInfo[] events ) =>
		(events ?? [])
			.Where( e => TryClassify( e, out _, out _ ) )
			.OrderBy( e => e.Cycle )
			.DistinctBy( e => (e.Cycle, e.Name, e.Options) )
			.ToArray();

	internal static void VisitEvents( Titanfall2Mdl53Reader.EventInfo[] events, double from, double to, bool loop,
		Action<Titanfall2Mdl53Reader.EventInfo> visit )
	{
		if ( !double.IsFinite( from ) || !double.IsFinite( to ) || to <= from ) return;
		if ( !loop ) to = Math.Min( to, 1 );
		// Only inspect the latest cycle interval after a gap; never replay minutes of audio.
		else from = Math.Max( from, to - 1 );
		var endLoop = loop ? Math.Floor( to ) : 0;
		var startLoop = loop ? Math.Max( 0, Math.Floor( from ) ) : 0;
		for ( var pass = 0; pass < 2 && startLoop + pass <= endLoop; ++pass )
			foreach ( var evt in events )
			{
				var occurrence = startLoop + pass + evt.Cycle;
				if ( evt.Cycle is >= 0 and <= 1 && occurrence > from && occurrence <= to ) visit( evt );
			}
	}
}

internal sealed partial class Titanfall2ActorAnimationPlayer
{
	const float InfantryAudibleDistance = 2200f;
	const float TitanAudibleDistance = 3600f;

	readonly Dictionary<string, Titanfall2Mdl53Reader.EventInfo[]> _presentationEvents = new( StringComparer.OrdinalIgnoreCase );
	readonly Titanfall2PresentationEventSink _presentationSink = new();
	bool _reloadClipHidden;
	Titanfall2Npc _reloadClipNpc;
	internal event Action<Titanfall2Mdl53Reader.EventInfo> PresentationEvent;

	void InitializePresentationEvents()
	{
		foreach ( var (role, metadata) in _metadata )
		{
			if ( !Titanfall2ActorEventRules.ShouldRegisterRole( role ) || _presentationEvents.ContainsKey( role ) )
				continue;
			var filtered = Titanfall2ActorEventRules.FilterEvents( metadata.Sequence?.Events );
			if ( filtered.Length > 0 ) _presentationEvents[role] = filtered;
		}
	}

	void DispatchChannelEvents( Channel channel, double from, double to, Titanfall2Npc npc )
	{
		var clip = channel.Clip;
		var slot = channel.Slot;
		if ( clip is null || !_presentationEvents.TryGetValue( clip, out var events )
			|| (npc is null && PresentationEvent is null) )
			return;
		var aborted = false;
		Titanfall2ActorEventRules.VisitEvents( events, from, to, channel.Loop, evt =>
		{
			if ( aborted || channel.Clip != clip || channel.Slot != slot ) { aborted = true; return; }
			PresentationEvent?.Invoke( evt );
			if ( channel.Clip != clip || channel.Slot != slot ) { aborted = true; return; }
			if ( npc is not null ) PlayPresentationEvent( npc, channel, evt );
		} );
	}

	void PlayPresentationEvent( Titanfall2Npc npc, Channel channel, Titanfall2Mdl53Reader.EventInfo evt )
	{
		if ( Application.IsDedicatedServer || Application.IsHeadless ) return;
		if ( !Titanfall2AnimEventCodec.TryDecode( evt, out var decoded ) ) return;

		var isReload = channel == _reload || (channel == _body && string.Equals( channel.Clip, ModelLoader.ReloadRole, StringComparison.OrdinalIgnoreCase ));
		var suppressThirdPersonAudio = npc.Seat is { IsValid: true, LocalPilot: { ThirdPerson: false } };
		if ( suppressThirdPersonAudio && decoded.Kind is Titanfall2AnimEventKind.Sound or Titanfall2AnimEventKind.TypedSound )
			return;

		var ctx = new Titanfall2PresentationEventSink.Context(
			Owner: npc.GameObject,
			Renderer: npc.Renderer,
			MountIdent: npc.MountIdent,
			SoundType: npc.AiProfile?.FootstepType,
			FirstPerson: false,
			MaxAudibleDistance: npc.IsTitan ? TitanAudibleDistance : InfantryAudibleDistance,
			MaxActiveParticles: 8,
			DefaultParticleLifetime: 12f,
			SetClipVisible: isReload ? visible => SetReloadClipVisible( npc, visible ) : null,
			OnFootContact: foot => { if ( !npc.IsAirborne ) PlayFootContact( npc, foot ); } );

		_presentationSink.Execute( ctx, decoded );
	}

	void StopPresentationAudio() => _presentationSink.Dispose();

	void PlayFootContact( Titanfall2Npc npc, string eventName )
	{
		var left = eventName.EndsWith( "_L", StringComparison.Ordinal );
		var origin = _renderer.GetAttachment( left ? "foot_L_sole" : "foot_R_sole" )?.Position
			?? _renderer.GetAttachment( left ? "l_foot" : "r_foot" )?.Position
			?? (npc.WorldPosition + Vector3.Up * 8f);
		var hit = Titanfall2CollisionQueries.Run(
			npc.Scene.Trace.Ray( origin + Vector3.Up * 10, origin - Vector3.Up * 16 ).IgnoreGameObjectHierarchy( npc.GameObject )
				.WithoutTags( "npc", "player", "playercontroller", "trigger" ),
			Titanfall2TraceMask.PlayerSolid );
		if ( !hit.Hit || hit.StartedSolid || hit.Surface is not { } surface ) return;
		var sound = left ? surface.SoundCollection.FootLeft : surface.SoundCollection.FootRight;
		if ( sound is not null ) Sound.Play( sound, hit.EndPosition );
	}

	void SetReloadClipVisible( Titanfall2Npc npc, bool visible )
	{
		var group = npc.WeaponPresentation.ReloadClipBodyGroup;
		if ( string.IsNullOrWhiteSpace( group ) || !npc.GunObject.IsValid() ) return;
		var gunRenderer = npc.GunObject.GetComponent<SkinnedModelRenderer>();
		if ( !gunRenderer.IsValid() ) return;
		gunRenderer.SetBodyGroup( group, visible ? npc.WeaponPresentation.ReloadClipShown : npc.WeaponPresentation.ReloadClipHidden );
		_reloadClipHidden = !visible;
		_reloadClipNpc = visible ? null : npc;
	}

	void RestoreReloadClip( Titanfall2Npc npc = null )
	{
		if ( !_reloadClipHidden ) return;
		var target = npc ?? _reloadClipNpc;
		_reloadClipHidden = false;
		_reloadClipNpc = null;
		if ( target is null || !target.IsValid() ) return;
		var group = target.WeaponPresentation.ReloadClipBodyGroup;
		if ( string.IsNullOrWhiteSpace( group ) || !target.GunObject.IsValid() ) return;
		var gunRenderer = target.GunObject.GetComponent<SkinnedModelRenderer>();
		if ( gunRenderer.IsValid() )
			gunRenderer.SetBodyGroup( group, target.WeaponPresentation.ReloadClipShown );
	}
}
