using Sandbox.Movement;

/// <summary>Placeable straight rope. Existing map ropes can bind both anchors without moving the player by teleport.</summary>
[Title( "Titanfall 2 Pilot Zipline" ), Group( "Titanfall 2" )]
public sealed class Titanfall2PilotZipline : Component, Component.IPressable
{
	[Property] public Vector3 Start { get; set; } = new( 0, 0, 96 );
	[Property] public Vector3 End { get; set; } = new( 512, 0, 96 );
	[Property] public GameObject StartAnchor { get; set; }
	[Property] public GameObject EndAnchor { get; set; }
	[Property] public bool DrawCable { get; set; } = true;
	[Property] public float AutoDetachDistance { get; set; } = 150f;
	[Property, Hide] public Titanfall2MapRope MapSource { get; set; }
	internal bool IsUsable => Active && (MapSource is null || MapSource is { IsValid: true, Active: true });
	GameObject _visual;
	GameObject _startVisual;
	GameObject _endVisual;
	GameObject _interaction;
	BoxCollider _useCollider;

	public Vector3 WorldStart => StartAnchor.IsValid() ? StartAnchor.WorldPosition : WorldTransform.PointToWorld( Start );
	public Vector3 WorldEnd => EndAnchor.IsValid() ? EndAnchor.WorldPosition : WorldTransform.PointToWorld( End );

	Component.IPressable.Tooltip? Component.IPressable.GetTooltip( Component.IPressable.Event e ) =>
		new( "Zipline", "cable", "E 使用滑索 · 跳跃或蹲下离开" );
	bool Component.IPressable.CanPress( Component.IPressable.Event e ) =>
		e.Source is PlayerController player && CanUse( player );
	bool CanUse( PlayerController player ) => IsUsable && player is { IsValid: true, Active: true }
		&& player.GameObject.GetComponent<Titanfall2PilotParkour>() is { Equipped: true }
		&& player.GameObject.GetComponent<Titanfall2PilotTactical>() is not { IsGrappling: true }
		&& !player.IsSwimming && player.GetComponentInParent<ISitTarget>( false ) is null
		&& Titanfall2PilotZiplineRules.CanReach( player.EyeTransform.Position, WorldStart, WorldEnd );

