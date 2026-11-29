using Sandbox.UI;
using Shape = Titanfall2TitanReticleShape;

public sealed partial class Titanfall2TitanCockpitHud
{
	Panel _primaryReticle, _leftTick, _rightTick, _upperTick, _lowerTick, _reticleFrame;
	string _reticleScript, _reticleModel;
	Titanfall2TitanReticleProfile _reticleProfile;
	Vector2 _reticleGaps;

	void BuildPrimaryReticle()
	{
		_reticleScript = _reticleModel = null;
		_reticleProfile = Titanfall2TitanReticleRules.Resolve( null, null );
		_reticleGaps = default;
		_primaryReticle = _reticle.Add.Panel( "primary-reticle" );
		_leftTick = _primaryReticle.Add.Panel( "reticle-tick side left" );
		_rightTick = _primaryReticle.Add.Panel( "reticle-tick side right" );
		_upperTick = _primaryReticle.Add.Panel( "reticle-tick vertical upper" );
		_lowerTick = _primaryReticle.Add.Panel( "reticle-tick vertical lower" );
		_reticleFrame = _primaryReticle.Add.Panel( "reticle-frame" );
		_primaryReticle.Add.Panel( "reticle-center" );
	}

	Titanfall2TitanReticleProfile GetPrimaryReticleProfile( Titanfall2Npc actor )
	{
		if ( _reticleScript == actor.AiWeaponScript && _reticleModel == actor.GunModelPath ) return _reticleProfile;
		_reticleScript = actor.AiWeaponScript;
		_reticleModel = actor.GunModelPath;
		_reticleProfile = Titanfall2TitanReticleRules.Resolve( _reticleScript, _reticleModel );
		_reticleKick = 0f;
		_targetCheck = 0;
		_primaryReticle.SetClass( "splitter", _reticleProfile.Shape == Shape.Splitter );
		_primaryReticle.SetClass( "tracker", _reticleProfile.Shape == Shape.Tracker );
		_primaryReticle.SetClass( "thermite", _reticleProfile.Shape == Shape.Thermite );
		_primaryReticle.SetClass( "railgun", _reticleProfile.Shape == Shape.Railgun );
		_primaryReticle.SetClass( "leadwall", _reticleProfile.Shape == Shape.Leadwall );
		_primaryReticle.SetClass( "predator", _reticleProfile.Shape == Shape.Predator );
		return _reticleProfile;
	}

	void UpdatePrimaryReticle( Titanfall2Npc actor, Titanfall2TitanKit kit, Titanfall2TitanCore core, Titanfall2TitanReticleProfile profile )
	{
		_reticleKick *= MathF.Exp( -16f * MathF.Max( 0f, Time.Delta ) );
		if ( _lastShotSerial >= 0 && actor.ShotSerial != _lastShotSerial )
			_reticleKick = MathF.Min( 10f, _reticleKick + 3.5f );
		_lastShotSerial = actor.ShotSerial;

		var zoom = kit?.PrimaryZoomFraction ?? 0f;
		var longRange = profile.Shape == Shape.Predator && kit is { LegionLongRangeMode: true };
		var gaps = Titanfall2TitanReticleRules.Gaps( profile.Shape, actor.FiringSpread( piloted: true, zoom ), zoom, _reticleKick, longRange );
		gaps = new Vector2( MathF.Round( gaps.x * 2f ) * 0.5f, MathF.Round( gaps.y * 2f ) * 0.5f );
		if ( gaps != _reticleGaps )
		{
			_reticleGaps = gaps;
			_leftTick.Style.Right = Length.Pixels( gaps.x );
			_rightTick.Style.Left = Length.Pixels( gaps.x );
			_upperTick.Style.Bottom = Length.Pixels( gaps.y );
			_lowerTick.Style.Top = Length.Pixels( gaps.y );
			var frameWidth = gaps.x * 2f + 17f;
			var frameHeight = gaps.y * 2f + 12f;
			_reticleFrame.Style.Width = Length.Pixels( frameWidth );
			_reticleFrame.Style.Height = Length.Pixels( frameHeight );
			_reticleFrame.Style.Left = Length.Pixels( -frameWidth * 0.5f );
			_reticleFrame.Style.Top = Length.Pixels( -frameHeight * 0.5f );
		}

		_primaryReticle.SetClass( "ads", zoom >= 0.5f );
		_primaryReticle.SetClass( "long-range", longRange );
		_primaryReticle.SetClass( "empty", actor.Rounds < actor.Firing.Minimum && core is not { UnlimitedAmmo: true } );
		_primaryReticle.SetClass( "reloading", actor.Reloading );
		_primaryReticle.SetClass( "blocked", core is { BlocksPrimary: true } || kit is { BlocksTitanPrimary: true } );
	}
}
