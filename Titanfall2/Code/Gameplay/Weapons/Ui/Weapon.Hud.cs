using Sandbox.UI;

public sealed partial class Titanfall2Weapon
{
	static readonly Color CrosshairShadow = Color.Black.WithAlpha( 0.78f );
	static readonly Color CrosshairLowAmmo = new( 1f, 0.3f, 0.2f );
	static readonly Color CrosshairCyan = new( 135 / 255f, 235 / 255f, 1f );
	static readonly Color CrosshairAmber = new( 1f, 165 / 255f, 56 / 255f );
	static readonly Color CrosshairRed = new( 1f, 64 / 255f, 56 / 255f );
	static readonly Color CrosshairGreen = new( 96 / 255f, 1f, 132 / 255f );

	[Property] public Titanfall2WeaponUiDisplay[] UiDisplays { get; set; } = [];
	Titanfall2WeaponAmmoDisplay _ammoDisplay;
	internal bool HasRetailWingmanArtwork => Titanfall2RuiCrosshair.HasWingmanArtwork( MountIdent );
	internal bool HasLocalFirstPersonHud => Active && !Application.IsDedicatedServer && !Application.IsHeadless
		&& !IsProxy && IsHeld && IsActive && Owner.IsValid() && Owner is { IsProxy: false, ThirdPerson: false, Active: true }
		&& Inventory.IsValid() && ViewModel.IsValid() && ViewModel.Enabled;
	internal float HudZoom => _adsBlend;
	internal bool IsRecentlyFiring => (HeatProfile.Valid && _heat.IsFiringRun( this ))
		|| (Time.NowDouble - _lastSpreadAccepted < Math.Max( 0.12, PrimaryDelay * 1.35 ));
	internal int CrosshairDrawSerial { get; private set; }
	internal float CrosshairArmOpacity { get; private set; }
	internal float CrosshairAdsDotOpacity { get; private set; }
	internal int AmmoScreenCount => _ammoDisplay.IsValid() ? _ammoDisplay.ScreenCount : 0;
	internal Titanfall2WeaponAmmoObservation[] GetAmmoScreenObservations() => _ammoDisplay.IsValid() ? _ammoDisplay.ObserveScreens() : [];

	void UpdateWeaponHud()
	{
		if ( !HasLocalFirstPersonHud )
		{
			if ( _ammoDisplay.IsValid() ) _ammoDisplay.SetVisible( false );
			return;
		}
		if ( !_ammoDisplay.IsValid() || _ammoDisplay.GameObject != ViewModel )
		{
			DestroyWeaponHud();
			_ammoDisplay = ViewModel.GetOrAddComponent<Titanfall2WeaponAmmoDisplay>();
			_ammoDisplay.Weapon = this;
		}
		_ammoDisplay.SetVisible( ScopeOpacity < 1 );
	}

