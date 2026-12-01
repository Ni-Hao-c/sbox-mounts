using Titanfall2.Formats;

internal enum Titanfall2ActorEventKind
{
	FootContact,
	Sound,
	HideClip,
	ShowClip
}

/// <summary>Pure deterministic rules for filtering and stepping retail TF2 MDL53 actor presentation events.</summary>
internal static class Titanfall2ActorEventRules
{
	internal static bool IsFootContact( string name ) =>
		name is "AE_FOOTSTEP_L" or "AE_FOOTSTEP_R" or "AE_GROUND_CONTACT_L" or "AE_GROUND_CONTACT_R";

	internal static bool ShouldRegisterRole( string role ) =>
		!string.IsNullOrEmpty( role )
		&& role is not (ModelLoader.FireRole or ModelLoader.FlinchRole or ModelLoader.MortarAttackRole)
		&& !ModelLoader.IsTitanActionRole( role );

	internal static bool TryClassify( Titanfall2Mdl53Reader.EventInfo evt, out Titanfall2ActorEventKind kind, out string soundName )
	{
		kind = default;
		soundName = null;
		if ( !float.IsFinite( evt.Cycle ) || evt.Cycle is < 0 or > 1 || string.IsNullOrWhiteSpace( evt.Name ) )
			return false;

		if ( IsFootContact( evt.Name ) )
		{
			kind = Titanfall2ActorEventKind.FootContact;
			return true;
		}

		if ( evt.Name.Equals( "AE_WPN_CLIPBODYGROUP_HIDE", StringComparison.OrdinalIgnoreCase ) )
		{
			kind = Titanfall2ActorEventKind.HideClip;
			return true;
		}

		if ( evt.Name.Equals( "AE_WPN_CLIPBODYGROUP_SHOW", StringComparison.OrdinalIgnoreCase ) )
		{
			kind = Titanfall2ActorEventKind.ShowClip;
			return true;
		}

		if ( evt.Name.StartsWith( "AE_CL_PLAYSOUND", StringComparison.OrdinalIgnoreCase )
			&& !string.IsNullOrWhiteSpace( evt.Options ) )
		{
			var token = evt.Options.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).FirstOrDefault();
			if ( string.IsNullOrWhiteSpace( token ) ) return false;
			kind = Titanfall2ActorEventKind.Sound;
			soundName = token;
			return true;
		}

		return false;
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
		if ( channel.Clip is null || !_presentationEvents.TryGetValue( channel.Clip, out var events )
			|| (npc is null && PresentationEvent is null) )
			return;
		Titanfall2ActorEventRules.VisitEvents( events, from, to, channel.Loop, evt =>
		{
			PresentationEvent?.Invoke( evt );
			if ( npc is not null ) PlayPresentationEvent( npc, channel, evt );
		} );
	}

	void PlayPresentationEvent( Titanfall2Npc npc, Channel channel, Titanfall2Mdl53Reader.EventInfo evt )
	{
		if ( Application.IsDedicatedServer || Application.IsHeadless ) return;
		if ( !Titanfall2ActorEventRules.TryClassify( evt, out var kind, out var soundName ) ) return;

		if ( kind is Titanfall2ActorEventKind.HideClip or Titanfall2ActorEventKind.ShowClip )
		{
			var isReload = channel == _reload || (channel == _body && string.Equals( channel.Clip, ModelLoader.ReloadRole, StringComparison.OrdinalIgnoreCase ));
			if ( !isReload ) return;
			SetReloadClipVisible( npc, visible: kind == Titanfall2ActorEventKind.ShowClip );
			return;
		}

		var maxDistance = npc.IsTitan ? TitanAudibleDistance : InfantryAudibleDistance;
		if ( npc.Scene.Camera is { } camera && camera.WorldPosition.DistanceSquared( npc.WorldPosition ) > maxDistance * maxDistance )
			return;

		if ( kind == Titanfall2ActorEventKind.Sound )
		{
			if ( npc.Seat is { IsValid: true, LocalPilot: { ThirdPerson: false } } ) return;
			Titanfall2GameplayVisuals.PlayFireSound( npc.Scene, npc.MountIdent, soundName, npc.WorldPosition );
			return;
		}

		if ( npc.IsAirborne ) return;
		PlayFootContact( npc, evt.Name );
	}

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
