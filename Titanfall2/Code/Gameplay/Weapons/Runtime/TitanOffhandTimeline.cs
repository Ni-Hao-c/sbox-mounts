internal enum Titanfall2OffhandClipPhase { None, Draw, Fire, Holster }

internal readonly record struct Titanfall2OffhandClipSample( Titanfall2OffhandClipPhase Phase, float Fraction );

internal static class Titanfall2OffhandTimeline
{
	internal static Titanfall2TitanOffhandKind Kind( Titanfall2TitanKit.Chassis kit,
		Titanfall2TitanAiAction action, Titanfall2TitanOffhandPhase phase )
	{
		if ( phase == Titanfall2TitanOffhandPhase.Idle ) return Titanfall2TitanOffhandKind.None;
		return (kit, action) switch
		{
			(Titanfall2TitanKit.Chassis.Monarch, Titanfall2TitanAiAction.Offense) => Titanfall2TitanOffhandKind.MonarchRocketSalvo,
			(Titanfall2TitanKit.Chassis.Monarch, Titanfall2TitanAiAction.Defense) => Titanfall2TitanOffhandKind.MonarchEnergySiphon,
			(Titanfall2TitanKit.Chassis.Ion, Titanfall2TitanAiAction.Offense) => Titanfall2TitanOffhandKind.IonLaserShot,
			_ => Titanfall2TitanOffhandKind.None
		};
	}

	internal static Titanfall2OffhandClipSample Sample( Titanfall2TitanOffhandPhase phase,
		float phaseElapsed, float phaseSeconds, float shotElapsed, float fireClipSeconds, float holsterClipSeconds, bool volley )
	{
		if ( phase == Titanfall2TitanOffhandPhase.Deploy )
			return new( Titanfall2OffhandClipPhase.Draw, Fraction( phaseElapsed, phaseSeconds ) );
		if ( phase == Titanfall2TitanOffhandPhase.Fire )
			return shotElapsed < 0
				? new( Titanfall2OffhandClipPhase.Draw, 1 )
				: new( Titanfall2OffhandClipPhase.Fire, Fraction( shotElapsed, fireClipSeconds ) );
		if ( phase != Titanfall2TitanOffhandPhase.Recover || phaseSeconds <= 0 || phaseElapsed >= phaseSeconds ) return default;
		if ( volley ) return new( Titanfall2OffhandClipPhase.Holster, Fraction( phaseElapsed, phaseSeconds ) );

		// Fit the authored single-shot fire/retract montage to the host recovery budget, not vice versa.
		var montageSeconds = fireClipSeconds + holsterClipSeconds;
		if ( montageSeconds <= 0 ) return default;
		var montageTime = Fraction( phaseElapsed, phaseSeconds ) * montageSeconds;
		return montageTime < fireClipSeconds
			? new( Titanfall2OffhandClipPhase.Fire, Fraction( montageTime, fireClipSeconds ) )
			: new( Titanfall2OffhandClipPhase.Holster, Fraction( montageTime - fireClipSeconds, holsterClipSeconds ) );
	}

	static float Fraction( float elapsed, float duration ) => duration > 0 ? Math.Clamp( elapsed / duration, 0, 1 ) : 1;
}
