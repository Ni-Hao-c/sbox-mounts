using Titanfall2.Formats;

/// <summary>An authored reload animation event, expressed in normalized sequence time.</summary>
public record struct Titanfall2HeatReloadEvent
{
	public int Milestone { get; set; }
	public float Cycle { get; set; }
}

/// <summary>One normal empty-reload sequence. Milestone zero selects the complete animation.</summary>
public record struct Titanfall2HeatReloadStage
{
	public int Milestone { get; set; }
	public float FillCycle { get; set; }
	public float ReadyCycle { get; set; }
	public Titanfall2HeatReloadEvent[] Events { get; set; }
}

/// <summary>Retail reload event metadata for whole-magazine, L-STAR heat, and segmented reloads.</summary>
internal static class Titanfall2HeatReloadData
{
	internal readonly record struct ReloadEventSet(
		Titanfall2HeatReloadStage[] NormalStages,
		Titanfall2HeatReloadStage[] EmptyStages,
		Titanfall2SegmentedReloadEvents SegmentedEvents );

	internal static ReloadEventSet ReadAllReloadEvents( Titanfall2ContentSnapshot snapshot, string viewModelPath, bool segmented, bool requireAllEmptyStages )
	{
		if ( snapshot is null || string.IsNullOrWhiteSpace( viewModelPath ) ) return new( [], [], default );
		var source = snapshot.GetSource( viewModelPath );
		if ( source is null || !source.TryReadAllBytes( out var bytes, out _ ) || bytes.Length > 64 * 1024 * 1024 ) return new( [], [], default );
		try
		{
			var model = Titanfall2Mdl53Reader.Parse( bytes, includeGeometry: false );
			return ReadAllReloadEvents( model, segmented, requireAllEmptyStages );
		}
		catch ( Exception error ) when ( error is InvalidOperationException or InvalidDataException or ArgumentException )
		{
			return new( [], [], default );
		}
	}

	internal static ReloadEventSet ReadAllReloadEvents( Titanfall2Mdl53Reader.ParsedModel model, bool segmented, bool requireAllEmptyStages )
	{
		if ( model?.Sequences is null ) return new( [], [], default );
		if ( segmented )
			return new( [], [], ReadSegmentedEvents( model ) );

		var normalStages = ReadStageFamily( model, "reload_seq", "reload_late", requireAllFive: false );
		var emptyStages = ReadStageFamily( model, "reload_empty_seq", "reload_empty_late", requireAllFive: requireAllEmptyStages );
		return new( normalStages, emptyStages, default );
	}

	internal static Titanfall2HeatReloadStage[] ReadStages( Titanfall2ContentSnapshot snapshot, string viewModelPath )
		=> ReadAllReloadEvents( snapshot, viewModelPath, segmented: false, requireAllEmptyStages: true ).EmptyStages;

	internal static Titanfall2HeatReloadStage[] ReadStages( Titanfall2Mdl53Reader.ParsedModel model )
		=> ReadStageFamily( model, "reload_empty_seq", "reload_empty_late", requireAllFive: true );

	internal static Titanfall2SegmentedReloadEvents ReadSegmentedEvents( Titanfall2Mdl53Reader.ParsedModel model )
	{
		if ( model?.Sequences is null ) return default;
		var enterLoop = 0f;
		var startSeq = model.Sequences.FirstOrDefault( s => string.Equals( s.Label, "reload_start_seq", StringComparison.OrdinalIgnoreCase ) )
			?? model.Sequences.FirstOrDefault( s => string.Equals( s.Label, "reload_empty_start_seq", StringComparison.OrdinalIgnoreCase ) );
		if ( startSeq?.Events is not null )
		{
			foreach ( var evt in startSeq.Events )
			{
				if ( Titanfall2AnimEventCodec.TryDecode( evt, out var decoded )
					&& decoded.Kind == Titanfall2AnimEventKind.SegmentedEnterLoop && decoded.Cycle > 0f )
				{
					enterLoop = decoded.Cycle;
					break;
				}
			}
		}

		var addAmmo = 0f;
		var lockFire = 0f;
		var canRestart = 0f;
		var loopSeq = model.Sequences.FirstOrDefault( s => string.Equals( s.Label, "reload_loop_seq", StringComparison.OrdinalIgnoreCase ) );
		if ( loopSeq?.Events is not null )
		{
			foreach ( var evt in loopSeq.Events )
			{
				if ( !Titanfall2AnimEventCodec.TryDecode( evt, out var decoded ) ) continue;
				switch ( decoded.Kind )
				{
					case Titanfall2AnimEventKind.SegmentedAddAmmo when addAmmo <= 0f && decoded.Cycle > 0f:
						addAmmo = decoded.Cycle;
						break;
					case Titanfall2AnimEventKind.SegmentedLockFire when lockFire <= 0f:
						lockFire = decoded.Cycle;
						break;
					case Titanfall2AnimEventKind.SegmentedCanRestart when canRestart <= 0f && decoded.Cycle > 0f:
						canRestart = decoded.Cycle;
						break;
				}
			}
		}

		return new()
		{
			EnterLoopCycle = enterLoop,
			AddAmmoCycle = addAmmo,
			LockFireCycle = lockFire,
			CanRestartCycle = canRestart
		};
	}

