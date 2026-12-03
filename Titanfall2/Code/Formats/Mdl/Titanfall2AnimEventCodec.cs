namespace Titanfall2.Formats;

/// <summary>Canonical classification for retail Titanfall 2 MDL53 sequence events.</summary>
public enum Titanfall2AnimEventKind
{
	Unknown,

	// Client presentation events
	Sound,
	TypedSound,
	StopSound,
	FootContact,
	CreateParticle,
	StopParticle,
	AddParticleControlPoint,
	HideClip,
	ShowClip,
	ClientVScript,

	// Host gameplay timing events
	FillAmmo,
	ReadyToFire,
	ReloadMilestone,
	SegmentedEnterLoop,
	SegmentedAddAmmo,
	SegmentedLockFire,
	SegmentedCanRestart,
	WeaponFire,
	WeaponDirectedFire,
	MeleeAttack,
	ServerVScript
}

/// <summary>Decoded, validated MDL53 animation event metadata shared by Resource/ and Gameplay/.</summary>
public readonly record struct Titanfall2DecodedAnimEvent(
	Titanfall2AnimEventKind Kind,
	float Cycle,
	string PrimaryToken,
	string AttachmentMode = null,
	string AttachmentName = null,
	int Index = 0 );

/// <summary>Pure CPU decoder for Titanfall 2 MDL53 sequence events.</summary>
public static class Titanfall2AnimEventCodec
{
	const int EventNumberFillAmmo = 75;
	const int EventNumberReadyToFire = 76;
	const int EventNumberReloadMilestoneBase = 78;

	public static bool IsFootContactName( string name ) =>
		name is "AE_FOOTSTEP_L" or "AE_FOOTSTEP_R" or "AE_GROUND_CONTACT_L" or "AE_GROUND_CONTACT_R";

	public static bool TryResolveTypedSound( string suffix, string soundType, out string resolved )
	{
		resolved = null;
		if ( string.IsNullOrWhiteSpace( suffix ) || string.IsNullOrWhiteSpace( soundType ) ) return false;
		// Retail AE_CL_PLAYSOUND_FOR_TYPE formats authored footstep_type and option as "%s.%s".
		resolved = (soundType.Trim() + "." + suffix.Trim()).Replace( '.', '_' );
		return true;
	}