	void DestroyWeaponHud()
	{
		if ( _ammoDisplay.IsValid() ) _ammoDisplay.Destroy();
		_ammoDisplay = null;
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		CrosshairArmOpacity = CrosshairAdsDotOpacity = 0;
		if ( !HasLocalFirstPersonHud || ScopeOpacity > 0 ) return;

		var sprinting = IsSprinting && !CrosshairForceSprintFadeDisabled;
		var dotOpacity = Math.Clamp( (_adsBlend - 0.15f) / 0.65f, 0, 1 );
		if ( _ammoDisplay.IsValid() && _ammoDisplay.HasOpticReticleSurface ) dotOpacity = 0;

		var camera = Scene.Camera;
		var size = camera.IsValid() ? camera.ScreenRect.Size : new Vector2( 1920, 1080 );
		var scale = Math.Clamp( size.y / 1080f, 0.5f, 2.5f );
		var cone = MathF.Max( MathF.Abs( CurrentSpread.x ), MathF.Abs( CurrentSpread.y ) );
		var cameraFov = camera.IsValid() ? ResolveHorizontalFieldOfView( camera.FieldOfView, camera.FovAxis, size ) : 90f;
		var adsFov = camera.IsValid() ? ResolveHorizontalFieldOfView( ResolveAdsFieldOfView( AdsFov, camera.FovAxis ), camera.FovAxis, size ) : AdsFov;
		var fov = float.Lerp( cameraFov, adsFov, _adsBlend );

		var spreadDegrees = MathF.Max( 0f, cone + Presentation.CrosshairBaseSpread );
		var adjustedSpread = Titanfall2RuiCrosshair.AdjustedSpread( spreadDegrees, camera );
		var enemyRange = Presentation.RedCrosshairRange > 0f ? Presentation.RedCrosshairRange : 2000f;
		var teamColor = !HasRoundAmmo()
			? CrosshairLowAmmo
			: camera.IsValid() && Owner.IsValid()
				? Titanfall2RuiCrosshair.TeamColor( Scene, new Ray( camera.WorldPosition, camera.WorldRotation.Forward ), Owner.GameObject, enemyRange )
				: Titanfall2RuiCrosshair.Neutral;
		var firing = IsRecentlyFiring;
		var locked = UsesRetailSmartAmmo && GetSmartLockDrawTargets().Any( t => t.Fraction >= 1f );
		var charge = ChargeProfile.Valid ? Math.Clamp( ChargeFraction, 0f, 1f ) : 0f;

		var crosshairArgs = new Titanfall2RuiCrosshair.Args(
			adjustedSpread, _adsBlend, sprinting, IsReloading, firing, teamColor, locked, charge );
		var opacity = Titanfall2RuiCrosshair.ComputeAlpha( crosshairArgs );

		using var state = painter.Scope();
		painter.Stroke = Stroke.None;

		if ( opacity > 0f || Presentation.CrosshairStyle == Titanfall2CrosshairStyle.SmartPistol )
		{
			Titanfall2RuiCrosshair.Draw( painter, MountIdent, center, size, Presentation.CrosshairUi, Presentation.CrosshairStyle, crosshairArgs );
		}

		if ( UsesRetailSmartAmmo )
		{
			painter.Opacity = 1f;
			DrawSmartPistolOverlay( painter, center, scale, fov, size, camera );
		}

		if ( dotOpacity > 0 && !sprinting && !IsReloading )
		{
			painter.Opacity = dotOpacity;
			DrawAdsOpticReticle( painter, center, scale, HasRoundAmmo() ? Color.White : CrosshairLowAmmo, Presentation.OpticReticle );
		}

		CrosshairArmOpacity = opacity;
		CrosshairAdsDotOpacity = dotOpacity;
		CrosshairDrawSerial++;
	}

	void DrawSmartPistolOverlay( Painter painter, Vector2 center, float scale, float fov, Vector2 screenSize, CameraComponent camera )
	{
		// Acquisition box size derived from SmartAmmo.SearchAngle in screen projection.
		var halfAngle = Math.Clamp( SmartAmmo.SearchAngle * 0.5f, 4f, 35f ) * MathF.PI / 180f;
		var tanFov = MathF.Tan( Math.Clamp( fov, 15f, 140f ) * MathF.PI / 360f );
		var boxHalf = Math.Clamp( MathF.Tan( halfAngle ) / MathF.Max( 0.1f, tanFov ) * screenSize.y * 0.42f, 52f * scale, screenSize.y * 0.34f );
		var boxHalfW = boxHalf * 1.15f;
		var boxHalfH = boxHalf * 0.88f;
		var targets = GetSmartLockDrawTargets();
		var hasFullLock = targets.Any( t => t.Fraction >= 1f );
		var hasAcquiring = targets.Count > 0;
		var frameColor = hasFullLock ? CrosshairRed : hasAcquiring ? CrosshairAmber : Color.White.WithAlpha( 0.72f );
		var cornerLen = 18f * scale;
		var thick = 2.2f * scale;

		DrawCrosshairCornerBox( painter, center, boxHalfW, boxHalfH, cornerLen, thick, frameColor, scale );

		// Draw total ready burst pips under the acquisition box.
		var ready = SmartReadyShots;
		if ( ready > 0 )
		{
			var pipW = 7f * scale;
			var pipH = 3.5f * scale;
			var pipGap = 3f * scale;
			var totalW = ready * pipW + (ready - 1) * pipGap;
			var startX = center.x - totalW * 0.5f;
			var pipY = center.y + boxHalfH + 8f * scale;
			for ( var i = 0; i < ready; ++i )
				DrawCrosshairBar( painter, new Rect( startX + i * (pipW + pipGap), pipY, pipW, pipH ), CrosshairRed, scale );
		}

		if ( !camera.IsValid() || targets.Count == 0 ) return;
		foreach ( var target in targets )
		{
			var screenPos = camera.PointToScreenPixels( target.AimPoint, out var isBehind );
			if ( isBehind || !screenPos.IsFinite ) continue;
			var locked = target.Fraction >= 1f;
			var locks = (int)MathF.Floor( target.Fraction );
			var frac = target.Fraction - locks;
			var tColor = locked ? CrosshairRed : CrosshairCyan;
			var diamondR = locked ? 10f * scale : float.Lerp( 22f * scale, 10f * scale, Math.Clamp( frac, 0f, 1f ) );

			// Subtle acquisition line from center toward target.
			DrawCrosshairLine( painter, center, screenPos, 1f * scale, tColor.WithAlpha( locked ? 0.35f : 0.22f ) );
			DrawCrosshairDiamond( painter, screenPos, diamondR, tColor, scale );
			if ( locked )
			{
				DrawCrosshairDiamond( painter, screenPos, diamondR * 0.55f, tColor, scale );
				// Per-target lock count pips above the target diamond.
				var pips = Math.Clamp( locks, 1, 6 );
				var pw = 5f * scale;
				var pg = 2.5f * scale;
				var px = screenPos.x - (pips * pw + (pips - 1) * pg) * 0.5f;
				for ( var p = 0; p < pips; ++p )
					DrawCrosshairBar( painter, new Rect( px + p * (pw + pg), screenPos.y - diamondR - 7f * scale, pw, 3f * scale ), CrosshairRed, scale );
			}
		}
	}

