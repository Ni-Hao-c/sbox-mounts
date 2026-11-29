using Sandbox.Animation;
using Titanfall2.Formats;

/// <summary>Scoped presentation corrections for the verified IMC Grunt and retail R-201, never a movement owner.</summary>
internal sealed class Titanfall2GruntRig
{
	const string Carbine = "/models/weapons/rspn101/w_rspn101.mdl";
	readonly Effector _leftHand, _leftFoot, _rightFoot;
	Model _cachedWeapon;
	Transform? _weaponGrip;
	double _nextGroundSample;
	internal float GripWeight => _leftHand?.Weight ?? 0;
	internal int GroundContacts => (_leftFoot is { Weight: > 0 } ? 1 : 0) + (_rightFoot is { Weight: > 0 } ? 1 : 0);

	internal Titanfall2GruntRig( Model model, GraphBuilder builder )
	{
		_leftHand = Bind( "def_l_wrist", "L_HAND", "pete_hand", requireDirectAttachment: false );
		_leftFoot = Bind( "def_l_ankle", "foot_L_sole", "pete_left_foot", requireDirectAttachment: true );
		_rightFoot = Bind( "def_r_ankle", "foot_R_sole", "pete_right_foot", requireDirectAttachment: true );

		Effector Bind( string boneName, string attachmentName, string id, bool requireDirectAttachment )
		{
			var bone = model.Bones.GetBone( boneName );
			var attachment = model.Attachments.Get( attachmentName );
			if ( bone?.Parent?.Parent is null || attachment?.Bone is null || (requireDirectAttachment
				? attachment.Bone.Index != bone.Index : attachment.Bone.Parent?.Index != bone.Index) ) return null;
			var bind = model.GetBoneTransform( bone.Index );
			return new( bone, bind.ToLocal( attachment.WorldTransform ), id,
				builder.TargetParameter( id + "_target" ), builder.FloatParameter( id + "_weight", 0, 1 ) );
		}
	}

	internal GraphBuilder.Node Compose( GraphBuilder builder, GraphBuilder.Node pose )
	{
		if ( _leftHand is not null ) pose = _leftHand.Compose( builder, pose );
		if ( _leftFoot is not null ) pose = _leftFoot.Compose( builder, pose );
		if ( _rightFoot is not null ) pose = _rightFoot.Compose( builder, pose );
		return pose;
	}

	internal void Update( SkinnedModelRenderer renderer, Titanfall2Npc npc, string bodyRole, float reloadWeight, float dt )
	{
		var normalPose = npc is { Dead: false, IsInTermination: false } && (bodyRole == ModelLoader.IdleRole || ModelLoader.IsLocomotionRole( bodyRole ));
		var closeEnough = normalPose && (npc.Scene.Camera is not { } camera || camera.WorldPosition.DistanceSquared( npc.WorldPosition ) < 2000 * 2000);
		var parameters = renderer.Animation.Parameters;
		if ( _leftHand is { } hand )
		{
			if ( closeEnough && !npc.Reloading && reloadWeight <= 0.02f && !npc.ThrowingGrenade
				&& TryGrip( npc, renderer, hand, out var grip ) )
				hand.Set( parameters, grip, MathF.Min( 1, hand.Weight + MathF.Max( 0, dt ) * 8 ) );
			else hand.Release( parameters );
		}

		// Static stance only: a two-bone contact correction is not an authored gait-plant curve.
		if ( closeEnough && bodyRole == ModelLoader.IdleRole && npc.NavigationMode == Titanfall2Npc.Navigation.Ground && !npc.IsAirborne )
		{
			if ( Time.NowDouble < _nextGroundSample ) return;
			_nextGroundSample = Time.NowDouble + 0.10;
			Plant( _leftFoot ); Plant( _rightFoot );
		}
		else
		{
			_nextGroundSample = 0;
			_leftFoot?.Release( parameters ); _rightFoot?.Release( parameters );
		}

		void Plant( Effector foot )
		{
			if ( foot is null ) return;
			if ( renderer.TryGetBoneTransform( foot.Bone, out var ankle ) )
			{
				var sole = ankle.ToWorld( foot.Attachment ).Position;
				var hit = Support( npc, sole );
				var dz = hit.EndPosition.z - sole.z;
				if ( hit.Hit && !hit.StartedSolid && hit.Normal.z >= 0.65f && MathF.Abs( dz ) <= 10
					&& Reachable( renderer, foot.Bone, ankle.Position + Vector3.Up * dz ) )
				{
					foot.Set( parameters, ankle.WithPosition( ankle.Position + Vector3.Up * dz ), 1 );
					return;
				}
			}
			foot.Release( parameters );
		}
	}

