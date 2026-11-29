/// <summary>Local, bounded speed history. Samples carry real ages rather than stretching low-FPS frames.</summary>
internal sealed class Titanfall2PilotSpeedTelemetry
{
	internal const int Capacity = 80;
	internal const float WindowSeconds = 8f;
	internal const float SampleInterval = 0.1f;
	// 1 engine unit = 1 inch = 0.0254 m => 1 u/s = 0.0254 * 3.6 = 0.09144 kph (matches TitanCockpitHud).
	internal const float UnitsPerSecondToKph = 0.09144f;
	internal static float ToKph( float unitsPerSecond ) => unitsPerSecond * UnitsPerSecondToKph;
	readonly float[] _speeds = new float[Capacity];
	readonly double[] _times = new double[Capacity];
	int _start;
	double _time;
	double _lastSample = -1;
	internal int Count { get; private set; }
	internal float Current { get; private set; }
	internal float Vertical { get; private set; }
	internal float Peak { get; private set; }
	internal float SpeedAt( int index ) => _speeds[(_start + index) % Capacity];
	internal float AgeAt( int index ) => (float)(_time - _times[(_start + index) % Capacity]);

	internal bool Record( float speed, float vertical, float delta )
	{
		if ( !float.IsFinite( speed ) || !float.IsFinite( vertical ) || !float.IsFinite( delta ) || speed < 0 || delta <= 0 )
			return false;
		// A suspended game/long stall is a gap, not a fabricated strip of constant speed.
		if ( delta > 0.5f ) Suspend();
		_time += delta;
		Current = speed;
		Vertical = vertical;
		Peak = MathF.Max( Peak, speed ); // Track every valid frame, including peaks between plot samples.
		while ( Count > 0 && AgeAt( 0 ) >= WindowSeconds )
		{
			_start = (_start + 1) % Capacity;
			Count--;
		}
		if ( _lastSample >= 0 && _time - _lastSample < SampleInterval - 0.00001 ) return false;
		_lastSample = _time;
		if ( Count == Capacity ) { _start = (_start + 1) % Capacity; Count--; }
		var slot = (_start + Count++) % Capacity;
		_speeds[slot] = speed;
		_times[slot] = _time;
		return true;
	}

	internal void Suspend()
	{
		_start = 0;
		Count = 0;
		_time = 0;
		_lastSample = -1;
		Current = Vertical = 0;
	}

	internal void Reset()
	{
		Suspend();
		Peak = 0;
	}
}