	public static bool TryDecode( Titanfall2Mdl53Reader.EventInfo evt, out Titanfall2DecodedAnimEvent decoded )
	{
		decoded = default;
		if ( evt is null || !float.IsFinite( evt.Cycle ) || evt.Cycle is < 0f or > 1f ) return false;

		var name = evt.Name;
		var options = evt.Options;

		if ( string.IsNullOrWhiteSpace( name ) )
			return TryDecodeNumeric( evt.Event, evt.Cycle, out decoded );

		if ( IsFootContactName( name ) )
		{
			decoded = new( Titanfall2AnimEventKind.FootContact, evt.Cycle, name );
			return true;
		}

		if ( name.Equals( "AE_WPN_CLIPBODYGROUP_HIDE", StringComparison.OrdinalIgnoreCase ) )
		{
			decoded = new( Titanfall2AnimEventKind.HideClip, evt.Cycle, string.Empty );
			return true;
		}

		if ( name.Equals( "AE_WPN_CLIPBODYGROUP_SHOW", StringComparison.OrdinalIgnoreCase ) )
		{
			decoded = new( Titanfall2AnimEventKind.ShowClip, evt.Cycle, string.Empty );
			return true;
		}

		if ( name.Equals( "AE_CL_PLAYSOUND_FOR_TYPE", StringComparison.OrdinalIgnoreCase ) )
		{
			var token = FirstToken( options );
			if ( token is null ) return false;
			decoded = new( Titanfall2AnimEventKind.TypedSound, evt.Cycle, token );
			return true;
		}

		if ( name.StartsWith( "AE_CL_PLAYSOUND", StringComparison.OrdinalIgnoreCase ) )
		{
			var token = FirstToken( options );
			if ( token is null ) return false;
			decoded = new( Titanfall2AnimEventKind.Sound, evt.Cycle, token );
			return true;
		}

		if ( name.Equals( "AE_CL_STOPSOUND", StringComparison.OrdinalIgnoreCase ) )
		{
			var token = FirstToken( options );
			if ( token is null ) return false;
			decoded = new( Titanfall2AnimEventKind.StopSound, evt.Cycle, token );
			return true;
		}

		if ( name.Equals( "AE_CL_CREATE_PARTICLE_EFFECT", StringComparison.OrdinalIgnoreCase ) )
			return TryDecodeCreateParticle( evt.Cycle, options, out decoded );

		if ( name.Equals( "AE_CL_STOP_PARTICLE_EFFECT", StringComparison.OrdinalIgnoreCase ) )
		{
			var token = FirstToken( options );
			if ( token is null ) return false;
			decoded = new( Titanfall2AnimEventKind.StopParticle, evt.Cycle, token );
			return true;
		}

		if ( name.Equals( "AE_CL_ADD_PARTICLE_EFFECT_CP", StringComparison.OrdinalIgnoreCase ) )
			return TryDecodeAddParticleControlPoint( evt.Cycle, options, out decoded );

		if ( name.Equals( "AE_CL_VSCRIPT_CALLBACK", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( string.IsNullOrWhiteSpace( options ) ) return false;
			decoded = new( Titanfall2AnimEventKind.ClientVScript, evt.Cycle, options.Trim() );
			return true;
		}

		if ( name.Equals( "AE_SV_VSCRIPT_CALLBACK", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( string.IsNullOrWhiteSpace( options ) ) return false;
			decoded = new( Titanfall2AnimEventKind.ServerVScript, evt.Cycle, options.Trim() );
			return true;
		}

		if ( name.Equals( "AE_WPN_FILLAMMO", StringComparison.OrdinalIgnoreCase ) )
		{
			decoded = new( Titanfall2AnimEventKind.FillAmmo, evt.Cycle, string.Empty );
			return true;
		}

		if ( name.Equals( "AE_WPN_READYTOFIRE", StringComparison.OrdinalIgnoreCase ) )
		{
			decoded = new( Titanfall2AnimEventKind.ReadyToFire, evt.Cycle, string.Empty );
			return true;
		}

		if ( TryParseReloadMilestone( name, out var milestone ) )
		{
			decoded = new( Titanfall2AnimEventKind.ReloadMilestone, evt.Cycle, string.Empty, Index: milestone );
			return true;
		}

		var simple = name.ToUpperInvariant() switch
		{
			"AE_WPN_SEGMENTED_RELOAD_ENTER_LOOP" => Titanfall2AnimEventKind.SegmentedEnterLoop,
			"AE_WPN_SEGMENTED_RELOAD_ADD_AMMO" => Titanfall2AnimEventKind.SegmentedAddAmmo,
			"AE_WPN_SEGMENTED_RELOAD_LOOP_LOCK_FIRE" => Titanfall2AnimEventKind.SegmentedLockFire,
			"AE_WPN_SEGMENTED_RELOAD_LOOP_CANRESTART" => Titanfall2AnimEventKind.SegmentedCanRestart,
			"AE_NPC_WEAPON_FIRE" => Titanfall2AnimEventKind.WeaponFire,
			"AE_NPC_WEAPON_DIRECTED_FIRE" => Titanfall2AnimEventKind.WeaponDirectedFire,
			"AE_MELEE_ATTACK" => Titanfall2AnimEventKind.MeleeAttack,
			_ => Titanfall2AnimEventKind.Unknown
		};

		if ( simple == Titanfall2AnimEventKind.Unknown ) return false;
		decoded = new( simple, evt.Cycle, options?.Trim() ?? string.Empty );
		return true;
	}

	static bool TryDecodeNumeric( int number, float cycle, out Titanfall2DecodedAnimEvent decoded )
	{
		decoded = default;
		if ( number == EventNumberFillAmmo )
		{
			decoded = new( Titanfall2AnimEventKind.FillAmmo, cycle, string.Empty );
			return true;
		}
		if ( number == EventNumberReadyToFire )
		{
			decoded = new( Titanfall2AnimEventKind.ReadyToFire, cycle, string.Empty );
			return true;
		}
		var milestone = number - EventNumberReloadMilestoneBase;
		if ( milestone is >= 1 and <= 5 )
		{
			decoded = new( Titanfall2AnimEventKind.ReloadMilestone, cycle, string.Empty, Index: milestone );
			return true;
		}
		return false;
	}

	static bool TryParseReloadMilestone( string name, out int milestone )
	{
		milestone = 0;
		const string prefix = "AE_WPN_RELOAD_MILESTONE_";
		if ( !name.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) || name.Length != prefix.Length + 1 )
			return false;
		var digit = name[prefix.Length] - '0';
		if ( digit is < 1 or > 5 ) return false;
		milestone = digit;
		return true;
	}

	static bool TryDecodeCreateParticle( float cycle, string options, out Titanfall2DecodedAnimEvent decoded )
	{
		decoded = default;
		if ( string.IsNullOrWhiteSpace( options ) ) return false;
		var parts = options.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		if ( parts.Length < 2 ) return false;
		var mode = parts[1];
		var attachment = parts.Length >= 3 ? parts[2] : null;
		decoded = new( Titanfall2AnimEventKind.CreateParticle, cycle, parts[0], mode, attachment );
		return true;
	}

	static bool TryDecodeAddParticleControlPoint( float cycle, string options, out Titanfall2DecodedAnimEvent decoded )
	{
		decoded = default;
		if ( string.IsNullOrWhiteSpace( options ) ) return false;
		var parts = options.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		if ( parts.Length < 4 || !int.TryParse( parts[1], out var index ) || index is < 0 or >= 64 ) return false;
		decoded = new( Titanfall2AnimEventKind.AddParticleControlPoint, cycle, parts[0], parts[2], parts[3], index );
		return true;
	}

	static string FirstToken( string options )
	{
		if ( string.IsNullOrWhiteSpace( options ) ) return null;
		var trimmed = options.TrimStart();
		var space = trimmed.IndexOfAny( [' ', '\t', '\r', '\n'] );
		return space < 0 ? trimmed : trimmed[..space];
	}
}