	static void DrawAdsOpticReticle( Painter painter, Vector2 center, float scale, Color baseColor, Titanfall2OpticReticleStyle optic )
	{
		var thick = 1.4f * scale;
		switch ( optic )
		{
			case Titanfall2OpticReticleStyle.None:
				return;

			case Titanfall2OpticReticleStyle.GreenDot:
				DrawCrosshairDot( painter, center, 1.5f * scale, CrosshairGreen, scale );
				break;

			case Titanfall2OpticReticleStyle.Diamond:
				DrawCrosshairDiamond( painter, center, 6f * scale, CrosshairCyan, scale );
				DrawCrosshairDot( painter, center, 1.2f * scale, CrosshairCyan, scale );
				break;

			case Titanfall2OpticReticleStyle.Hcog:
				// HCOG: crisp red dot + subtle cyan side frame ticks.
				DrawCrosshairBar( painter, new Rect( center.x - 16f * scale, center.y - thick * 0.5f, 5f * scale, thick ), CrosshairCyan.WithAlpha( 0.75f ), scale );
				DrawCrosshairBar( painter, new Rect( center.x + 11f * scale, center.y - thick * 0.5f, 5f * scale, thick ), CrosshairCyan.WithAlpha( 0.75f ), scale );
				DrawCrosshairDot( painter, center, 1.8f * scale, CrosshairRed, scale );
				break;

			case Titanfall2OpticReticleStyle.Holo:
				// Holosight: red 4-arc ring + sharp red center dot.
				DrawCrosshairSegmentedRing( painter, center, 13f * scale, 4, 62f, thick, CrosshairRed.WithAlpha( 0.9f ), scale );
				DrawCrosshairDot( painter, center, 1.6f * scale, CrosshairRed, scale );
				break;

			case Titanfall2OpticReticleStyle.AcgsRedline:
				// ACGS Redline: horizontal redline windage ticks + drop stadia + red center chevron/dot.
				DrawCrosshairBar( painter, new Rect( center.x - 24f * scale, center.y - thick * 0.5f, 16f * scale, thick ), CrosshairRed.WithAlpha( 0.85f ), scale );
				DrawCrosshairBar( painter, new Rect( center.x + 8f * scale, center.y - thick * 0.5f, 16f * scale, thick ), CrosshairRed.WithAlpha( 0.85f ), scale );
				DrawCrosshairBar( painter, new Rect( center.x - thick * 0.5f, center.y + 6f * scale, thick, 16f * scale ), CrosshairRed.WithAlpha( 0.8f ), scale );
				DrawCrosshairDot( painter, center, 1.7f * scale, CrosshairRed, scale );
				break;

			case Titanfall2OpticReticleStyle.ThreatScope:
				// Threat Scope: digital square frame + red center dot.
				DrawCrosshairCornerBox( painter, center, 16f * scale, 16f * scale, 5f * scale, thick, CrosshairCyan.WithAlpha( 0.85f ), scale );
				DrawCrosshairDot( painter, center, 1.7f * scale, CrosshairRed, scale );
				break;

			case Titanfall2OpticReticleStyle.Aog:
				// AOG: precision outer ring + windage crosshairs + center dot.
				DrawCrosshairSegmentedRing( painter, center, 15f * scale, 4, 55f, thick, CrosshairCyan.WithAlpha( 0.8f ), scale );
				DrawCrosshairBar( painter, new Rect( center.x - 22f * scale, center.y - thick * 0.5f, 10f * scale, thick ), CrosshairCyan.WithAlpha( 0.85f ), scale );
				DrawCrosshairBar( painter, new Rect( center.x + 12f * scale, center.y - thick * 0.5f, 10f * scale, thick ), CrosshairCyan.WithAlpha( 0.85f ), scale );
				DrawCrosshairDot( painter, center, 1.5f * scale, CrosshairRed, scale );
				break;

			case Titanfall2OpticReticleStyle.MastiffHorseshoe:
				// Mastiff ADS horseshoe: upper arc + wide side ticks + glowing amber dot.
				DrawCrosshairBar( painter, new Rect( center.x - 14f * scale, center.y - thick * 0.5f, 7f * scale, thick ), CrosshairAmber, scale );
				DrawCrosshairBar( painter, new Rect( center.x + 7f * scale, center.y - thick * 0.5f, 7f * scale, thick ), CrosshairAmber, scale );
				DrawCrosshairBar( painter, new Rect( center.x - 7f * scale, center.y - 9f * scale, 14f * scale, thick ), CrosshairAmber, scale );
				DrawCrosshairDot( painter, center, 1.6f * scale, CrosshairAmber, scale );
				break;

			case Titanfall2OpticReticleStyle.DoubleTakeDoubleV:
				// Double Take ADS double-V: twin horizontal side dots + center dot.
				DrawCrosshairDot( painter, center + new Vector2( -8f * scale, 0 ), 1.3f * scale, CrosshairCyan, scale );
				DrawCrosshairDot( painter, center + new Vector2( 8f * scale, 0 ), 1.3f * scale, CrosshairCyan, scale );
				DrawCrosshairDot( painter, center, 1.5f * scale, CrosshairCyan, scale );
				break;

			default:
				DrawCrosshairDot( painter, center, 1.35f * scale, baseColor, scale );
				break;
		}
	}