	bool TryGrip( Titanfall2Npc npc, SkinnedModelRenderer renderer, Effector hand, out Transform target )
	{
		target = default;
		if ( npc.GunModelPath is not { } path || !path.Contains( Carbine + ".visual.vmdl", StringComparison.OrdinalIgnoreCase )
			|| !npc.GunObject.IsValid() || npc.GunObject.GetComponent<SkinnedModelRenderer>() is not { } weapon || !weapon.Model.IsValid() ) return false;
		if ( weapon.Model != _cachedWeapon )
		{
			_cachedWeapon = weapon.Model;
			_weaponGrip = weapon.Model.Attachments.GetTransform( "L_HAND" );
		}
		if ( _weaponGrip is not { } localGrip || !renderer.TryGetBoneTransform( hand.Bone, out var wrist ) ) return false;
		var handle = weapon.WorldTransform.ToWorld( localGrip );
		var posedGrip = wrist.ToWorld( hand.Attachment );
		var correction = handle.Position - posedGrip.Position;
		// Match the authored contact, not the attachment's coordinate system; keep authored wrist roll.
		target = wrist.WithPosition( wrist.Position + correction );
		return correction.LengthSquared <= 22 * 22 && Reachable( renderer, hand.Bone, target.Position );
	}

	static bool Reachable( SkinnedModelRenderer renderer, BoneCollection.Bone end, Vector3 target ) =>
		renderer.TryGetBoneTransform( end.Parent, out var middle ) && renderer.TryGetBoneTransform( end.Parent.Parent, out var start )
		&& renderer.TryGetBoneTransform( end, out var current )
		&& start.Position.Distance( target ) <= start.Position.Distance( middle.Position ) + middle.Position.Distance( current.Position ) + 0.5f;

	static SceneTraceResult Support( Titanfall2Npc npc, Vector3 origin ) => Titanfall2CollisionQueries.Run(
		npc.Scene.Trace.Ray( origin + Vector3.Up * 10, origin - Vector3.Up * 12 ).IgnoreGameObjectHierarchy( npc.GameObject )
			.WithoutTags( "npc", "player", "playercontroller", "trigger" ), Titanfall2TraceMask.PlayerSolid );

	internal static void PlayContact( Titanfall2Npc npc, SkinnedModelRenderer renderer, Titanfall2Mdl53Reader.EventInfo evt )
	{
		if ( Application.IsDedicatedServer || Application.IsHeadless || npc.IsAirborne
			|| npc.Scene.Camera is { } camera && camera.WorldPosition.DistanceSquared( npc.WorldPosition ) > 2200 * 2200 ) return;
		if ( evt.Name == "AE_CL_PLAYSOUND_HUMAN" )
		{
			Titanfall2GameplayVisuals.PlayFireSound( npc.Scene, npc.MountIdent, evt.Options, npc.WorldPosition );
			return;
		}
		var left = evt.Name.EndsWith( "_L", StringComparison.Ordinal );
		if ( renderer.GetAttachment( left ? "foot_L_sole" : "foot_R_sole" ) is not { } sole ) return;
		var hit = Support( npc, sole.Position );
		if ( !hit.Hit || hit.StartedSolid || hit.Surface is not { } surface ) return;
		var sound = left ? surface.SoundCollection.FootLeft : surface.SoundCollection.FootRight;
		if ( sound is not null ) Sound.Play( sound, hit.EndPosition );
	}

	sealed class Effector( BoneCollection.Bone bone, Transform attachment, string id, GraphBuilder.Node target, GraphBuilder.Node weight )
	{
		internal BoneCollection.Bone Bone => bone;
		internal Transform Attachment => attachment;
		internal float Weight { get; private set; }
		internal GraphBuilder.Node Compose( GraphBuilder builder, GraphBuilder.Node pose ) =>
			builder.TwoBoneIK( pose, bone.Name, target, new() { Weight = weight, WorldSpace = true, BlendTime = 0 } );
		internal void Set( GraphParameters parameters, Transform transform, float value )
		{
			parameters.TrySet( id + "_target", transform );
			parameters.TrySet( id + "_weight", value );
			Weight = value;
		}
		internal void Release( GraphParameters parameters )
		{
			if ( Weight == 0 ) return;
			parameters.TrySet( id + "_weight", 0f );
			Weight = 0;
		}
	}
}
