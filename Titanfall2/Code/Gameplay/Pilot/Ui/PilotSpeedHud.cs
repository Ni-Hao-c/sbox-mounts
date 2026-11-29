using Sandbox.UI;
using Sandbox.UI.Construct;

/// <summary>Local Pilot movement telemetry; world horizontal body velocity, in kph.</summary>
[Hide]
public sealed class Titanfall2PilotSpeedHud : Titanfall2MountPanelComponent
{
	const float MinimumGraphScaleKph = 60f;
	const float GraphScaleStepKph = 20f;

	[Property] public Titanfall2PilotParkour Parkour { get; set; }
	[ConVar( "tf2_speed_hud", Help = "Show and record the local Pilot speed HUD (1/0)." )]
	public static bool ShowSpeedHud { get; set; } = true;

	internal readonly Titanfall2PilotSpeedTelemetry _telemetry = new();
	Panel _root;
	Label _speed, _peak, _state, _vertical, _scale;
	readonly Panel[] _bars = new Panel[Titanfall2PilotSpeedTelemetry.Capacity];
	bool _wasRecording;
	float _refresh;

	const string Styles = """
titanfall2pilotspeedhud {
	position: absolute; width: 100%; height: 100%; pointer-events: none;
	font-family: Roboto; color: #e6f4fa; text-shadow: 0 1px 2px #0008;
	.speed-panel {
		position: absolute; right: 32px; bottom: 28%; width: 264px; height: 230px;
		background-color: #07131de6; border: 1px solid #7bcbd030;
		border-left: 2px solid #7aeee5; border-radius: 3px;
	}
	.hidden { display: none; }
	.eyebrow { position: absolute; left: 17px; top: 13px; font-size: 10px; letter-spacing: 2px; color: #90abae; }
	.record-dot { position: absolute; right: 17px; top: 16px; width: 5px; height: 5px; background-color: #7aeee5; border-radius: 50%; }
	.speed { position: absolute; left: 15px; top: 29px; font-size: 54px; font-weight: 700; height: 66px; }
	.units { position: absolute; right: 17px; top: 61px; font-size: 12px; color: #90abae; }
	.state { position: absolute; left: 17px; top: 96px; font-size: 11px; font-weight: 600; letter-spacing: 1px; color: #7aeee5; }
	.peak-title { position: absolute; left: 17px; top: 123px; font-size: 10px; color: #90abae; }
	.peak { position: absolute; left: 53px; top: 119px; font-size: 18px; font-weight: 600; color: #ffd58b; }
	.vertical-title { position: absolute; right: 76px; top: 123px; font-size: 10px; color: #90abae; }
	.vertical { position: absolute; right: 17px; top: 121px; font-size: 14px; }
	.graph { position: absolute; left: 17px; right: 17px; top: 156px; height: 47px; border-bottom: 1px solid #90abae44; }
	.grid { position: absolute; left: 0; right: 0; top: 50%; height: 1px; background-color: #90abae18; }
	.bar { position: absolute; bottom: 0; width: 2px; background-color: #7aeee599; }
	.graph-label { position: absolute; left: 17px; bottom: 10px; font-size: 9px; letter-spacing: 1px; color: #90abae; }
	.scale { position: absolute; right: 17px; bottom: 10px; font-size: 9px; color: #90abae; }
	.mantle .record-dot { background-color: #ffd58b; }
	.mantle .state { color: #ffd58b; }
}
""";

	protected override void OnEnabled()
	{
		base.OnEnabled();
		Panel.DeleteChildren( true );
		Panel.StyleSheet.AddInline( Styles, "titanfall2:pilot-speed" );
		_root = Panel.Add.Panel( "speed-panel hidden" );
		_root.Add.Label( "PILOT / VELOCITY", "eyebrow" );
		_root.Add.Panel( "record-dot" );
		_speed = _root.Add.Label( "0", "speed" );
		_root.Add.Label( "kph", "units" );
		_state = _root.Add.Label( "", "state" );
		_root.Add.Label( "PEAK", "peak-title" );
		_peak = _root.Add.Label( "0", "peak" );
		_root.Add.Label( "VERT", "vertical-title" );
		_vertical = _root.Add.Label( "0", "vertical" );
		var graph = _root.Add.Panel( "graph" );
		graph.Add.Panel( "grid" );
		for ( var i = 0; i < _bars.Length; i++ ) _bars[i] = graph.Add.Panel( "bar hidden" );
		_root.Add.Label( "8s / HORIZONTAL WORLD", "graph-label" );
		_scale = _root.Add.Label( $"0–{MinimumGraphScaleKph:0}", "scale" );
	}