	// Crosshair base_spread is visual only: never feed this adjusted cone back
	// into the weapon's firing profile. Wingman ships -0.25 degrees here.
	internal static float WingmanCrosshairOffset( float coneDegrees, float baseSpread, float fov, float width, float scale )
	{
		if ( !float.IsFinite( coneDegrees ) || !float.IsFinite( baseSpread ) || !float.IsFinite( fov )
			|| !float.IsFinite( width ) || !float.IsFinite( scale ) ) return 0;
		var cone = Math.Clamp( coneDegrees + baseSpread, 0f, 45f );
		var pixels = MathF.Tan( cone * MathF.PI / 180f )
			/ MathF.Tan( Math.Clamp( fov, 15f, 150f ) * MathF.PI / 360f ) * MathF.Max( 1f, width ) * 0.5f;
		return Math.Clamp( pixels, 0f, 35f * MathF.Max( 0f, scale ) );
	}

	static void DrawCrosshairBar( Painter painter, Rect rect, Color color, float scale )
	{
		painter.Fill = CrosshairShadow;
		painter.Rect( new Rect( rect.Left - scale, rect.Top - scale, rect.Width + 2 * scale, rect.Height + 2 * scale ) );
		painter.Fill = color;
		painter.Rect( rect );
	}

	static void DrawCrosshairDot( Painter painter, Vector2 center, float radius, Color color, float scale )
	{
		painter.Fill = CrosshairShadow;
		painter.Circle( center, radius + scale );
		painter.Fill = color;
		painter.Circle( center, radius );
	}

	static void DrawCrosshairBracket( Painter painter, Vector2 edgeCenter, float capWidth, float height, bool leftSide, float thick, Color color, float scale )
	{
		var x = leftSide ? edgeCenter.x : edgeCenter.x - thick;
		var top = edgeCenter.y - height * 0.5f;
		var capX = leftSide ? edgeCenter.x : edgeCenter.x - capWidth;
		DrawCrosshairBar( painter, new Rect( x, top, thick, height ), color, scale );
		DrawCrosshairBar( painter, new Rect( capX, top, capWidth, thick ), color, scale );
		DrawCrosshairBar( painter, new Rect( capX, top + height - thick, capWidth, thick ), color, scale );
	}

