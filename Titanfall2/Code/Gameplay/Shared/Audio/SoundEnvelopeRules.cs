internal static class Titanfall2SoundEnvelopeRules
{
	internal const float SilentDecibels = -94f;

	internal static (float Gain, bool Finished) Evaluate( MilesSoundEnvelope envelope, double sampleSeconds, double durationSeconds, float elapsedSeconds )
	{
		if ( envelope is null ) return (1f, false);
		var position = envelope.Clock == MilesSoundEnvelopeClock.SampleFraction
			? (float)(sampleSeconds / durationSeconds) : elapsedSeconds;
		if ( envelope.StopAtEnd && position > envelope.Curve.Points[^1] ) return (0f, true);
		var decibels = envelope.Curve.Evaluate( position, -96f, 24f );
		return (decibels <= SilentDecibels ? 0f : MathF.Pow( 10f, decibels / 20f ), false);
	}
}