	protected override void OnDisabled()
	{
		_telemetry.Suspend();
		_wasRecording = false;
		base.OnDisabled();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !_root.IsValid() ) return;
		var controller = Parkour is { IsValid: true, Active: true, Equipped: true } ? Parkour.GetComponent<PlayerController>() : null;
		var visible = ShowSpeedHud && controller is { IsValid: true, Active: true, Mode: Titanfall2PilotMoveMode }
			&& !controller.IsProxy && controller.Body.IsValid();
		_root.SetClass( "hidden", !visible );
		if ( !visible )
		{
			if ( _wasRecording ) _telemetry.Suspend();
			_wasRecording = false;
			return;
		}
		if ( !_wasRecording ) { _refresh = 0; _wasRecording = true; }
		// Mantle moves the transform directly while Body.Velocity is zero: do not report it as a stop.
		var mantle = Parkour.IsMantling;
		_root.SetClass( "mantle", mantle );
		var velocity = controller.Body.Velocity;
		if ( mantle ) _telemetry.Suspend();
		else _telemetry.Record(
			Titanfall2PilotSpeedTelemetry.ToKph( velocity.WithZ( 0 ).Length ),
			Titanfall2PilotSpeedTelemetry.ToKph( velocity.z ),
			Time.Delta );
		_refresh -= Time.Delta;
		if ( _refresh > 0 ) return;
		_refresh = Titanfall2PilotSpeedTelemetry.SampleInterval;
		Refresh( mantle );
	}

	void Refresh( bool mantle )
	{
		var vertical = MathF.Round( _telemetry.Vertical );
		if ( vertical == 0f ) vertical = 0f; // Avoid formatting "-0" for small downward drift.
		_speed.Text = mantle ? "--" : $"{_telemetry.Current:0}";
		_peak.Text = $"{_telemetry.Peak:0}";
		_vertical.Text = mantle ? "--" : $"{vertical:+0;-0;0}";
		_state.Text = Parkour.GetComponent<Titanfall2PilotZiplineRider>() is { IsRiding: true } ? "ZIPLINE"
			: Parkour.GetComponent<Titanfall2PilotHoverKit>() is { IsHovering: true } ? "HOVER"
			: mantle ? "MANTLE" : Parkour.IsWallhanging ? "WALLHANG" : Parkour.IsWallrunning ? "WALLRUN"
			: Parkour.IsSliding ? "SLIDE" : Parkour.IsAirborne ? "AIRBORNE" : Parkour.IsSprinting ? "SPRINT" : "GROUND";
		var maximum = MinimumGraphScaleKph;
		for ( var i = 0; i < _telemetry.Count; i++ ) maximum = MathF.Max( maximum, _telemetry.SpeedAt( i ) );
		maximum = MathF.Ceiling( maximum / GraphScaleStepKph ) * GraphScaleStepKph;
		_scale.Text = $"0–{maximum:0}";
		for ( var i = 0; i < _bars.Length; i++ )
		{
			var show = i < _telemetry.Count;
			_bars[i].SetClass( "hidden", !show );
			if ( !show ) continue;
			_bars[i].Style.Right = Length.Percent( _telemetry.AgeAt( i ) / Titanfall2PilotSpeedTelemetry.WindowSeconds * 99f );
			_bars[i].Style.Height = Length.Percent( _telemetry.SpeedAt( i ) / maximum * 100f );
		}
	}

	[ConCmd( "tf2_speed_reset", Help = "Reset the local Pilot speed peak and eight-second history." )]
	public static void ResetSpeedHistory()
	{
		var scene = Game.ActiveScene;
		if ( !scene.IsValid() ) return;
		foreach ( var hud in scene.GetAllComponents<Titanfall2PilotSpeedHud>() )
		{
			if ( !hud.IsValid() || hud.Parkour is not { IsValid: true } || hud.Parkour.IsProxy ) continue;
			hud._telemetry.Reset();
			hud._refresh = 0;
		}
	}
}
