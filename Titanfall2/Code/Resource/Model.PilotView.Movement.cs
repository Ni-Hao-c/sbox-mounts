using Titanfall2.Formats;
using Sequence = Titanfall2.Formats.Titanfall2Mdl53Reader.SequenceInfo;

partial class ModelLoader
{
	internal static Dictionary<string, Sequence> ResolvePilotMovementSequences( Titanfall2Mdl53Reader.ParsedModel model )
	{
		var roles = new Dictionary<string, Sequence>( StringComparer.Ordinal );
		Add( Titanfall2PilotViewModel.WallEnter, null, "switch_to_onehanded" );
		Add( Titanfall2PilotViewModel.WallExit, null, "switch_to_twohanded" );
		Add( Titanfall2PilotViewModel.WallAdsIn, "ACT_VM_ONEHANDED_ADS_IN", "ads_in_onehanded_seq" );
		Add( Titanfall2PilotViewModel.WallAdsOut, "ACT_VM_ONEHANDED_ADS_OUT", "ads_out_onehanded_seq_wallrun", "ads_out_onehanded_seq" );
		Add( Titanfall2PilotViewModel.OneHandedAdsIdle, "ACT_VM_ONEHANDED_IDLE", "idle_onehanded_seq" );
		Add( Titanfall2PilotViewModel.WallFire, "ACT_VM_ONEHANDED_PRIMARYATTACK", "attack_onehanded_seq" );
		if ( roles.TryGetValue( Titanfall2PilotViewModel.WallFire, out var fire ) ) roles[Titanfall2PilotViewModel.WallFireAds] = fire;
		Wall( Titanfall2PilotViewModel.Draw, "ACT_VM_ONEHANDED_DRAW", "draw_onehanded_seq" );
		Wall( Titanfall2PilotViewModel.FirstDraw, "ACT_VM_ONEHANDED_DRAWFIRST", "drawfirst_onehanded_seq" );
		Wall( Titanfall2PilotViewModel.Reload, "ACT_VM_ONEHANDED_RELOAD", "reload_onehanded_seq", "reload_onehanded_seq_02" );
		Wall( Titanfall2PilotViewModel.EmptyReload, "ACT_VM_ONEHANDED_RELOADEMPTY", "reload_empty_onehanded_seq", "reload_onehanded_empty_seq" );
		Wall( Titanfall2PilotViewModel.ReloadSegLoop, null, "reload_segLoop_onehanded_seq" );
		Wall( Titanfall2PilotViewModel.ReloadSegEnd, null, "reload_segEnd_onehanded_seq" );
		Wall( Titanfall2PilotViewModel.ReloadEmptySegEnd, null, "reload_empty_end_onehanded_seq", "reload_empty_segEnd_onehanded_seq" );
		for ( var i = 1; i <= 5; ++i )
			Wall( Titanfall2PilotViewModel.EmptyReloadLate( i ), $"ACT_VM_ONEHANDED_RELOADEMPTY_LATE{i}",
				$"reload_empty_onehanded_late{i}_seq", $"reload_empty_late{i}_onehanded_seq", $"reload_onehanded_empty_late{i}_seq" );
		Transition( Titanfall2PilotViewModel.JumpTransition, "switch_to_jump_iron" );
		Transition( Titanfall2PilotViewModel.LandTransition, "switch_to_land_iron" );
		Transition( Titanfall2PilotViewModel.StanceRole( Titanfall2PilotViewModel.JumpTransition, false ), "switch_to_jump_iron_crouch" );
		Transition( Titanfall2PilotViewModel.StanceRole( Titanfall2PilotViewModel.LandTransition, false ), "switch_to_land_iron_crouch" );
		return roles;

		void Transition( string role, string label )
		{
			Add( role, null, label );
			if ( roles.TryGetValue( role, out var sequence ) ) roles[Titanfall2PilotViewModel.MovementAdsRole( role )] = sequence;
		}
		void Wall( string role, string activity, params string[] labels ) => Add( Titanfall2PilotViewModel.WallRole( role ), activity, labels );
		void Add( string role, string activity, params string[] labels )
		{
			var sequence = FindSequence( model, labels, null );
			// Never use the sliding/crouch activity variant for a standing wall pose.
			sequence ??= activity is null ? null : model.Sequences.FirstOrDefault( sequence => sequence.AnimationIndices.Length > 0
				&& sequence.ActivityName.Equals( activity, StringComparison.OrdinalIgnoreCase )
				&& !sequence.Label.Contains( "crouch", StringComparison.OrdinalIgnoreCase )
				&& !sequence.Label.Contains( "slid", StringComparison.OrdinalIgnoreCase ) );
			if ( sequence is not null ) roles[role] = sequence;
		}
	}

	internal static bool PilotMovementUsesAdsCell( string role ) => role is Titanfall2PilotViewModel.OneHandedAdsIdle
		or Titanfall2PilotViewModel.WallFireAds or Titanfall2PilotAnimationPlayer.WallFireAdsDelta
		|| Titanfall2PilotViewModel.IsMovementTransition( role ) && role.EndsWith( "_ads", StringComparison.Ordinal );
}
