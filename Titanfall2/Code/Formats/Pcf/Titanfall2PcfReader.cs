using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Titanfall2;

/// <summary>
/// Reads Titanfall 2's Source 1 PCF files. They use DMX binary encoding 5 and
/// the pcf revision 2 schema. The generic DMX tree is deliberately kept local
/// to this reader; mounted maps retain only the compact particle definitions.
/// </summary>
static class Titanfall2PcfReader
{
	const int MaximumStrings = 1_000_000;
	const int MaximumElements = 1_000_000;
	const int MaximumAttributes = 1_000_000;
	const int MaximumArrayItems = 4_000_000;
	const int MaximumBinaryBytes = 256 * 1024 * 1024;
	const int ArrayTypeOffset = 14;

	internal static bool TryReadDefinitions( byte[] bytes, string sourcePath,
		out IReadOnlyList<Titanfall2ParticleDefinition> definitions, out string error )
	{
		definitions = Array.Empty<Titanfall2ParticleDefinition>();
		error = null;
		try
		{
			var reader = new DmxReader( bytes );
			var root = reader.Read();
			if ( !root.TryGetElements( "particleSystemDefinitions", out var sourceDefinitions ) )
			{
				error = "PCF root has no particleSystemDefinitions array.";
				return false;
			}

			var parsed = new List<Titanfall2ParticleDefinition>( sourceDefinitions.Count );
			foreach ( var element in sourceDefinitions )
			{
				if ( element is null || string.IsNullOrWhiteSpace( element.Name ) ) continue;
				parsed.Add( ConvertDefinition( element, sourcePath ) );
			}
			definitions = parsed;
			return true;
		}
		catch ( Exception exception )
		{
			error = exception.Message;
			return false;
		}
	}

	static Titanfall2ParticleDefinition ConvertDefinition( DmxElement element, string sourcePath )
	{
		var definition = new Titanfall2ParticleDefinition
		{
			Name = element.Name,
			SourcePath = sourcePath,
			MaterialName = NormalizeMaterialName( element.GetString( "material" ) ),
			MaxParticles = Math.Clamp( element.GetInt( "max_particles", 100 ), 1, 1_000_000 ),
			WarmupTime = Math.Clamp( element.GetFloat( "warm-up time", 0f ), 0f, 30f ),
			// Source 1 defaults: 100000 units and 8 seconds. A system beyond its draw
			// distance is not drawn, and one that has not been drawn for the sleep time
			// stops simulating until it is visible again.
			MaxDrawDistance = Math.Clamp( element.GetFloat( "maximum draw distance", 100000f ), 0f, 100000f ),
			SleepWhenNotDrawnTime = Math.Clamp( element.GetFloat( "time to sleep when not drawn", 8f ), 0f, 3600f ),
			ColorHdrScale = Math.Clamp( element.GetFloat( "color HDR scale", 1f ), 0f, 64f ),
			ColorMinimum = element.GetColor( "color", RgbaColor.White ),
			ColorMaximum = element.GetColor( "color", RgbaColor.White ),
			RadiusMinimum = MathF.Max( 0.01f, element.GetFloat( "radius", 1f ) ),
			RadiusMaximum = MathF.Max( 0.01f, element.GetFloat( "radius", 1f ) ),
			AlphaMinimum = NormalizeAlpha( element.GetFloat( "alpha", 255f ) ),
			AlphaMaximum = NormalizeAlpha( element.GetFloat( "alpha", 255f ) )
		};

		if ( element.TryGetElements( "emitters", out var emitters ) )
		{
			foreach ( var emitter in emitters )
			{
				if ( emitter.GetBool( "mute", false ) || emitter.GetInt( "operator end cap state", 0 ) == 1 ) continue;
				var function = GetFunctionName( emitter );
				if ( function.Equals( "emit_continuously", StringComparison.OrdinalIgnoreCase ) )
				{
					definition.EmissionRate += MathF.Max( 0f, emitter.GetFloat( "emission_rate", 10f ) );
					definition.Looping = true;
					definition.EmissionStartTime = MathF.Max( 0f, emitter.GetFloat( "emission_start_time", 0f ) );
					definition.EmissionDuration = MathF.Max( 0f, emitter.GetFloat( "emission_duration", 0f ) );
				}
				else if ( function.Equals( "emit_instantaneously", StringComparison.OrdinalIgnoreCase ) )
				{
					definition.Burst += MathF.Max( 0f, emitter.GetFloat( "num_to_emit", 1f ) );
					definition.EmissionStartTime = MathF.Max( 0f, emitter.GetFloat( "emission_start_time", 0f ) );
				}
				else if ( function.Equals( "emit_instantaneously by distance", StringComparison.OrdinalIgnoreCase ) )
				{
					definition.BurstSpacing = MathF.Max( 0.01f, emitter.GetFloat( "spacing", 1f ) );
					definition.BurstMinimum = Math.Clamp( emitter.GetInt( "minimum count", 0 ), 0, 1_000_000 );
				}
				else if ( function.Equals( "emit over distance", StringComparison.OrdinalIgnoreCase ) )
				{
					var spacing = MathF.Max( 0.01f, emitter.GetFloat( "distance between emissions", 1f ) );
					definition.EmissionRateOverDistance += 100f / spacing;
					definition.EmissionStartTime = MathF.Max( definition.EmissionStartTime,
						emitter.GetFloat( "emission start time", emitter.GetFloat( "emission_start_time", 0f ) ) );
					definition.Looping = true;
				}
				else if ( function.Equals( "emit_noise", StringComparison.OrdinalIgnoreCase )
					|| function.Equals( "emit noise", StringComparison.OrdinalIgnoreCase ) )
				{
					var minRate = MathF.Max( 0f, emitter.GetFloat( "emission minimum", 0f ) );
					var maxRate = MathF.Max( 0f, emitter.GetFloat( "emission maximum", minRate ) );
					definition.EmissionRate += (minRate + maxRate) * 0.5f;
					definition.Looping = true;
				}
			}
		}

		if ( element.TryGetElements( "initializers", out var initializers ) )
		{
			foreach ( var initializer in initializers ) ApplyInitializer( definition, initializer );
		}
		if ( element.TryGetElements( "operators", out var operators ) )
		{
			foreach ( var particleOperator in operators ) ApplyOperator( definition, particleOperator );
			// Some collections also contain normal decay. Only end-cap-only
			// collections are meant to retain their particles until explicitly stopped.
			if ( operators.Any( particleOperator => !particleOperator.GetBool( "mute", false )
				&& particleOperator.GetInt( "operator end cap state", 0 ) != 1
				&& (GetFunctionName( particleOperator ).Equals( "Lifespan Decay", StringComparison.OrdinalIgnoreCase )
					|| GetFunctionName( particleOperator ).Equals( "Alpha Fade and Decay", StringComparison.OrdinalIgnoreCase )
					|| GetFunctionName( particleOperator ).Equals( "Alpha Fade and Decay for Tracers", StringComparison.OrdinalIgnoreCase )) ) )
				definition.EndCapLifetime = false;
		}
		if ( element.TryGetElements( "forces", out var forces ) )
		{
			foreach ( var force in forces ) ApplyForce( definition, force );
		}
		if ( element.TryGetElements( "renderers", out var renderers ) )
		{
			foreach ( var renderer in renderers ) ApplyRenderer( definition, renderer );
		}
		if ( element.TryGetElements( "children", out var children ) )
		{
			foreach ( var child in children )
			{
				if ( child.GetBool( "mute", false ) ) continue;
				var childName = child.GetString( "child", child.Name );
				if ( string.IsNullOrWhiteSpace( childName ) ) continue;
				// End caps run when their parent stops, never at collection creation.
				// Starting the resting-casing end cap here produces a second shell at the port.
				if ( child.GetBool( "end cap effect", false ) ) definition.EndCapChildren.Add( childName );
				else
				{
					definition.Children.Add( childName );
					var delay = MathF.Max( 0f, child.GetFloat( "delay", 0f ) );
					if ( delay > 0f ) definition.ChildDelays[childName] = delay;
				}
			}
		}

		if ( definition.Burst <= 0f && definition.BurstSpacing <= 0f && definition.EmissionRate <= 0f && definition.EmissionRateOverDistance <= 0f ) definition.Burst = 1f;
		if ( definition.LifetimeMaximum <= 0f ) definition.LifetimeMaximum = MathF.Max( definition.LifetimeMinimum, 1f );
		if ( definition.LifetimeMinimum <= 0f ) definition.LifetimeMinimum = definition.LifetimeMaximum;
		definition.Duration = MathF.Max( 0.05f, definition.LifetimeMaximum );
		return definition;
	}