	static void DrawCrosshairCornerBox( Painter painter, Vector2 center, float halfW, float halfH, float cornerLen, float thick, Color color, float scale )
	{
		var left = center.x - halfW;
		var right = center.x + halfW;
		var top = center.y - halfH;
		var bottom = center.y + halfH;
		// Top-left
		DrawCrosshairBar( painter, new Rect( left, top, cornerLen, thick ), color, scale );
		DrawCrosshairBar( painter, new Rect( left, top, thick, cornerLen ), color, scale );
		// Top-right
		DrawCrosshairBar( painter, new Rect( right - cornerLen, top, cornerLen, thick ), color, scale );
		DrawCrosshairBar( painter, new Rect( right - thick, top, thick, cornerLen ), color, scale );
		// Bottom-left
		DrawCrosshairBar( painter, new Rect( left, bottom - thick, cornerLen, thick ), color, scale );
		DrawCrosshairBar( painter, new Rect( left, bottom - cornerLen, thick, cornerLen ), color, scale );
		// Bottom-right
		DrawCrosshairBar( painter, new Rect( right - cornerLen, bottom - thick, cornerLen, thick ), color, scale );
		DrawCrosshairBar( painter, new Rect( right - thick, bottom - cornerLen, thick, cornerLen ), color, scale );
	}

	static void DrawCrosshairDiamond( Painter painter, Vector2 center, float radius, Color color, float scale )
	{
		var top = center + new Vector2( 0, -radius );
		var right = center + new Vector2( radius, 0 );
		var bottom = center + new Vector2( 0, radius );
		var left = center + new Vector2( -radius, 0 );
		var width = 1.6f * scale;
		DrawCrosshairLine( painter, top, right, width, color );
		DrawCrosshairLine( painter, right, bottom, width, color );
		DrawCrosshairLine( painter, bottom, left, width, color );
		DrawCrosshairLine( painter, left, top, width, color );
	}

	static void DrawCrosshairSegmentedRing( Painter painter, Vector2 center, float radius, int arcs, float sweepDegrees, float thick, Color color, float scale )
	{
		var stepAngle = 360f / arcs;
		var startOffset = arcs == 4 ? 45f : 0f;
		var subSteps = 6;
		for ( var a = 0; a < arcs; ++a )
		{
			var baseAngle = startOffset + a * stepAngle - sweepDegrees * 0.5f;
			for ( var s = 0; s < subSteps; ++s )
			{
				var a0 = (baseAngle + sweepDegrees * (s / (float)subSteps)) * MathF.PI / 180f;
				var a1 = (baseAngle + sweepDegrees * ((s + 1) / (float)subSteps)) * MathF.PI / 180f;
				var p0 = center + new Vector2( MathF.Cos( a0 ), MathF.Sin( a0 ) ) * radius;
				var p1 = center + new Vector2( MathF.Cos( a1 ), MathF.Sin( a1 ) ) * radius;
				DrawCrosshairLine( painter, p0, p1, thick, color );
			}
		}
	}

	static void DrawCrosshairLine( Painter painter, Vector2 a, Vector2 b, float thickness, Color color )
	{
		var delta = b - a;
		var len = delta.Length;
		if ( len < 0.25f ) return;
		var steps = Math.Clamp( (int)MathF.Ceiling( len / MathF.Max( 1.5f, thickness * 0.9f ) ), 1, 64 );
		var half = thickness * 0.5f;
		painter.Fill = color;
		for ( var i = 0; i <= steps; ++i )
		{
			var p = Vector2.Lerp( a, b, i / (float)steps );
			painter.Rect( new Rect( p.x - half, p.y - half, thickness, thickness ) );
		}
	}

	internal static float CrosshairRadius( float coneDegrees, float fov, float width, float scale )
	{
		if ( !float.IsFinite( coneDegrees ) || !float.IsFinite( fov ) || !float.IsFinite( width ) || !float.IsFinite( scale ) ) return 4;
		var pixels = MathF.Tan( Math.Clamp( coneDegrees, 0, 45 ) * MathF.PI / 180 )
			/ MathF.Tan( Math.Clamp( fov, 15, 150 ) * MathF.PI / 360 ) * MathF.Max( 1, width ) * 0.5f;
		return Math.Clamp( pixels, 4 * scale, 35 * scale );
	}
}
