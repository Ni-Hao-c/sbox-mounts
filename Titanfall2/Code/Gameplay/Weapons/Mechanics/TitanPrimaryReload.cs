/// <summary>The host's selected magazine reload, captured before the magazine changes.</summary>
public record struct Titanfall2TitanReloadState( int Serial, bool StartedEmpty, double StartedAt, float Duration )
{
	internal readonly bool IsValid => Serial > 0 && double.IsFinite( StartedAt ) && float.IsFinite( Duration ) && Duration > 0;

	internal readonly float ElapsedAt( double now ) => IsValid && double.IsFinite( now )
		? (float)Math.Clamp( now - StartedAt, 0, Duration ) : 0;

	internal readonly float ProgressAt( double now ) => IsValid ? ElapsedAt( now ) / Duration : 0;
}

internal static class Titanfall2TitanReloadRules
{
	internal static float DurationFor( bool empty, float normal, float emptyDuration, float multiplier )
	{
		var selected = empty && Titanfall2ReloadProfile.ValidDuration( emptyDuration ) ? emptyDuration
			: Titanfall2ReloadProfile.ValidDuration( normal ) ? normal : 2f;
		return MathF.Max( 0.1f, selected * multiplier );
	}

	internal static string SelectClip( IReadOnlySet<string> clips, bool empty )
	{
		if ( empty && clips.Contains( Titanfall2PilotViewModel.EmptyReload ) ) return Titanfall2PilotViewModel.EmptyReload;
		if ( clips.Contains( Titanfall2PilotViewModel.Reload ) ) return Titanfall2PilotViewModel.Reload;
		return clips.Contains( Titanfall2PilotViewModel.EmptyReload ) ? Titanfall2PilotViewModel.EmptyReload : null;
	}

	// A little network/scene-update latency is normal; still play opening sounds in that window.
	// Beyond it, seek the pose/bodygroup but do not replay past one-shot sounds or particle births.
	internal static float InitialEventCursor( in Titanfall2TitanReloadState state, double now ) =>
		state.ElapsedAt( now ) <= 0.12f ? -1f : state.ProgressAt( now );
}

public sealed partial class Titanfall2Npc
{
	[Property] public float TitanEmptyReloadSeconds { get; set; }
	[Sync( SyncFlags.FromHost )] Titanfall2TitanReloadState TitanReloadState { get; set; }

	/// <summary>For cockpit presentation; use Reloading for visibility.</summary>
	internal float TitanReloadProgress => Reloading ? TitanReloadState.ProgressAt( Time.NowDouble ) : 0f;
	internal Titanfall2TitanReloadState ActiveTitanReload => Reloading ? TitanReloadState : default;
	internal float CockpitReadyFraction => Reloading ? TitanReloadProgress
		: Math.Clamp( 1f - (float)_nextShot / MathF.Max( 0.05f, ShotInterval ), 0f, 1f );

	float BeginTitanReload( float multiplier )
	{
		var empty = Rounds <= 0;
		var duration = Titanfall2TitanReloadRules.DurationFor( empty, ReloadSeconds, TitanEmptyReloadSeconds, multiplier );
		TitanReloadState = new( TitanReloadState.Serial == int.MaxValue ? 1 : TitanReloadState.Serial + 1,
			empty, Time.NowDouble, duration );
		return duration;
	}
}