	static void ApplyInitializer( Titanfall2ParticleDefinition definition, DmxElement initializer )
	{
		if ( initializer.GetBool( "mute", false ) || initializer.GetInt( "operator end cap state", 0 ) == 1 ) return;
		var function = GetFunctionName( initializer );
		if ( TryAddScalarRemap( definition, initializer, function, true ) ) return;
		if ( function.Equals( "Remap Particle Count to Scalar", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.CountRemaps.Add( new( initializer.GetInt( "output field", 3 ),
				initializer.GetFloat( "input minimum", 0f ), initializer.GetFloat( "input maximum", 1f ),
				initializer.GetFloat( "output minimum", 0f ), initializer.GetFloat( "output maximum", 1f ),
				initializer.GetBool( "output is scalar of initial random range", false ),
				initializer.GetBool( "only active within specified input range", false ), initializer.GetBool( "from end of list", false ) ) );
		}
		else if ( function.Equals( "Lifetime Random", StringComparison.OrdinalIgnoreCase ) )
		{
			var minimum = MathF.Max( 0.01f, initializer.GetFloat( "lifetime_min", 1f ) );
			var maximum = MathF.Max( 0.01f, initializer.GetFloat( "lifetime_max", minimum ) );
			definition.LifetimeMinimum = MathF.Min( minimum, maximum );
			definition.LifetimeMaximum = MathF.Max( minimum, maximum );
			definition.LifetimeExponent = ReadExponent( initializer, "lifetime_random_exponent" );
		}
		else if ( function.Equals( "Radius Random", StringComparison.OrdinalIgnoreCase ) )
		{
			var minimum = MathF.Max( 0f, initializer.GetFloat( "radius_min", 1f ) );
			var maximum = MathF.Max( 0f, initializer.GetFloat( "radius_max", minimum ) );
			definition.RadiusMinimum = MathF.Min( minimum, maximum );
			definition.RadiusMaximum = MathF.Max( minimum, maximum );
			definition.RadiusExponent = ReadExponent( initializer, "radius_random_exponent" );
		}
		else if ( function.Equals( "Alpha Random", StringComparison.OrdinalIgnoreCase ) )
		{
			var minimum = NormalizeAlpha( initializer.GetFloat( "alpha_min", 255f ) );
			var maximum = NormalizeAlpha( initializer.GetFloat( "alpha_max", 255f ) );
			definition.AlphaMinimum = MathF.Min( minimum, maximum );
			definition.AlphaMaximum = MathF.Max( minimum, maximum );
			definition.AlphaExponent = ReadExponent( initializer, "alpha_random_exponent" );
		}
		else if ( function.Equals( "Color Random", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.ColorMinimum = initializer.GetColor( "color1", RgbaColor.White );
			definition.ColorMaximum = initializer.GetColor( "color2", RgbaColor.White );
		}
		else if ( function.Equals( "Color Lit Per Particle", StringComparison.OrdinalIgnoreCase ) )
		{
			// Source 1 C_INIT_ColorLitPerParticle writes the tint from color1..color2
			// (default white), replacing the definition colour, then blends in the
			// lighting at the particle. Lighting comes from the renderer here; e.g. the
			// sp_training stone chips would otherwise keep the green editor colour.
			definition.ColorMinimum = initializer.GetColor( "color1", RgbaColor.White );
			definition.ColorMaximum = initializer.GetColor( "color2", RgbaColor.White );
		}
		else if ( function.Equals( "Position Modify Warp Random", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.PositionWarpMinimum = initializer.GetVector3( "warp min", Vector3.One );
			definition.PositionWarpMaximum = initializer.GetVector3( "warp max", definition.PositionWarpMinimum );
		}
		else if ( function.Equals( "Position Modify Offset Random", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.PositionMinimum += initializer.GetVector3( "offset min", Vector3.Zero );
			definition.PositionMaximum += initializer.GetVector3( "offset max", Vector3.Zero );
			definition.LocalPosition = initializer.GetBool( "offset in local space 0/1", definition.LocalPosition );
		}
		else if ( function.Equals( "Position Within Sphere Random", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.Shape = Titanfall2ParticleShape.Sphere;
			definition.ShapeMinimum = MathF.Max( 0f, initializer.GetFloat( "distance_min", 0f ) );
			definition.ShapeMaximum = MathF.Max( definition.ShapeMinimum, initializer.GetFloat( "distance_max", 0f ) );
			// Retail CreateWithinSphere uses the control point's forward/right/up
			// vectors directly (client 0x1806FE280). PositionOffset and VelocityRandom
			// use forward/left/up instead. Convert only this initializer's speed Y;
			// treating both bases alike sends muzzle fingers away from their centre.
			var localMinimum = initializer.GetVector3( "speed_in_local_coordinate_system_min", Vector3.Zero );
			var localMaximum = initializer.GetVector3( "speed_in_local_coordinate_system_max", Vector3.Zero );
			definition.VelocityMinimum += new Vector3( localMinimum.x, -localMaximum.y, localMinimum.z );
			definition.VelocityMaximum += new Vector3( localMaximum.x, -localMinimum.y, localMaximum.z );
			definition.LocalVelocity |= definition.VelocityMinimum != Vector3.Zero || definition.VelocityMaximum != Vector3.Zero;
		}
		else if ( function.Equals( "Position Within Box Random", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.Shape = Titanfall2ParticleShape.Box;
			definition.PositionMinimum += initializer.GetVector3( "min", Vector3.Zero );
			definition.PositionMaximum += initializer.GetVector3( "max", Vector3.Zero );
		}
		else if ( function.Equals( "Position Along Ring", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.Shape = Titanfall2ParticleShape.Ring;
			definition.ShapeMaximum = MathF.Max( 0f, initializer.GetFloat( "initial radius", 50f ) );
			definition.ShapeThickness = MathF.Max( 0f, initializer.GetFloat( "thickness", 0f ) );
		}
		else if ( function.StartsWith( "Position Along Path", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.Path = ReadPath( initializer, function.Contains( "Sequential", StringComparison.OrdinalIgnoreCase ), false );
		}
		else if ( function.Contains( "Velocity", StringComparison.OrdinalIgnoreCase ) )
		{
			var minimum = initializer.GetVector3( "output minimum",
				initializer.GetVector3( "velocity_min",
					initializer.GetVector3( "speed_in_local_coordinate_system_min", Vector3.Zero ) ) );
			var maximum = initializer.GetVector3( "output maximum",
				initializer.GetVector3( "velocity_max",
					initializer.GetVector3( "speed_in_local_coordinate_system_max", minimum ) ) );
			definition.VelocityMinimum += minimum;
			definition.VelocityMaximum += maximum;
			definition.LocalVelocity |= initializer.GetBool( "Apply Velocity in Local Space (0/1)", false )
				|| initializer.GetBool( "apply velocity in local space (0/1)", false )
				|| initializer.GetVector3( "speed_in_local_coordinate_system_min", Vector3.Zero ) != Vector3.Zero
				|| initializer.GetVector3( "speed_in_local_coordinate_system_max", Vector3.Zero ) != Vector3.Zero;
		}
		else if ( function.Equals( "Trail Length Random", StringComparison.OrdinalIgnoreCase ) )
		{
			var minimum = MathF.Max( 0f, initializer.GetFloat( "length_min", 0.1f ) );
			var maximum = MathF.Max( 0f, initializer.GetFloat( "length_max", minimum ) );
			definition.TrailMinimum = MathF.Min( minimum, maximum );
			definition.TrailMaximum = MathF.Max( minimum, maximum );
			definition.TrailExponent = ReadExponent( initializer, "length_random_exponent" );
		}
		else if ( function.Equals( "Rotation Random", StringComparison.OrdinalIgnoreCase ) )
		{
			var initial = initializer.GetFloat( "rotation_initial", 0f );
			var minimum = initializer.GetFloat( "rotation_offset_min", 0f );
			// C_INIT_RandomRotation's retail descriptor defaults the maximum to 360.
			var maximum = initializer.GetFloat( "rotation_offset_max", 360f );
			definition.RotationMinimum = initial + MathF.Min( minimum, maximum );
			definition.RotationMaximum = initial + MathF.Max( minimum, maximum );
		}
		else if ( function.Equals( "Rotation Yaw Random", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.YawMinimum = initializer.GetFloat( "yaw_initial", definition.YawMinimum );
			definition.YawMaximum = initializer.GetFloat( "yaw_offset_max", definition.YawMinimum );
		}
		else if ( function.Equals( "Rotation Yaw Flip Random", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.RandomYawFlip = true;
		}
		else if ( function.Equals( "Rotation Speed Random", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.RotationRateMinimum = initializer.GetFloat( "rotation_speed_random_min", 0f );
			definition.RotationRateMaximum = initializer.GetFloat( "rotation_speed_random_max", definition.RotationRateMinimum );
		}
		else if ( function.Equals( "Normal Align to CP", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.NormalAlignToControlPoint = true;
		}
		else if ( function.Equals( "Scalar Random", StringComparison.OrdinalIgnoreCase ) )
		{
			var minimum = initializer.GetFloat( "min", 0f );
			var maximum = initializer.GetFloat( "max", minimum );
			var outputField = initializer.GetInt( "output field", 3 );
			// Alpha2 is a Titanfall extension multiplied into normal alpha. s&box
			// has one alpha channel, so preserve the combined result.
			if ( outputField is 7 or 16 )
			{
				definition.AlphaMultiplierMinimum *= minimum;
				definition.AlphaMultiplierMaximum *= maximum;
			}
			else if ( outputField == 3 )
			{
				// RandomScalar writes its output; it does not multiply the default
				// collection radius (Cold War stores 32 but initializes it to 0.8).
				definition.RadiusMinimum = MathF.Min( minimum, maximum );
				definition.RadiusMaximum = MathF.Max( minimum, maximum );
				definition.RadiusMultiplierMinimum = definition.RadiusMultiplierMaximum = 1f;
				definition.RadiusExponent = ReadExponent( initializer, "exponent" );
			}
			else if ( outputField == 12 )
			{
				definition.YawMinimum = minimum;
				definition.YawMaximum = maximum;
			}
		}
		else if ( function.Equals( "Remap Noise to Scalar", StringComparison.OrdinalIgnoreCase ) )
		{
			// Retail C_INIT_CreationNoise (client 0x1806D7C20) defaults output field to 3 (Radius).
			var minimum = initializer.GetFloat( "output minimum", 0f );
			var maximum = initializer.GetFloat( "output maximum", 1f );
			var outputField = initializer.GetInt( "output field", 3 );
			if ( outputField is 7 or 16 )
			{
				definition.AlphaMultiplierMinimum *= MathF.Min( minimum, maximum );
				definition.AlphaMultiplierMaximum *= MathF.Max( minimum, maximum );
			}
			else if ( outputField == 3 )
			{
				definition.RadiusMinimum = MathF.Max( 0f, MathF.Min( minimum, maximum ) );
				definition.RadiusMaximum = MathF.Max( definition.RadiusMinimum, MathF.Max( minimum, maximum ) );
				definition.RadiusMultiplierMinimum = definition.RadiusMultiplierMaximum = 1f;
			}
			else if ( outputField == 10 )
			{
				definition.TrailMinimum = MathF.Max( 0f, MathF.Min( minimum, maximum ) );
				definition.TrailMaximum = MathF.Max( definition.TrailMinimum, MathF.Max( minimum, maximum ) );
			}
		}
		else if ( function.Equals( "Move Particles Between 2 Control Points", StringComparison.OrdinalIgnoreCase ) )
		{
			// Retail C_INIT_MoveBetweenPoints (client 0x1806DCCF0): launches tracers from CP0 toward end CP.
			var minSpeed = MathF.Max( 0.01f, initializer.GetFloat( "minimum speed", 1f ) );
			var maxSpeed = MathF.Max( minSpeed, initializer.GetFloat( "maximum speed", minSpeed ) );
			definition.MoveBetweenPoints = new(
				Math.Clamp( initializer.GetInt( "end control point", 1 ), 0, 63 ),
				minSpeed, maxSpeed,
				initializer.GetFloat( "start offset", 0f ),
				initializer.GetFloat( "end offset", 0f ),
				initializer.GetBool( "bias lifetime by trail length", false ) );
		}
		else if ( function.Equals( "Sequence Random", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.SequenceMinimum = initializer.GetInt( "sequence_min", 0 );
			definition.SequenceMaximum = Math.Max( definition.SequenceMinimum, initializer.GetInt( "sequence_max", definition.SequenceMinimum ) );
		}
	}

	static float ReadExponent( DmxElement source, string name ) => Math.Clamp( source.GetFloat( name, 1f ), 0.0001f, 1000f );

	static ParticleRandomFadeDefinition ReadRandomFade( DmxElement source, string direction ) => new(
		source.GetFloat( $"fade {direction} time min", 0.25f ), source.GetFloat( $"fade {direction} time max", 0.25f ),
		source.GetFloat( $"fade {direction} time exponent", 1f ), source.GetBool( "proportional 0/1", source.GetBool( "proportional", true ) ) );

	static bool TryAddScalarRemap( Titanfall2ParticleDefinition definition, DmxElement source, string function, bool initialOnly )
	{
		// Retail field 8 is creation time in collection time, not particle age.
		// SMR uses this to bring in its exhaust over the first 0.3 seconds.
		if ( function.Equals( "Remap Scalar", StringComparison.OrdinalIgnoreCase ) && source.GetInt( "input field", 7 ) == 8 )
		{
			definition.ScalarRemaps.Add( new( -1, 0, -1, source.GetInt( "output field", 3 ),
				source.GetFloat( "input minimum", 0f ), source.GetFloat( "input maximum", 1f ),
				source.GetFloat( "output minimum", 0f ), source.GetFloat( "output maximum", 1f ),
				source.GetBool( "output is scalar of initial random range", false ), initialOnly, 8,
				source.GetBool( "output is scalar of current value", false ) ) );
			return true;
		}
		var distance = function.Equals( "Remap Distance Between Two Control Points to Scalar", StringComparison.OrdinalIgnoreCase );
		var scalar = function.Equals( "Remap Control Point to Scalar", StringComparison.OrdinalIgnoreCase );
		if ( !distance && !scalar ) return false;
		definition.ScalarRemaps.Add( new(
			Math.Clamp( source.GetInt( distance ? "first control point" : "input control point number", 0 ), 0, 63 ),
			Math.Clamp( source.GetInt( "input field", 0 ), 0, 2 ),
			distance ? Math.Clamp( source.GetInt( "second control point", 1 ), 0, 63 ) : -1,
			source.GetInt( "output field", 3 ),
			source.GetFloat( distance ? "distance minimum" : "input minimum", 0f ), source.GetFloat( distance ? "distance maximum" : "input maximum", 1f ),
			source.GetFloat( "output minimum", 0f ), source.GetFloat( "output maximum", 1f ),
			source.GetBool( "output is scalar of initial random range", false ), initialOnly,
			ScaleCurrent: source.GetBool( "output is scalar of current value", false ) ) );
		return true;
	}

	static void ApplyOperator( Titanfall2ParticleDefinition definition, DmxElement particleOperator )
	{
		if ( particleOperator.GetBool( "mute", false ) ) return;
		var function = GetFunctionName( particleOperator );
		if ( TryAddScalarRemap( definition, particleOperator, function, false ) ) return;
		if ( particleOperator.GetInt( "operator end cap state", 0 ) == 1 )
		{
			// End-cap fade/decay runs only after an effect is stopped. Applying it
			// during normal simulation makes persistent light cards disappear.
			if ( function.Equals( "Lifespan Decay", StringComparison.OrdinalIgnoreCase )
				|| function.Equals( "Alpha Fade and Decay", StringComparison.OrdinalIgnoreCase ) )
				definition.EndCapLifetime = true;
			return;
		}
		if ( function.Equals( "Movement Basic", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.Damping = MathF.Max( definition.Damping, particleOperator.GetFloat( "drag", 0f ) );
			definition.Gravity += particleOperator.GetVector3( "gravity", Vector3.Zero );
		}
		else if ( function.Equals( "Movement Lock to Control Point", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.LockControlPoint = Math.Clamp( particleOperator.GetInt( "control_point_number", 0 ), 0, 63 );
			definition.LockRotation = particleOperator.GetBool( "lock rotation", false );
			definition.LockDistanceFade = MathF.Max( 0f, particleOperator.GetFloat( "distance fade range", 0f ) );
		}
		else if ( function.Equals( "Movement Maintain Position Along Path", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.Path = ReadPath( particleOperator, true, true );
		}
		else if ( function.Equals( "Remap Distance to Control Point to Scalar", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.DistanceRemaps.Add( new(
				Math.Clamp( particleOperator.GetInt( "control point", 0 ), 0, 63 ),
				particleOperator.GetInt( "output field", 3 ),
				particleOperator.GetFloat( "distance minimum", 0f ), particleOperator.GetFloat( "distance maximum", 128f ),
				particleOperator.GetFloat( "output minimum", 0f ), particleOperator.GetFloat( "output maximum", 1f ),
				particleOperator.GetBool( "output is scalar of initial random range", false ) ) );
		}
		else if ( function.Equals( "Set Control Point To Player", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.PlayerControlPoint = Math.Clamp( particleOperator.GetInt( "control point number", 1 ), 0, 63 );
		}
		else if ( function.Equals( "Stop Effect after Duration", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.StopDuration = MathF.Max( 0.05f, particleOperator.GetFloat( "duration", 1f ) );
			definition.StopDurationControlPoint = particleOperator.GetInt( "Control Point to Scale Duration", -1 );
		}
		else if ( function.Equals( "Remap Control Point to Vector", StringComparison.OrdinalIgnoreCase )
			&& particleOperator.GetInt( "output field", 0 ) == 6 )
		{
			definition.ColorRemaps.Add( new(
				Math.Clamp( particleOperator.GetInt( "input control point number", 0 ), 0, 63 ),
				particleOperator.GetVector3( "input minimum", Vector3.Zero ), particleOperator.GetVector3( "input maximum", Vector3.One ),
				particleOperator.GetVector3( "output minimum", Vector3.Zero ), particleOperator.GetVector3( "output maximum", Vector3.One ) ) );
		}
		else if ( function.Equals( "Set Control Point Positions", StringComparison.OrdinalIgnoreCase ) )
		{
			var names = new[] { "First", "Second", "Third", "Fourth" };
			for ( var index = 0; index < names.Length; index++ )
			{
				var number = particleOperator.GetInt( $"{names[index]} Control Point Number", index + 1 );
				var position = particleOperator.GetVector3( $"{names[index]} Control Point Location", Vector3.Zero );
				if ( number > 0 && number < 64 ) definition.ControlPoints.Add( new( number, position ) );
			}
		}
		else if ( function.Equals( "Alpha Fade and Decay", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.AlphaFade = new ParticleFadeDefinition(
				particleOperator.GetFloat( "start_fade_in_time", 0f ),
				particleOperator.GetFloat( "end_fade_in_time", 0.15f ),
				particleOperator.GetFloat( "start_fade_out_time", 0.75f ),
				particleOperator.GetFloat( "end_fade_out_time", 1f ) );
		}
		else if ( function.Equals( "Alpha Fade and Decay for Tracers", StringComparison.OrdinalIgnoreCase ) )
		{
			// Retail C_OP_FadeAndKillForTracers (client 0x18065EDF0) defaults: 0..0.5 fade-in, 0.5..1 fade-out.
			definition.AlphaFade = new ParticleFadeDefinition(
				particleOperator.GetFloat( "start_fade_in_time", 0f ),
				particleOperator.GetFloat( "end_fade_in_time", 0.5f ),
				particleOperator.GetFloat( "start_fade_out_time", 0.5f ),
				particleOperator.GetFloat( "end_fade_out_time", 1f ) );
		}
		else if ( function.Equals( "Alpha Fade In Simple", StringComparison.OrdinalIgnoreCase ) )
		{
			var fade = definition.AlphaFade ?? new ParticleFadeDefinition( 0f, 0f, 1f, 1f );
			var duration = Math.Clamp( particleOperator.GetFloat( "proportional fade in time", 0.25f ), 0f, 1f );
			definition.AlphaFade = fade with { FadeInStart = 0f, FadeInEnd = duration };
		}
		else if ( function.Equals( "Alpha Fade Out Simple", StringComparison.OrdinalIgnoreCase ) )
		{
			var fade = definition.AlphaFade ?? new ParticleFadeDefinition( 0f, 0f, 1f, 1f );
			var duration = Math.Clamp( particleOperator.GetFloat( "proportional fade out time", 0.25f ), 0f, 1f );
			definition.AlphaFade = fade with { FadeOutStart = 1f - duration, FadeOutEnd = 1f };
		}
		else if ( function.Equals( "Alpha Fade In Random", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.RandomFadeIn = ReadRandomFade( particleOperator, "in" );
		}
		else if ( function.Equals( "Alpha Fade Out Random", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.RandomFadeOut = ReadRandomFade( particleOperator, "out" );
		}
		else if ( function.Equals( "Radius Scale", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.RadiusScale = new ParticleScaleDefinition(
				particleOperator.GetFloat( "start_time", 0f ),
				particleOperator.GetFloat( "end_time", 1f ),
				particleOperator.GetFloat( "radius_start_scale", particleOperator.GetFloat( "start_scale", 1f ) ),
				particleOperator.GetFloat( "radius_end_scale", particleOperator.GetFloat( "end_scale", 1f ) ) );
		}
		else if ( function.Equals( "Oscillate Vector", StringComparison.OrdinalIgnoreCase )
			&& particleOperator.GetInt( "oscillation field", 0 ) == 0 && particleOperator.GetInt( "operator end cap state", 0 ) != 1 )
		{
			// Source 1 C_OP_OscillateVector defaults. Retail PCFs only oscillate position.
			definition.Oscillations.Add( new ParticleOscillationDefinition(
				particleOperator.GetVector3( "oscillation rate min", Vector3.Zero ),
				particleOperator.GetVector3( "oscillation rate max", Vector3.Zero ),
				particleOperator.GetVector3( "oscillation frequency min", Vector3.One ),
				particleOperator.GetVector3( "oscillation frequency max", Vector3.One ),
				particleOperator.GetBool( "proportional 0/1", true ),
				particleOperator.GetBool( "start/end proportional", true ),
				particleOperator.GetFloat( "start time min", 0f ), particleOperator.GetFloat( "start time max", 0f ),
				particleOperator.GetFloat( "end time min", 1f ), particleOperator.GetFloat( "end time max", 1f ),
				particleOperator.GetFloat( "oscillation multiplier", 2f ),
				particleOperator.GetFloat( "oscillation start phase", 0.5f ) ) );
		}
		else if ( function.Equals( "Rotation Spin Roll", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.RotationRate = particleOperator.GetFloat( "spin_rate_degrees", 0f );
		}
		else if ( function.Equals( "Color Fade", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.ColorFade = particleOperator.GetColor( "color_fade", definition.ColorMaximum );
			definition.ColorFadeStart = particleOperator.GetFloat( "fade_start_time", 0f );
			definition.ColorFadeEnd = particleOperator.GetFloat( "fade_end_time", 1f );
		}
		else if ( function.Equals( "Graph Scalar", StringComparison.OrdinalIgnoreCase ) )
		{
			var points = particleOperator.GetVector2Array( "graph" );
			if ( points.Count > 0 )
			{
				// Retail C_OP_GraphScalar (client 0x180661320) defaults output field to 3 (Radius).
				definition.ScalarGraphs.Add( new ParticleScalarGraphDefinition(
					particleOperator.GetInt( "output field", 3 ),
					particleOperator.GetInt( "output op", 0 ),
					particleOperator.GetFloat( "output minimum", 0f ),
					particleOperator.GetFloat( "output maximum", 1f ),
					particleOperator.GetBool( "graph time is in lifespans", true ),
					particleOperator.GetBool( "graph loop", false ),
					MathF.Max( 0.001f, particleOperator.GetFloat( "graph time", 1f ) ),
					points ) );
			}
		}
	}

	static ParticlePathDefinition ReadPath( DmxElement element, bool sequential, bool maintain ) => new(
		Math.Clamp( element.GetInt( "start control point number", 0 ), 0, 63 ),
		Math.Clamp( element.GetInt( "end control point number", 1 ), 0, 63 ),
		Math.Clamp( element.GetInt( "particles to map from start to end", 100 ), 2, 4096 ),
		sequential, maintain, element.GetBool( "use existing particle count", false ) );

	static void ApplyForce( Titanfall2ParticleDefinition definition, DmxElement force )
	{
		if ( force.GetBool( "mute", false ) || force.GetInt( "operator end cap state", 0 ) == 1 ) return;
		var function = GetFunctionName( force );
		if ( function.Contains( "Gravity", StringComparison.OrdinalIgnoreCase ) )
			definition.Gravity += force.GetVector3( "gravity", new Vector3( 0f, 0f, -100f ) );
		else if ( function.Contains( "Drag", StringComparison.OrdinalIgnoreCase ) )
			definition.Damping = MathF.Max( definition.Damping, force.GetFloat( "drag", 0f ) );
	}

	static void ApplyRenderer( Titanfall2ParticleDefinition definition, DmxElement renderer )
	{
		if ( renderer.GetBool( "mute", false ) ) return;
		var function = GetFunctionName( renderer );
		if ( function.Contains( "sprite_trail", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.Renderer |= Titanfall2ParticleRenderer.Trail;
			definition.AnimationRate = MathF.Max( 0f, renderer.GetFloat( "animation rate", definition.AnimationRate ) );
			definition.TrailRenderMinimum = MathF.Max( 0f, renderer.GetFloat( "min length", 0f ) );
			definition.TrailRenderMaximum = MathF.Max( definition.TrailRenderMinimum, renderer.GetFloat( "max length", 2000f ) );
			definition.TrailFadeInTime = MathF.Max( 0f, renderer.GetFloat( "length fade in time", 0f ) );
			definition.ConstrainRadiusToTrail = renderer.GetBool( "constrain radius to length", true );
			definition.TrailIgnoreDeltaTime = renderer.GetBool( "ignore delta time", false );
		}
		else if ( function.Contains( "rope", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.Renderer |= Titanfall2ParticleRenderer.Rope;
			definition.RopeTextureScale = MathF.Max( 0f, renderer.GetFloat( "texel_size", 1f / 128f ) );
			definition.RopeTextureScroll = renderer.GetFloat( "texture_scroll_rate", 0f );
			definition.RopeTextureOffset = renderer.GetFloat( "texture_offset", 0f );
			definition.RopeSubdivisions = Math.Clamp( renderer.GetInt( "subdivision_count", 1 ), 1, 8 );
		}
		else if ( function.Contains( "sprite", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.Renderer |= Titanfall2ParticleRenderer.Sprite;
			definition.AnimationRate = MathF.Max( 0f, renderer.GetFloat( "animation rate", 1f ) );
			definition.AnimationFitLifetime = renderer.GetBool( "animation_fit_lifetime", false );
			definition.OrientationType = renderer.GetInt( "orientation_type", 0 );
			definition.DepthFeather = MathF.Max( 0f, renderer.GetFloat( "soft particles", 0f ) );
		}
		else if ( function.Contains( "model", StringComparison.OrdinalIgnoreCase ) )
		{
			definition.Renderer |= Titanfall2ParticleRenderer.Model;
			definition.ModelName = NormalizeModelName( renderer.GetString( "sequence 0 model" ) );
			definition.OrientModelZToNormal = renderer.GetBool( "orient model z to normal", false );
			definition.ModelPitchDegrees = renderer.GetFloat( "Model-space pitch degrees", 0f );
			definition.ModelYawDegrees = renderer.GetFloat( "Model-space yaw degrees", 0f );
			definition.ModelRollDegrees = renderer.GetFloat( "Model-space roll degrees", 0f );
		}
		else if ( function.Contains( "light source", StringComparison.OrdinalIgnoreCase ) && !renderer.GetBool( "mute", false ) )
		{
			definition.Renderer |= Titanfall2ParticleRenderer.Light;
			definition.LightRadiusScale = MathF.Max( 0.01f, renderer.GetFloat( "radius scale", 1f ) );
			definition.LightColorScale = MathF.Max( 0f, renderer.GetFloat( "color scale", 1f ) );
			definition.LightColorByAlpha = renderer.GetBool( "color scale by alpha", false );
		}
		if ( function.Contains( "sprite", StringComparison.OrdinalIgnoreCase ) )
		{
			var distanceMin = renderer.GetFloat( "Visibility input distance minimum", 0f );
			var distanceMax = renderer.GetFloat( "Visibility input distance maximum", 0f );
			var dotMin = renderer.GetFloat( "Visibility input dot minimum", 0f );
			var dotMax = renderer.GetFloat( "Visibility input dot maximum", 0f );
			var cullBackFacing = renderer.GetBool( "cull system when CP normal faces away from camera", false );
			if ( distanceMin != distanceMax || dotMin != dotMax || cullBackFacing )
				definition.Visibility = new( Math.Clamp( renderer.GetInt( "Visibility Proxy Input Control Point Number", 0 ), 0, 63 ),
					distanceMin, distanceMax, dotMin, dotMax, cullBackFacing );
		}
	}

	static string GetFunctionName( DmxElement element ) => element?.GetString( "functionName", element.Name ) ?? string.Empty;

	// PCF root/Alpha Random values use the byte range even when the value is 1.
	// Scalar operators use normalized values through a separate path.
	static float NormalizeAlpha( float value ) => Math.Clamp( value / 255f, 0f, 1f );

	static string NormalizeMaterialName( string value )
	{
		if ( string.IsNullOrWhiteSpace( value ) ) return string.Empty;
		var normalized = value.Replace( '\\', '/' ).Trim().Trim( '"' ).TrimStart( '/' );
		if ( normalized.StartsWith( "materials/", StringComparison.OrdinalIgnoreCase ) ) normalized = normalized[10..];
		if ( normalized.EndsWith( ".vmt", StringComparison.OrdinalIgnoreCase ) ) normalized = normalized[..^4];
		return normalized;
	}

	static string NormalizeModelName( string value )
	{
		if ( string.IsNullOrWhiteSpace( value ) ) return string.Empty;
		var normalized = value.Replace( '\\', '/' ).Trim().Trim( '"' ).TrimStart( '/' );
		if ( !normalized.StartsWith( "models/", StringComparison.OrdinalIgnoreCase ) ) normalized = "models/" + normalized;
		return normalized;
	}

	sealed class DmxReader
	{
		readonly byte[] _bytes;
		int _position;
		string[] _strings;
		DmxElement[] _elements;

		internal DmxReader( byte[] bytes ) => _bytes = bytes ?? throw new ArgumentNullException( nameof( bytes ) );

		internal DmxElement Read()
		{
			ReadHeader();
			var stringCount = ReadCount( MaximumStrings, "DMX string" );
			_strings = new string[stringCount];
			for ( var index = 0; index < _strings.Length; index++ ) _strings[index] = ReadCString();

			var elementCount = ReadCount( MaximumElements, "DMX element" );
			_elements = new DmxElement[elementCount];
			for ( var index = 0; index < _elements.Length; index++ )
			{
				var type = ReadStringReference();
				var name = ReadStringReference();
				Ensure( 16 );
				_position += 16; // DmObjectId_t / GUID, unused by PCF conversion.
				_elements[index] = new DmxElement( name, type );
			}

			foreach ( var element in _elements )
			{
				var attributeCount = ReadCount( MaximumAttributes, "DMX attribute" );
				for ( var index = 0; index < attributeCount; index++ )
				{
					var name = ReadStringReference();
					var encodedType = ReadByte();
					var isArray = encodedType >= ArrayTypeOffset;
					var type = isArray ? encodedType - ArrayTypeOffset : encodedType;
					if ( type < 1 || type > 14 ) throw new InvalidDataException( $"Unsupported DMX attribute type {encodedType}." );
					var count = isArray ? ReadCount( MaximumArrayItems, "DMX array" ) : 1;
					var value = ReadAttributeValue( type, isArray, count );
					element.Attributes[name] = new DmxAttribute( type, isArray, value );
				}
			}
			if ( _elements.Length == 0 ) throw new InvalidDataException( "DMX contains no elements." );
			return _elements[0];
		}

		void ReadHeader()
		{
			var maximum = Math.Min( _bytes.Length, 512 );
			var headerEnd = -1;
			for ( var index = 0; index + 4 < maximum; index++ )
			{
				if ( _bytes[index] == (byte)'-' && _bytes[index + 1] == (byte)'-' && _bytes[index + 2] == (byte)'>'
					&& _bytes[index + 3] == (byte)'\n' && _bytes[index + 4] == 0 )
				{
					headerEnd = index + 5;
					break;
				}
			}
			if ( headerEnd < 0 ) throw new InvalidDataException( "PCF has no terminated DMX header." );
			var header = Encoding.ASCII.GetString( _bytes, 0, headerEnd - 2 );
			if ( !header.Contains( "dmx encoding binary 5 format pcf 2", StringComparison.OrdinalIgnoreCase ) )
				throw new InvalidDataException( $"Unsupported PCF DMX header '{header.Trim()}'." );
			_position = headerEnd;
		}

		object ReadAttributeValue( int type, bool isArray, int count )
		{
			if ( type == 1 )
			{
				var values = new DmxElement[count];
				for ( var index = 0; index < values.Length; index++ )
				{
					var elementIndex = ReadInt32();
					if ( elementIndex == -1 ) continue;
					if ( elementIndex == -2 )
					{
						_ = ReadCString();
						continue;
					}
					if ( elementIndex < 0 || elementIndex >= _elements.Length )
						throw new InvalidDataException( $"DMX element reference {elementIndex} is invalid." );
					values[index] = _elements[elementIndex];
				}
				return isArray ? values : values[0];
			}
			if ( type == 5 )
			{
				var values = new string[count];
				for ( var index = 0; index < values.Length; index++ )
					values[index] = isArray ? ReadCString() : ReadStringReference();
				return isArray ? values : values[0];
			}
			if ( type == 6 )
			{
				var values = new byte[count][];
				for ( var index = 0; index < values.Length; index++ )
				{
					var length = ReadCount( MaximumBinaryBytes, "DMX binary" );
					Ensure( length );
					values[index] = _bytes.AsSpan( _position, length ).ToArray();
					_position += length;
				}
				return isArray ? values : values[0];
			}

			var result = new object[count];
			for ( var index = 0; index < result.Length; index++ ) result[index] = ReadFixedValue( type );
			return isArray ? result : result[0];
		}

		object ReadFixedValue( int type ) => type switch
		{
			2 => ReadInt32(),
			3 => ReadSingle(),
			4 => ReadByte() != 0,
			7 => ReadInt32() / 10000f,
			8 => new RgbaColor( ReadByte(), ReadByte(), ReadByte(), ReadByte() ),
			9 => new Vector2( ReadSingle(), ReadSingle() ),
			10 => new Vector3( ReadSingle(), ReadSingle(), ReadSingle() ),
			11 => new Vector4( ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle() ),
			12 => new Vector3( ReadSingle(), ReadSingle(), ReadSingle() ),
			13 => new Vector4( ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle() ),
			14 => ReadMatrix(),
			_ => throw new InvalidDataException( $"Unsupported fixed DMX type {type}." )
		};

		float[] ReadMatrix()
		{
			var matrix = new float[16];
			for ( var index = 0; index < matrix.Length; index++ ) matrix[index] = ReadSingle();
			return matrix;
		}

		string ReadStringReference()
		{
			var index = ReadInt32();
			if ( index < 0 || index >= _strings.Length ) throw new InvalidDataException( $"DMX string reference {index} is invalid." );
			return _strings[index];
		}

		string ReadCString()
		{
			var start = _position;
			while ( _position < _bytes.Length && _bytes[_position] != 0 ) _position++;
			if ( _position >= _bytes.Length ) throw new EndOfStreamException( "DMX string is not terminated." );
			var value = Encoding.UTF8.GetString( _bytes, start, _position - start );
			_position++;
			return value;
		}

		int ReadCount( int maximum, string label )
		{
			var count = ReadInt32();
			if ( count < 0 || count > maximum ) throw new InvalidDataException( $"Invalid {label} count {count}." );
			return count;
		}

		byte ReadByte()
		{
			Ensure( 1 );
			return _bytes[_position++];
		}

		int ReadInt32()
		{
			Ensure( 4 );
			var value = BinaryPrimitives.ReadInt32LittleEndian( _bytes.AsSpan( _position, 4 ) );
			_position += 4;
			return value;
		}

		float ReadSingle() => BitConverter.Int32BitsToSingle( ReadInt32() );

		void Ensure( int length )
		{
			if ( length < 0 || _position < 0 || _position > _bytes.Length - length )
				throw new EndOfStreamException( $"PCF ended at byte {_position} while reading {length} bytes." );
		}
	}

	sealed class DmxElement( string name, string type )
	{
		internal string Name { get; } = name;
		internal string Type { get; } = type;
		internal Dictionary<string, DmxAttribute> Attributes { get; } = new( StringComparer.OrdinalIgnoreCase );

		internal bool TryGetElements( string name, out IReadOnlyList<DmxElement> values )
		{
			values = Array.Empty<DmxElement>();
			if ( !Attributes.TryGetValue( name, out var attribute ) || attribute.Type != 1 ) return false;
			if ( attribute.Value is DmxElement[] array )
			{
				values = array.Where( static value => value is not null ).ToArray();
				return true;
			}
			if ( attribute.Value is DmxElement value )
			{
				values = [value];
				return true;
			}
			return false;
		}

		internal string GetString( string name, string fallback = "" ) =>
			Attributes.TryGetValue( name, out var attribute ) && attribute.Value is string value ? value : fallback;

		internal int GetInt( string name, int fallback = 0 )
		{
			if ( !Attributes.TryGetValue( name, out var attribute ) ) return fallback;
			return attribute.Value switch
			{
				int value => value,
				float value => (int)value,
				bool value => value ? 1 : 0,
				_ => fallback
			};
		}

		internal float GetFloat( string name, float fallback = 0f )
		{
			if ( !Attributes.TryGetValue( name, out var attribute ) ) return fallback;
			return attribute.Value switch
			{
				float value => value,
				int value => value,
				bool value => value ? 1f : 0f,
				_ => fallback
			};
		}

		internal bool GetBool( string name, bool fallback = false )
		{
			if ( !Attributes.TryGetValue( name, out var attribute ) ) return fallback;
			return attribute.Value switch
			{
				bool value => value,
				int value => value != 0,
				float value => MathF.Abs( value ) > float.Epsilon,
				_ => fallback
			};
		}

		internal Vector3 GetVector3( string name, Vector3 fallback ) =>
			Attributes.TryGetValue( name, out var attribute ) && attribute.Value is Vector3 value ? value : fallback;

		internal IReadOnlyList<Vector2> GetVector2Array( string name )
		{
			if ( !Attributes.TryGetValue( name, out var attribute ) ) return Array.Empty<Vector2>();
			if ( attribute.Value is object[] values )
				return values.OfType<Vector2>().OrderBy( static value => value.x ).ToArray();
			if ( attribute.Value is Vector2 value ) return [value];
			return Array.Empty<Vector2>();
		}

		internal RgbaColor GetColor( string name, RgbaColor fallback ) =>
			Attributes.TryGetValue( name, out var attribute ) && attribute.Value is RgbaColor value ? value : fallback;
	}

	readonly record struct DmxAttribute( int Type, bool IsArray, object Value );
}

internal enum Titanfall2ParticleShape
{
	Point,
	Box,
	Sphere,
	Ring
}

[Flags]
internal enum Titanfall2ParticleRenderer
{
	Unsupported = 0,
	Sprite = 1 << 0,
	Trail = 1 << 1,
	Model = 1 << 2,
	Light = 1 << 3,
	Rope = 1 << 4
}

internal readonly record struct RgbaColor( byte R, byte G, byte B, byte A )
{
	internal static RgbaColor White => new( 255, 255, 255, 255 );
}

internal readonly record struct ParticleRandomFadeDefinition( float Minimum, float Maximum, float Exponent, bool Proportional );
internal readonly record struct ParticleControlScalarDefinition( int ControlPoint, int Component, int EndPoint, int Field, float InputMin, float InputMax, float OutputMin, float OutputMax, bool ScaleInitial, bool InitialOnly, int InputAttribute = -1, bool ScaleCurrent = false )
{
	internal float ApplyOutput( float remapped, float initial, float current ) =>
		remapped * (ScaleInitial ? initial : ScaleCurrent ? current : 1f);
}
internal readonly record struct ParticleCountRemapDefinition( int Field, float InputMin, float InputMax, float OutputMin, float OutputMax, bool ScaleInitial, bool OnlyWithinRange, bool FromEnd );
internal readonly record struct ParticleFadeDefinition( float FadeInStart, float FadeInEnd, float FadeOutStart, float FadeOutEnd );
internal readonly record struct ParticleScaleDefinition( float StartTime, float EndTime, float StartScale, float EndScale );
internal readonly record struct ParticleControlPointDefinition( int Index, Vector3 Position );
internal readonly record struct ParticlePathDefinition( int Start, int End, int Count, bool Sequential, bool Maintain, bool UseParticleCount );
internal readonly record struct ParticleDistanceRemapDefinition( int ControlPoint, int Field, float InputMin, float InputMax, float OutputMin, float OutputMax, bool ScaleInitialRange = false );
internal readonly record struct ParticleColorRemapDefinition( int ControlPoint, Vector3 InputMin, Vector3 InputMax, Vector3 OutputMin, Vector3 OutputMax );
internal readonly record struct ParticleVisibilityDefinition( int ControlPoint, float DistanceMin, float DistanceMax, float DotMin, float DotMax, bool CullBackFacing );
internal readonly record struct ParticleOscillationDefinition( Vector3 RateMin, Vector3 RateMax, Vector3 FrequencyMin, Vector3 FrequencyMax,
	bool Proportional, bool ProportionalTimes, float StartMin, float StartMax, float EndMin, float EndMax, float Multiplier, float Phase );
internal readonly record struct ParticleScalarGraphDefinition(
	int OutputField,
	int OutputOperation,
	float OutputMinimum,
	float OutputMaximum,
	bool TimeInLifespans,
	bool Loop,
	float Duration,
	IReadOnlyList<Vector2> Points );

internal readonly record struct ParticleMoveBetweenPointsDefinition(
	int EndControlPoint,
	float MinSpeed,
	float MaxSpeed,
	float StartOffset,
	float EndOffset,
	bool BiasLifetimeByTrailLength );

internal sealed class Titanfall2ParticleDefinition
{
	internal string Name { get; init; }
	internal string SourcePath { get; init; }
	internal string MaterialName { get; init; }
	internal int MaxParticles { get; init; } = 100;
	internal float WarmupTime { get; init; }
	internal float MaxDrawDistance { get; init; } = 100000f;
	internal float SleepWhenNotDrawnTime { get; init; } = 8f;
	internal float ColorHdrScale { get; init; } = 1f;
	internal int PlayerControlPoint { get; set; } = -1;
	internal float LifetimeMinimum { get; set; } = 1f;
	internal float LifetimeMaximum { get; set; } = 1f;
	internal float LifetimeExponent { get; set; } = 1f;
	internal float Duration { get; set; } = 1f;
	internal float Burst { get; set; }
	internal float BurstSpacing { get; set; }
	internal int BurstMinimum { get; set; }
	internal float EmissionRate { get; set; }
	internal bool Looping { get; set; }
	internal float EmissionRateOverDistance { get; set; }
	internal float EmissionStartTime { get; set; }
	internal float EmissionDuration { get; set; }
	internal float StopDuration { get; set; }
	internal int StopDurationControlPoint { get; set; } = -1;
	internal bool EndCapLifetime { get; set; }
	internal float RadiusMinimum { get; set; } = 1f;
	internal float RadiusMaximum { get; set; } = 1f;
	internal float RadiusExponent { get; set; } = 1f;
	internal float RadiusMultiplierMinimum { get; set; } = 1f;
	internal float RadiusMultiplierMaximum { get; set; } = 1f;
	internal float AlphaMinimum { get; set; } = 1f;
	internal float AlphaMaximum { get; set; } = 1f;
	internal float AlphaExponent { get; set; } = 1f;
	internal float AlphaMultiplierMinimum { get; set; } = 1f;
	internal float AlphaMultiplierMaximum { get; set; } = 1f;
	internal RgbaColor ColorMinimum { get; set; } = RgbaColor.White;
	internal RgbaColor ColorMaximum { get; set; } = RgbaColor.White;
	internal RgbaColor? ColorFade { get; set; }
	internal float ColorFadeStart { get; set; }
	internal float ColorFadeEnd { get; set; } = 1f;
	internal Vector3 PositionMinimum { get; set; }
	internal Vector3 PositionMaximum { get; set; }
	internal Vector3 PositionWarpMinimum { get; set; } = Vector3.One;
	internal Vector3 PositionWarpMaximum { get; set; } = Vector3.One;
	internal bool LocalPosition { get; set; }
	internal Vector3 VelocityMinimum { get; set; }
	internal Vector3 VelocityMaximum { get; set; }
	internal bool LocalVelocity { get; set; }
	internal int LockControlPoint { get; set; } = -1;
	internal bool LockRotation { get; set; }
	internal float LockDistanceFade { get; set; }
	internal Vector3 Gravity { get; set; }
	internal float Damping { get; set; }
	internal float RotationMinimum { get; set; }
	internal float RotationMaximum { get; set; }
	internal float RotationRate { get; set; }
	internal float RotationRateMinimum { get; set; }
	internal float RotationRateMaximum { get; set; }
	internal float YawMinimum { get; set; }
	internal float YawMaximum { get; set; }
	internal bool RandomYawFlip { get; set; }
	internal int SequenceMinimum { get; set; }
	internal int SequenceMaximum { get; set; }
	internal float AnimationRate { get; set; } = 1f;
	internal bool AnimationFitLifetime { get; set; }
	internal float TrailMinimum { get; set; } = 0.1f;
	internal float TrailMaximum { get; set; } = 0.1f;
	internal float TrailExponent { get; set; } = 1f;
	internal float TrailRenderMinimum { get; set; }
	internal float TrailRenderMaximum { get; set; } = 2000f;
	internal float TrailFadeInTime { get; set; }
	internal bool ConstrainRadiusToTrail { get; set; } = true;
	internal bool TrailIgnoreDeltaTime { get; set; }
	internal float RopeTextureScale { get; set; } = 1f / 128f;
	internal float RopeTextureScroll { get; set; }
	internal float RopeTextureOffset { get; set; }
	internal int RopeSubdivisions { get; set; } = 1;
	internal ParticlePathDefinition? Path { get; set; }
	internal ParticleMoveBetweenPointsDefinition? MoveBetweenPoints { get; set; }
	internal ParticleVisibilityDefinition? Visibility { get; set; }
	internal List<ParticleControlPointDefinition> ControlPoints { get; } = [];
	internal List<ParticleDistanceRemapDefinition> DistanceRemaps { get; } = [];
	internal List<ParticleColorRemapDefinition> ColorRemaps { get; } = [];
	internal string ModelName { get; set; }
	internal bool NormalAlignToControlPoint { get; set; }
	internal bool OrientModelZToNormal { get; set; }
	internal float ModelPitchDegrees { get; set; }
	internal float ModelYawDegrees { get; set; }
	internal float ModelRollDegrees { get; set; }
	internal float LightRadiusScale { get; set; } = 1f;
	internal float LightColorScale { get; set; } = 1f;
	internal bool LightColorByAlpha { get; set; }
	internal Titanfall2ParticleShape Shape { get; set; }
	internal float ShapeMinimum { get; set; }
	internal float ShapeMaximum { get; set; }
	internal float ShapeThickness { get; set; }
	internal Titanfall2ParticleRenderer Renderer { get; set; }
	internal int OrientationType { get; set; }
	internal float DepthFeather { get; set; }
	internal ParticleFadeDefinition? AlphaFade { get; set; }
	internal ParticleRandomFadeDefinition? RandomFadeIn { get; set; }
	internal ParticleRandomFadeDefinition? RandomFadeOut { get; set; }
	internal List<ParticleControlScalarDefinition> ScalarRemaps { get; } = [];
	internal List<ParticleCountRemapDefinition> CountRemaps { get; } = [];
	internal ParticleScaleDefinition? RadiusScale { get; set; }
	internal List<ParticleScalarGraphDefinition> ScalarGraphs { get; } = [];
	internal List<ParticleOscillationDefinition> Oscillations { get; } = [];
	internal List<string> Children { get; } = [];
	internal Dictionary<string, float> ChildDelays { get; } = new( StringComparer.OrdinalIgnoreCase );
	internal List<string> EndCapChildren { get; } = [];
}