	static Titanfall2HeatReloadStage[] ReadStageFamily( Titanfall2Mdl53Reader.ParsedModel model, string baseLabel, string latePrefix, bool requireAllFive )
	{
		if ( model?.Sequences is null ) return [];
		var stages = new List<Titanfall2HeatReloadStage>( 5 );
		for ( var milestone = 0; milestone < 5; milestone++ )
		{
			// Several crouch/one-handed variants share activities. Select the verified
			// normal labels, never whichever matching activity happens to appear first.
			var label = milestone == 0 ? baseLabel : $"{latePrefix}{milestone}_seq";
			var matches = model.Sequences.Where( sequence => string.Equals( sequence.Label, label, StringComparison.OrdinalIgnoreCase ) ).ToArray();
			if ( matches.Length != 1 || matches[0].Events is null )
			{
				if ( requireAllFive ) return [];
				continue;
			}
			if ( !TryReadStage( matches[0].Events, milestone, out var stage ) )
			{
				if ( requireAllFive ) return [];
				continue;
			}
			stages.Add( stage );
		}
		return stages.ToArray();
	}

	static bool TryReadStage( Titanfall2Mdl53Reader.EventInfo[] events, int milestone, out Titanfall2HeatReloadStage stage )
	{
		stage = default;
		var fillCount = 0;
		var readyCount = 0;
		var fillCycle = 0f;
		var readyCycle = 0f;
		var schedule = new List<Titanfall2HeatReloadEvent>();

		foreach ( var item in events )
		{
			if ( !Titanfall2AnimEventCodec.TryDecode( item, out var decoded ) ) continue;
			switch ( decoded.Kind )
			{
				case Titanfall2AnimEventKind.FillAmmo:
					fillCount++;
					fillCycle = decoded.Cycle;
					break;
				case Titanfall2AnimEventKind.ReadyToFire:
					readyCount++;
					readyCycle = decoded.Cycle;
					break;
				case Titanfall2AnimEventKind.ReloadMilestone:
					schedule.Add( new() { Milestone = decoded.Index, Cycle = decoded.Cycle } );
					break;
			}
		}

		if ( fillCount != 1 || readyCount != 1 || fillCycle <= 0f || readyCycle < fillCycle ) return false;

		var validMilestones = new List<Titanfall2HeatReloadEvent>( schedule.Count );
		foreach ( var item in schedule )
		{
			if ( item.Milestone <= milestone || item.Milestone >= 5 || item.Cycle >= fillCycle
				|| validMilestones.Any( previous => previous.Milestone == item.Milestone ) )
				return false;
			validMilestones.Add( item );
		}

		var ordered = validMilestones.OrderBy( item => item.Cycle ).ThenBy( item => item.Milestone ).ToArray();
		for ( var i = 1; i < ordered.Length; i++ )
			if ( ordered[i].Milestone <= ordered[i - 1].Milestone ) return false;

		stage = new() { Milestone = milestone, FillCycle = fillCycle, ReadyCycle = readyCycle, Events = ordered };
		return true;
	}

	/// <summary>
	/// Native 1805AA000: resumed duration retains the original full-reload deadline
	/// and the selected late duration. Holstered time reduces only the former.
	/// Zero means invalid data; do not invent a usable stage for missing metadata.
	/// </summary>
	internal static float EffectiveDuration( float fullSeconds, float lateSeconds, double fullStartedAt, double now, int milestone )
	{
		if ( !Titanfall2ReloadProfile.ValidDuration( fullSeconds ) || milestone is < 0 or > 4 ) return 0;
		if ( milestone == 0 ) return fullSeconds;
		if ( !Titanfall2ReloadProfile.ValidDuration( lateSeconds ) || !double.IsFinite( fullStartedAt ) || !double.IsFinite( now ) ) return 0;
		var remaining = Math.Max( 0, fullSeconds - Math.Max( 0, now - fullStartedAt ) );
		return (float)Math.Max( remaining, lateSeconds );
	}

	internal static bool IsSegmentedFireLocked( Titanfall2SegmentedReloadEvents events, float elapsed, float startDuration, float loopDuration )
	{
		if ( !events.HasLoopEvents || loopDuration <= 0f || events.CanRestartCycle <= events.LockFireCycle ) return false;
		var enterLoop = startDuration * (events.EnterLoopCycle > 0f ? events.EnterLoopCycle : 1f);
		if ( elapsed < enterLoop ) return false;
		var loopPhase = ((elapsed - enterLoop) % loopDuration) / loopDuration;
		return loopPhase >= events.LockFireCycle && loopPhase < events.CanRestartCycle;
	}
}
