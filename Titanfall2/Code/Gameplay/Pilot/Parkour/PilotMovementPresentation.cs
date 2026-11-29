/// <summary>Shared local presentation for the two movement adapters; owns only its effects/audio.</summary>
internal sealed class Titanfall2PilotMovementPresentation( Component owner )
{
	GameObject _audioRoot;
	GameObject _effect;
	Titanfall2SoundEventEmitter _loop;
	bool _active;
	bool _firstPerson;
	bool _hover;
	string _ident;

	internal void Update( bool active, string ident, PlayerController player, bool hover )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer ) return;
		var first = !player.IsProxy && !player.ThirdPerson && player.UseCameraControls
			&& player.Scene.Camera is { IsValid: true, Active: true } camera && !camera.RenderExcludeTags.Has( "firstperson" );
		if ( !active ) { Stop(); return; }
		if ( !_active || first != _firstPerson || hover != _hover || ident != _ident )
		{
			var perspectiveSwitch = _active && hover == _hover && ident == _ident;
			Stop( playEndSound: !perspectiveSwitch );
			_active = true; _firstPerson = first; _hover = hover; _ident = ident;
			if ( !perspectiveSwitch )
			{
				var start = hover ? (first ? "Boost_Hover_Start_1P" : "Boost_Hover_Start_3P")
					: first ? "player_zipline_attach" : "3p_zipline_attach";
				Titanfall2SoundEventEmitter.OneShot( owner.Scene, ident, start, owner.WorldPosition, first );
			}
			_audioRoot = new GameObject( owner.GameObject, false, "Pilot movement audio" );
			_audioRoot.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_loop = _audioRoot.AddComponent<Titanfall2SoundEventEmitter>();
			var sound = hover ? (first ? "Boost_Hover_Body_1P" : "Boost_Hover_Body_3P")
				: first ? "player_zipline_loop" : "3p_zipline_loop";
			if ( !_loop.Play( ident, sound, first, owner.WorldPosition, sustain: true ) )
				Titanfall2Log.Warning( $"Pilot movement sound '{sound}' is unavailable." );
			_audioRoot.Enabled = true;
			// Hover jets are a third-person body effect. Zipline sparks originate at the hand.
			if ( !hover || !first ) _effect = Titanfall2PilotTacticalEffects.Spawn( owner.Scene, ident,
				hover ? "P_team_jet_hover_HLD" : "P_Zipline_hld_1", owner.WorldPosition );
		}
		if ( _effect.IsValid() ) _effect.WorldPosition = owner.WorldPosition + Vector3.Up * (hover ? 36f : Titanfall2PilotZiplineRules.HandHeight);
	}

	internal void Stop( bool playEndSound = true )
	{
		if ( playEndSound && _active && owner.Scene.IsValid() && !Application.IsHeadless && !Application.IsDedicatedServer )
		{
			var sound = _hover ? (_firstPerson ? "Boost_Hover_End_1P" : "Boost_Hover_End_3P")
				: _firstPerson ? "player_zipline_detach" : "3p_zipline_detach";
			Titanfall2SoundEventEmitter.OneShot( owner.Scene, _ident, sound, owner.WorldPosition, _firstPerson );
		}
		_loop?.StopAll();
		if ( _audioRoot.IsValid() ) _audioRoot.Destroy();
		if ( _effect.IsValid() ) _effect.Destroy();
		_audioRoot = null; _effect = null; _loop = null; _active = false;
	}
}
