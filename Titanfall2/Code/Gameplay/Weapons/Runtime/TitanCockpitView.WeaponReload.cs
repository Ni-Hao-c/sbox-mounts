public sealed partial class Titanfall2TitanCockpitView
{
	readonly Dictionary<string, Titanfall2PilotViewData.ClipEvent[]> _weaponReloadEvents = new( StringComparer.OrdinalIgnoreCase );
	readonly List<GameObject> _weaponReloadParticles = [];
	Titanfall2Mount _weaponReloadMount;
	Titanfall2WeaponPrewarmRequest _weaponReloadPrewarm;
	int _weaponReloadSerial;
	float _weaponReloadEventCursor;
	string _weaponReloadClip;
	string _weaponReloadBodyGroup;
	int _weaponReloadShown;
	int _weaponReloadHidden;

	void LoadWeaponReloadPresentation( Model model, Titanfall2Npc actor )
	{
		if ( model.GetData<Titanfall2PilotViewData>()?.Events is { Length: > 0 } events )
		{
			foreach ( var group in events.Where( e => e.Clip is Titanfall2PilotViewModel.Reload or Titanfall2PilotViewModel.EmptyReload )
				.GroupBy( e => e.Clip ) )
				_weaponReloadEvents[group.Key] = group.OrderBy( e => e.Cycle ).ToArray();
		}

		if ( _weaponReloadEvents.Count == 0 || Sandbox.Mounting.Directory.Get( actor.MountIdent ) is not Titanfall2Mount mount ) return;
		_weaponReloadMount = mount;
		var items = new List<Titanfall2WeaponPrewarmItem>();
		foreach ( var evt in _weaponReloadEvents.Values.SelectMany( clip => clip ) )
		{
			if ( evt.Kind == Titanfall2PilotViewData.EventKind.Sound )
				items.Add( new( Titanfall2WeaponPrewarmKind.Event, evt.Options ) );
			else if ( evt.Kind == Titanfall2PilotViewData.EventKind.CreateParticle && TryReadReloadParticle( evt.Options, out var name, out _ ) )
				items.Add( new( Titanfall2WeaponPrewarmKind.Particle, name ) );
		}
		if ( items.Count > 0 ) _weaponReloadPrewarm = mount.QueueWeaponPrewarm( items );
	}

	void BindWeaponReloadBodyGroup( in Titanfall2WeaponPresentation weapon )
	{
		_weaponReloadBodyGroup = null;
		var name = weapon.ReloadClipBodyGroup;
		var groups = _weaponRenderer.Model.GetData<Titanfall2ModelData>()?.BodyGroups;
		if ( !string.IsNullOrWhiteSpace( name ) && groups?.FirstOrDefault( g => string.Equals( g.Name, name, StringComparison.OrdinalIgnoreCase ) ) is { } bodyGroup
			&& weapon.ReloadClipShown >= 0 && weapon.ReloadClipShown < bodyGroup.Choices.Length
			&& weapon.ReloadClipHidden >= 0 && weapon.ReloadClipHidden < bodyGroup.Choices.Length )
		{
			_weaponReloadBodyGroup = bodyGroup.Name;
			_weaponReloadShown = weapon.ReloadClipShown;
			_weaponReloadHidden = weapon.ReloadClipHidden;
			SetWeaponReloadClipVisible( true );
		}
	}

	void TickWeaponReloadPresentation( Titanfall2Npc actor, in Titanfall2TitanReloadState reload )
	{
		if ( !reload.IsValid ) return;
		var now = Time.NowDouble;
		var progress = reload.ProgressAt( now );
		if ( _weaponReloadSerial != reload.Serial )
		{
			StopWeaponReloadPresentation();
			_weaponReloadSerial = reload.Serial;
			_weaponReloadClip = Titanfall2TitanReloadRules.SelectClip( _weaponClips, reload.StartedEmpty );
			if ( _weaponReloadClip is null ) return;
			BindWeaponReloadBodyGroup( actor.WeaponPresentation );
			PlayWeaponClip( _weaponReloadClip, restart: true );
			if ( _weaponAnimation is null )
			{
				_weaponRenderer.Sequence.Blending = false;
				var clipDuration = _weaponRenderer.Sequence.Duration;
				_weaponRenderer.Sequence.PlaybackRate = clipDuration > 0.01f
					? clipDuration / MathF.Max( 0.05f, reload.Duration )
					: 1f;
			}
			_weaponReloadEventCursor = Titanfall2TitanReloadRules.InitialEventCursor( reload, now );
		}
		if ( _weaponReloadClip is null ) return;

		// Use the same clock as the host/HUD rather than letting a shortened or late reload finish
		// on a different frame. Direct sampling also covers very fast core/preset reloads.
		var cycle = MathF.Max( progress, _weaponReloadEventCursor );
		if ( _weaponAnimation is not null && _weaponAnimation.SeekAction( _weaponReloadClip, cycle ) )
		{
		}
		else if ( MathF.Abs( _weaponRenderer.Sequence.TimeNormalized - cycle ) > 0.04f )
		{
			_weaponRenderer.Sequence.TimeNormalized = cycle;
		}
		if ( _weaponReloadEvents.TryGetValue( _weaponReloadClip, out var events ) )
		{
			// Reconstruct persistent visibility even on a late join. Transient cues only fire on
			// a new crossing, so neither seeking nor a paused frame replays sounds/particles.
			var visible = true;
			foreach ( var evt in events )
			{
				if ( evt.Cycle > cycle ) break;
				switch ( evt.Kind )
				{
					case Titanfall2PilotViewData.EventKind.HideClip: visible = false; break;
					case Titanfall2PilotViewData.EventKind.ShowClip: visible = true; break;
					default:
						if ( evt.Cycle > _weaponReloadEventCursor ) DispatchWeaponReloadCue( actor, evt );
						break;
				}
			}
			SetWeaponReloadClipVisible( visible );
		}
		_weaponReloadEventCursor = cycle;
	}

	void FlushWeaponReloadEvents( Titanfall2Npc actor )
	{
		if ( _weaponReloadClip is null || !_weaponReloadEvents.TryGetValue( _weaponReloadClip, out var events ) ) return;
		foreach ( var evt in events )
		{
			if ( evt.Cycle > _weaponReloadEventCursor
				&& evt.Kind is not (Titanfall2PilotViewData.EventKind.HideClip or Titanfall2PilotViewData.EventKind.ShowClip) )
				DispatchWeaponReloadCue( actor, evt );
		}
		_weaponReloadEventCursor = 1f;
	}

	void DispatchWeaponReloadCue( Titanfall2Npc actor, Titanfall2PilotViewData.ClipEvent evt )
	{
		switch ( evt.Kind )
		{
			case Titanfall2PilotViewData.EventKind.Sound:
				Titanfall2GameplayVisuals.PlayViewSound( Scene, actor.MountIdent, evt.Options, Scene.Camera?.WorldPosition ?? actor.WorldPosition );
				break;
			case Titanfall2PilotViewData.EventKind.CreateParticle:
				if ( !TryReadReloadParticle( evt.Options, out var effect, out var attachment ) ) break;
				_pendingWeaponStateParticles.Add( (effect, attachment, IsReload: true) );
				break;
			case Titanfall2PilotViewData.EventKind.StopParticle:
				var name = evt.Options?.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).FirstOrDefault();
				if ( string.IsNullOrEmpty( name ) ) break;
				_pendingWeaponStateParticles.RemoveAll( p => p.IsReload && p.Effect.Equals( name, StringComparison.OrdinalIgnoreCase ) );
				foreach ( var active in _weaponReloadParticles )
					if ( active.IsValid() && active.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ) active.Destroy();
				_weaponReloadParticles.RemoveAll( p => !p.IsValid() );
				break;
		}
	}

	static bool TryReadReloadParticle( string options, out string name, out string attachment )
	{
		name = attachment = null;
		var parts = options.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		if ( parts.Length != 3 || parts[1] != "follow_attachment" ) return false;
		name = parts[0];
		attachment = parts[2];
		return true;
	}

	void SetWeaponReloadClipVisible( bool visible )
	{
		if ( _weaponReloadBodyGroup is null || !_weaponRenderer.IsValid() ) return;
		var choice = visible ? _weaponReloadShown : _weaponReloadHidden;
		if ( _weaponRenderer.GetBodyGroup( _weaponReloadBodyGroup ) != choice )
			_weaponRenderer.SetBodyGroup( _weaponReloadBodyGroup, choice );
	}

	void StopWeaponReloadPresentation()
	{
		if ( _weaponAnimation is null && _weaponRenderer.IsValid() )
			_weaponRenderer.Sequence.Blending = true;
		SetWeaponReloadClipVisible( true );
		_pendingWeaponStateParticles.RemoveAll( p => p.IsReload );
		foreach ( var particle in _weaponReloadParticles ) if ( particle.IsValid() ) particle.Destroy();
		_weaponReloadParticles.Clear();
		_weaponReloadSerial = 0;
		_weaponReloadClip = null;
	}

	void ClearWeaponReloadPresentation()
	{
		StopWeaponReloadPresentation();
		_weaponReloadEvents.Clear();
		_weaponReloadBodyGroup = null;
		_weaponReloadMount = null;
		_weaponReloadPrewarm = null;
	}
}
