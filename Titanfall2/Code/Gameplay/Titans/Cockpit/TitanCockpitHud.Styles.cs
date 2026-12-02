public sealed partial class Titanfall2TitanCockpitHud
{
	// Inline styles travel with the mount; a host game's stylesheet paths differ.
	const string CockpitStyles = """
titanfall2titancockpithud {
	position: absolute;
	width: 100%; height: 100%;
	pointer-events: none;
	font-family: Roboto;
	color: #e4f6ff;
	font-size: 16px;
	text-shadow: 0 1px 3px #000e;
	image { object-fit: contain; background-repeat: no-repeat; background-position: center; background-size: contain; }
	.damage-overlay { position: absolute; width: 100%; height: 100%; opacity: 0; object-fit: fill; background-size: 100% 100%; }
	.shield-impact { position: absolute; left: 0; top: 0; width: 100%; height: 100%; opacity: 0; box-shadow: inset 0 0 34px #5dcaff85; }
	.shield-impact.broken { box-shadow: inset 0 0 62px #b3edffcf; }
	.phase-overlay { position: absolute; left: 0; top: 0; width: 100%; height: 100%; opacity: 0; border: 22px solid #76e4ff99; background-color: #162a3a72; backdrop-filter: saturate(20%) contrast(1.1); transition: opacity 0.12s ease; }
	.phase-overlay.active { opacity: 1; }
	.sonar-marker { position: absolute; width: 18px; height: 18px; margin-left: -9px; margin-top: -9px; border: 2px solid #ff7a2e; background-color: #ff601433; transform: rotate(45deg); display: none; }
	.sonar-marker.visible { display: flex; }
	.eyebrow { font-size: 12px; letter-spacing: 1px; color: #b4cedf; }
	.link-header { position: absolute; left: 4.5%; top: 4.5%; flex-direction: column; }
	.chassis { font-size: 19px; letter-spacing: 2px; font-weight: 600; }
	.link-state { font-size: 11px; color: #80bdd6; margin-top: 3px; }
	.upgrade-tier { font-size: 11px; color: #ffde83; margin-top: 3px; letter-spacing: 1px; }
	.compass-bar { position: absolute; left: 50%; top: 3.5%; margin-left: -170px; width: 340px; flex-direction: column; align-items: center; }
	.heading { font-size: 14px; letter-spacing: 3px; color: #d8f2ff; font-weight: 600; }
	.telemetry { font-size: 10px; letter-spacing: 1.5px; color: #88bed6; margin-top: 2px; opacity: 0.85; }
	.embark-progress { position: absolute; left: 50%; top: 54%; margin-left: -140px; width: 280px; opacity: 0; }
	.embark-bar { height: 5px; }
	.retail-crosshair { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
	&.boarding .retail-crosshair { display: none; }
	.reticle { position: absolute; left: 50%; top: 50%; width: 0; height: 0; }
	.primary-reticle { position: absolute; width: 0; height: 0; transition: opacity 0.08s ease; }
	.reticle-tick, .reticle-center { position: absolute; background-color: #e4f6ff; box-shadow: 0 0 2px 1px #08121be6; }
	.reticle-tick.side { top: -1px; width: 8px; height: 2px; }
	.reticle-tick.vertical { left: -1px; width: 2px; height: 8px; }
	.reticle-center { left: -1.5px; top: -1.5px; width: 3px; height: 3px; }
	.reticle-frame { position: absolute; border: 1px solid #e4f6ffaa; display: none; }
	.reticle.hostile .reticle-tick, .reticle.hostile .reticle-center { background-color: #ff786d; }
	.reticle.hostile .reticle-frame { border-color: #ff786dbb; }
	.primary-reticle.empty .reticle-center { background-color: #ffaf5e; }
	.primary-reticle.reloading, .primary-reticle.blocked { opacity: 0; }
	.primary-reticle.splitter .side { height: 10px; width: 3px; top: -5px; }
	.primary-reticle.splitter .upper { display: none; }
	.primary-reticle.splitter.ads .side { width: 5px; height: 5px; top: -2.5px; transform: rotate(45deg); }
	.primary-reticle.tracker .side { width: 3px; height: 16px; top: -8px; }
	.primary-reticle.tracker .vertical { opacity: 0.55; }
	.primary-reticle.thermite .side { height: 3px; width: 9px; top: 5px; }
	.primary-reticle.thermite .left { transform: rotate(22deg); }
	.primary-reticle.thermite .right { transform: rotate(-22deg); }
	.primary-reticle.thermite .upper { display: none; }
	.primary-reticle.thermite.ads .side { opacity: 0.35; }
	.primary-reticle.railgun .vertical { height: 10px; }
	.primary-reticle.railgun.ads .side { width: 20px; }
	.primary-reticle.railgun.ads .reticle-frame { display: flex; }
	.primary-reticle.leadwall .side { height: 13px; width: 4px; top: -6.5px; }
	.primary-reticle.leadwall .vertical { opacity: 0.55; height: 3px; left: -9px; width: 18px; }
	.primary-reticle.predator .reticle-frame { display: flex; border-radius: 35%; }
	.primary-reticle.predator.long-range .reticle-frame { border-radius: 0; opacity: 0.55; }
	.primary-reticle.predator.long-range .side { width: 14px; }
	.hitmarker { position: absolute; left: -12px; top: -12px; width: 24px; height: 24px; opacity: 0; }
	.hm-arm { position: absolute; width: 8px; height: 2px; background-color: #ffffff; }
	.hitmarker.kill .hm-arm { background-color: #ff5548; }
	.hm-tl { left: 1px; top: 4px; transform: rotate(45deg); }
	.hm-tr { right: 1px; top: 4px; transform: rotate(-45deg); }
	.hm-bl { left: 1px; bottom: 4px; transform: rotate(-45deg); }
	.hm-br { right: 1px; bottom: 4px; transform: rotate(45deg); }
	.tone-locks { position: absolute; left: -24px; top: 22px; width: 48px; flex-direction: row; justify-content: center; gap: 6px; display: none; }
	.tone-world-marker { position: absolute; margin-left: -24px; margin-top: -12px; width: 48px; height: 12px; gap: 6px; flex-direction: row; justify-content: center; display: none; }
	.tone-world-marker.visible { display: flex; }
	.tone-pip { width: 8px; height: 8px; border: 1px solid #8bdcffaa; transform: rotate(45deg); background-color: #07101888; }
	.tone-pip.filled { background-color: #8bdcff; }
	.tone-pip.locked { border-color: #ff9c59; background-color: #ff7840; }
	.ion-energy-reticle { position: absolute; left: -34px; top: 24px; width: 68px; height: 4px; background-color: #091722aa; border: 1px solid #6cb8de66; display: none; }
	.ion-energy-fill { height: 100%; width: 100%; background-color: #69d1ff; }
	.ion-energy-reticle.ads .ion-energy-fill { background-color: #ffce66; }
	.ion-energy-reticle.low .ion-energy-fill { background-color: #ff6659; }
	.northstar-charge { position: absolute; left: -42px; top: 24px; width: 84px; flex-direction: row; justify-content: center; gap: 4px; display: none; }
	.northstar-pip { width: 12px; height: 5px; border: 1px solid #8bdcff88; background-color: #07101888; }
	.northstar-pip.filled { border-color: #7ae2ff; background-color: #5ccfff; }
	.northstar-charge.full .northstar-pip.filled { border-color: #ffe08a; background-color: #ffaa3b; }
	.legion-spin-reticle { position: absolute; left: -34px; top: 24px; width: 68px; height: 4px; background-color: #091722aa; border: 1px solid #6cb8de66; display: none; }
	.legion-spin-fill { height: 100%; width: 0%; background-color: #7ad5ff; }
	.legion-spin-reticle.ready .legion-spin-fill { background-color: #ffae42; }
	.target-state { position: absolute; top: 55.5%; width: 100%; text-align: center; font-size: 13px; color: #ffc09f; }
	.cockpit-message { position: absolute; top: 21%; width: 100%; text-align: center; font-size: 18px; letter-spacing: 1px; }
	.integrity { position: absolute; left: 50%; top: 9.5%; margin-left: -210px; width: 420px; height: 63px; }
	.chassis-art { position: absolute; left: -34px; top: 12px; width: 24px; height: 24px; opacity: 0.72; }
	.integrity > .eyebrow { position: absolute; top: 34px; left: 0; font-size: 10px; opacity: 0.75; }
	.stat { position: absolute; top: 34px; right: 0; font-size: 11px; opacity: 0.85; }
	.shield-stat { position: absolute; top: -16px; right: 0; font-size: 10px; color: #91d7ff; }
	.bar { width: 100%; background-color: #17232c80; }
	.fill { height: 100%; width: 0%; background-color: #91d7ff; }
	.hull-bar { position: absolute; top: 13px; height: 16px; }
	.shield-bar { position: absolute; top: 2px; height: 7px; }
	.hull-bar .fill, .shield-bar .fill, .dash-bar .fill { overflow: hidden; background-color: transparent; }
	.hull-bar .fill { background-color: #dabc7e; }
	.shield-bar .fill, .dash-bar .fill { background-color: #8ac9eb; }
	.hull-segments { position: absolute; width: 100%; height: 100%; }
	.hull-divider { position: absolute; top: 0; width: 2px; height: 100%; background-color: #071018dd; }
	.bar-background, .bar-art { position: absolute; width: 420px; height: 100%; object-fit: fill; background-size: 100% 100%; }
	.hull-bar .bar-art { background-tint: #ffe1a0; }
	.shield-bar .bar-art { background-tint: #8bdcff; }
	.hull-bar .bar-art, .shield-bar .bar-art, .dash-art { mask-size: 100% 100%; mask-repeat: no-repeat; }
	.hull-bar .bar-art, .dash-art { mask-mode: alpha; }
	.shield-bar .bar-art { mask-mode: luminance; }
	.ammunition { position: absolute; left: 3.5%; margin-left: 386px; bottom: 4.5%; width: 190px; height: 74px; flex-direction: row; align-items: center; }
	.weapon-art { width: 96px; height: 46px; margin-right: 10px; }
	.ammunition .eyebrow { position: absolute; left: 0; top: -8px; font-size: 11px; color: #c4e0f0; }
	.rounds { font-size: 32px; font-weight: 600; }
	.rounds.reloading { font-size: 16px; color: #ffd483; }
	.reload-progress { display: none; position: absolute; left: 0; bottom: 10px; width: 174px; height: 3px; background-color: #ffd48338; }
	.reload-progress.active { display: flex; }
	.reload-progress-fill { height: 100%; width: 0%; background-color: #ffd483; }
	.systems { position: absolute; left: 3.5%; bottom: 4%; width: 370px; height: 176px; }
	.core { position: absolute; left: 0; bottom: 4px; width: 124px; height: 124px; }
	.core-gauge { position: absolute; width: 100%; height: 100%; }
	.core-art { position: absolute; left: 38px; top: 28px; width: 48px; height: 48px; }
	.core-name { position: absolute; top: 122px; left: -18px; width: 160px; font-size: 11px; text-align: center; }
	.core-state { position: absolute; top: 84px; width: 100%; text-align: center; font-size: 15px; font-weight: 600; }
	.core-ready .core-state, .core-active .core-state { color: #ffde83; }
	.abilities { position: absolute; left: 136px; bottom: 2px; flex-direction: row; align-items: flex-end; gap: 6px; }
	.ability-col { flex-direction: column; align-items: center; justify-content: flex-end; }
	.ability { width: 72px; flex-direction: column; align-items: center; opacity: 0.6; }
	.ability.ready { opacity: 1; }
	.ability-icon-wrap { width: 40px; height: 40px; justify-content: center; align-items: center; background-color: #07121c66; border-radius: 3px; }
	.ability-art { width: 36px; height: 36px; }
	.ability-bar { width: 44px; height: 3px; margin-top: 3px; }
	.key { margin-top: 3px; padding: 1px 5px; border: 1px solid #b4cedfaa; border-radius: 2px; font-size: 10px; font-weight: 600; background-color: #07101cdd; color: #eff8ff; }
	.ability-name { font-size: 11px; margin-top: 2px; text-align: center; color: #e4f6ff; }
	.ability-state { font-size: 10px; margin-top: 1px; text-align: center; color: #bcd2e2; }
	.ability-smoke { margin-bottom: 6px; }
	.ability-smoke .ability-icon-wrap { width: 32px; height: 32px; }
	.ability-smoke .ability-art { width: 28px; height: 28px; }
	.ability-smoke .ability-bar { width: 34px; }
	.ability-smoke .ability-name { display: none; }
	.dash { position: absolute; left: 50%; margin-left: -65px; bottom: 24%; width: 130px; flex-direction: column; align-items: center; }
	.dash-label { font-size: 10px; letter-spacing: 1px; color: #8ab8d0; margin-bottom: 4px; opacity: 0.85; }
	.dash-label.ready { color: #c7f0ff; }
	.dash-bar { width: 110px; height: 6px; }
	.dash-art { position: absolute; width: 110px; height: 6px; object-fit: fill; background-size: 100% 100%; background-tint: #8bdcff; }
	.controls { position: absolute; left: 42%; right: 3.5%; bottom: 2%; text-align: right; font-size: 11px; color: #a5becf; opacity: 0.72; }
	&.critical .stat, &.critical .cockpit-message { color: #ff786d; }
	&.critical .hull-bar .bar-art { background-tint: #ff786d; }
	&.boarding .embark-progress { opacity: 1; }
	&.boarding .compass-bar, &.boarding .reticle, &.boarding .integrity, &.boarding .systems, &.boarding .ammunition, &.boarding .dash, &.boarding .controls { opacity: 0; }
}
""";
}
