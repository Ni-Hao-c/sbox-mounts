using System.Text.Json;
using Sandbox.Mounting.PerfKit;

/// <summary>Runtime counters for comparing the Borealis aggregate and instance fallback paths.</summary>
public static class Titanfall2StaticPropDiagnostics
{
	static readonly Sandbox.Diagnostics.Logger Log = new( "Titanfall2Render" );
	static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

	[ConCmd( "titanfall2_render_stats", Help = "Report mounted static-prop backend, scene census and instance draw counters." )]
	public static void RenderStats()
	{
		var scene = Game.ActiveScene;
		var streamers = scene?.GetAllComponents<Titanfall2StaticPropStreamer>() ?? [];
		var instanceStats = MountedInstanceBatch.GetStatistics();
		var report = new
		{
			Backend = Titanfall2StreamingSettings.PropAggregate ? "AggregateRenderer+fallback" : "MountedInstanceBatch",
			Configuration = Titanfall2EffectiveConfiguration.Capture(),
			InstanceBatch = new { instanceStats.Submitted, instanceStats.Draws },
			Scenes = streamers.Select( streamer => streamer.GetCompiledSceneStatistics() ).ToArray()
		};
		Log.Info( JsonSerializer.Serialize( report, JsonOptions ) );
	}

	[ConCmd( "titanfall2_render_stats_reset", Help = "Reset mounted instance draw counters before an A/B capture." )]
	public static void Reset()
	{
		MountedInstanceBatch.ResetStatistics();
		Log.Info( "Titanfall 2 render counters reset." );
	}
}