	bool Component.IPressable.Press( Component.IPressable.Event e )
	{
		if ( e.Source is not PlayerController player || !CanUse( player ) ) return false;
		if ( Networking.IsActive && !Networking.IsHost ) { RequestUse( player.GameObject ); return true; }
		return TryUseOnHost( player );
	}
	[Rpc.Host]
	void RequestUse( GameObject target )
	{
		if ( !Networking.IsHost || !target.IsValid() ) return;
		var player = target.GetComponent<PlayerController>();
		if ( !player.IsValid() || (Rpc.Caller is not null && player.Network.Owner != Rpc.Caller) ) return;
		TryUseOnHost( player );
	}
	internal bool TryUseOnHost( PlayerController player )
	{
		if ( !Networking.IsHost || !CanUse( player ) ) return false;
		var fraction = Titanfall2PilotZiplineRules.ClosestFraction( player.EyeTransform.Position, WorldStart, WorldEnd );
		var point = WorldStart + (WorldEnd - WorldStart) * fraction;
		var query = Scene.Trace.Ray( player.EyeTransform.Position, point ).IgnoreGameObjectHierarchy( player.GameObject )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "projectile" );
		if ( Titanfall2CollisionQueries.Run( query, Titanfall2TraceMask.Solid ).Hit ) return false;
		var rider = player.Components.Get<Titanfall2PilotZiplineRider>( FindMode.EverythingInSelf ) ?? player.GameObject.AddComponent<Titanfall2PilotZiplineRider>();
		return rider.AttachOnHost( this );
	}

	protected override void OnStart() => UpdateCable();
	protected override void OnUpdate() => UpdateCable();
	void UpdateCable()
	{
		var start = WorldStart; var end = WorldEnd;
		if ( !Titanfall2PilotZiplineRules.IsValidSegment( start, end ) ) { DestroyCable(); return; }
		if ( !_interaction.IsValid() )
		{
			_interaction = new GameObject( GameObject, true, "Zipline interaction" );
			_interaction.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_interaction.Tags.Add( "trigger" );
			_useCollider = _interaction.AddComponent<BoxCollider>();
			_useCollider.IsTrigger = true;
		}
		_interaction.WorldPosition = (start + end) * 0.5f;
		_interaction.WorldRotation = Rotation.LookAt( end - start );
		_useCollider.Scale = new Vector3( (end - start).Length, 12f, 12f );
		if ( !DrawCable || Application.IsHeadless || Application.IsDedicatedServer )
		{
			if ( _visual.IsValid() ) _visual.Destroy();
			_visual = null; _startVisual = null; _endVisual = null;
			return;
		}
		if ( !_visual.IsValid() )
		{
			_visual = new GameObject( GameObject, true, "Zipline cable" );
			_visual.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_startVisual = new GameObject( _visual, true, "Start" );
			_endVisual = new GameObject( _visual, true, "End" );
			var line = _visual.AddComponent<LineRenderer>();
			line.Points = [_startVisual, _endVisual];
			line.Width = new Curve( new Curve.Frame( 0f, 1.25f ), new Curve.Frame( 1f, 1.25f ) );
			line.Color = new Gradient( new Gradient.ColorFrame( 0, new Color( .25f, .25f, .25f ) ), new Gradient.ColorFrame( 1, new Color( .25f, .25f, .25f ) ) );
			line.Additive = false; line.CastShadows = false;
		}
		_startVisual.WorldPosition = start; _endVisual.WorldPosition = end;
	}
	void DestroyCable()
	{
		if ( _visual.IsValid() ) _visual.Destroy();
		if ( _interaction.IsValid() ) _interaction.Destroy();
		_visual = null; _interaction = null; _startVisual = null; _endVisual = null; _useCollider = null;
	}
	protected override void OnDisabled() => DestroyCable();
	protected override void OnDestroy() => DestroyCable();
}

/// <summary>Host grants a particular rope session; owning movement can end only that session.</summary>
[Title( "Titanfall 2 Zipline Rider" ), Group( "Titanfall 2" )]
public sealed class Titanfall2PilotZiplineRider : Component
{
	[Sync( SyncFlags.FromHost )] public Titanfall2PilotZipline Line { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Session { get; private set; }
	[Sync] public bool IsRiding { get; internal set; }
	TimeUntil _reattachDelay;
	Titanfall2PilotMovementPresentation _presentation;

	internal bool AttachOnHost( Titanfall2PilotZipline line )
	{
		if ( !Networking.IsHost || Line.IsValid() || _reattachDelay > 0f ) return false;
		Line = line; Session++;
		Enabled = true;
		return true;
	}
	internal void Detach( int session )
	{
		if ( !IsProxy ) IsRiding = false;
		if ( Networking.IsHost ) EndOnHost( session );
		else RequestEnd( session );
	}
	[Rpc.Host]
	void RequestEnd( int session )
	{
		if ( !Networking.IsHost || (Rpc.Caller is not null && Network.Owner != Rpc.Caller) ) return;
		EndOnHost( session );
	}
	void EndOnHost( int session )
	{
		if ( session != Session ) return;
		Line = null; _reattachDelay = .35f;
	}
	protected override void OnUpdate()
	{
		var player = GetComponent<PlayerController>();
		var parkour = GetComponent<Titanfall2PilotParkour>();
		if ( player is not { IsValid: true, Active: true } || parkour is not { Equipped: true, Active: true } || !Line.IsValid() || !Line.IsUsable )
		{
			if ( Networking.IsHost && Line.IsValid() ) EndOnHost( Session );
			if ( !IsProxy ) IsRiding = false;
			_presentation?.Stop();
			return;
		}
		_presentation ??= new Titanfall2PilotMovementPresentation( this );
		_presentation.Update( IsRiding, parkour.MountIdent, player, hover: false );
	}
	protected override void OnDisabled() { Detach( Session ); _presentation?.Stop(); }
	protected override void OnDestroy() => _presentation?.Stop();
}
