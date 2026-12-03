using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

public sealed partial class Titanfall2Npc
{
	internal bool IsScheduleBlocked => !UsesEngineSchedules || Dead || Seat is { IsOccupied: true } or { IsEmbarking: true };

	protected override BaseSchedule SelectSchedule()
	{
		if ( IsScheduleBlocked ) return null;
		RefreshCombatContact( force: true );
		if ( !CanFight || !HasCombatContact )
		{
			ResetCombatActionIdle();
			return base.SelectSchedule();
		}

		if ( TrySelectRetreatDestination( out var retreat ) )
		{
			var schedule = GetSchedule<Titanfall2RetreatSchedule>();
			schedule.Destination = retreat;
			return schedule;
		}

		if ( CanStartScheduledMelee( out var aim ) && TryStartMelee( aim, GameObject ) )
		{
			var schedule = GetSchedule<Titanfall2MeleeSchedule>();
			schedule.Target = CurrentTarget;
			return schedule;
		}

		if ( TrySelectCoverDestination( out var cover ) )
		{
			var schedule = GetSchedule<Titanfall2CoverReloadSchedule>();
			schedule.Destination = cover;
			return schedule;
		}

		return GetSchedule<Titanfall2EngageSchedule>();
	}
}

/// <summary>Survival-priority hazard escape or close-range disengagement; cancels pending ordnance.</summary>
public sealed class Titanfall2RetreatSchedule : BaseSchedule
{
	public Vector3 Destination { get; set; }
	public override int Priority => SchedulePriorities.Survival;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		if ( Npc is Titanfall2Npc actor )
		{
			actor.CancelNpcOrdnance();
			actor.BeginScheduledMove( Destination, Titanfall2Npc.CombatActions.Retreat );
		}
		AddTask( new Titanfall2RetreatTask() );
	}

	protected override bool ShouldCancel() => Npc is not Titanfall2Npc actor || actor.IsScheduleBlocked
		|| !actor.CanFight || actor.AiOwnsMovement;

	protected override void OnEnd()
	{
		if ( Npc is not Titanfall2Npc { AiOwnsMovement: true } ) Npc.Movement?.Stop();
		Npc.Animation.ClearLookTarget();
	}
}

public sealed class Titanfall2RetreatTask : BaseTask
{
	protected override TaskResult OnUpdate() => Npc is Titanfall2Npc actor && actor.TickRetreatTactics()
		? TaskResult.Running : TaskResult.Success;
}

/// <summary>Non-interruptible committed melee swing schedule for non-Titan NPCs.</summary>
public sealed class Titanfall2MeleeSchedule : BaseSchedule
{
	public GameObject Target { get; set; }
	public override int Priority => SchedulePriorities.Combat + 2;
	public override bool Interruptible => false;

	protected override void OnStart() => AddTask( new Titanfall2MeleeTask( Target ) );

	protected override bool ShouldCancel() => Npc is not Titanfall2Npc actor || actor.IsScheduleBlocked
		|| !actor.CanFight || actor.AiOwnsMovement;

	protected override void OnEnd()
	{
		if ( Npc is Titanfall2Npc actor )
		{
			if ( actor.MeleeOwnsAction ) actor.CancelMelee();
			actor.OnMeleeScheduleEnded();
		}
		if ( Npc is not Titanfall2Npc { AiOwnsMovement: true } ) Npc.Movement?.Stop();
		Npc.Animation.ClearLookTarget();
	}
}

public sealed class Titanfall2MeleeTask( GameObject target ) : BaseTask
{
	protected override TaskResult OnUpdate()
	{
		if ( Npc is not Titanfall2Npc actor || !actor.MeleeOwnsAction ) return TaskResult.Success;
		if ( target.IsValid() )
		{
			var planar = (target.WorldPosition - actor.WorldPosition).WithZ( 0 );
			if ( planar.LengthSquared > 1 )
				actor.WorldRotation = Rotation.Lerp( actor.WorldRotation, Rotation.LookAt( planar ), Math.Clamp( Time.Delta * 8f, 0, 1 ) );
		}
		return TaskResult.Running;
	}
}

/// <summary>Interruptible cover-and-reload schedule; yields immediately if a survival hazard appears.</summary>
public sealed class Titanfall2CoverReloadSchedule : BaseSchedule
{
	public Vector3 Destination { get; set; }
	public override int Priority => SchedulePriorities.Combat + 1;
	public override bool Interruptible => true;

	protected override void OnStart()
	{
		if ( Npc is Titanfall2Npc actor )
			actor.BeginScheduledMove( Destination, Titanfall2Npc.CombatActions.TakeCover );
		AddTask( new Titanfall2CoverReloadTask() );
	}

	protected override bool ShouldCancel() => Npc is not Titanfall2Npc actor || actor.IsScheduleBlocked
		|| !actor.CanFight || actor.AiOwnsMovement;

	protected override void OnEnd()
	{
		if ( Npc is not Titanfall2Npc { AiOwnsMovement: true } ) Npc.Movement?.Stop();
		Npc.Animation.ClearLookTarget();
	}
}

public sealed class Titanfall2CoverReloadTask : BaseTask
{
	protected override TaskResult OnUpdate() => Npc is Titanfall2Npc actor && actor.TickCoverReloadTactics()
		? TaskResult.Running : TaskResult.Success;
}

/// <summary>Default ranged combat engagement schedule; yields cleanly when retreat, melee, or cover takes priority.</summary>
public sealed class Titanfall2EngageSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Combat;
	public override bool Interruptible => true;
	protected override void OnStart() => AddTask( new Titanfall2AttackTask() );
	protected override bool ShouldCancel() => Npc is not Titanfall2Npc actor || actor.IsScheduleBlocked || !actor.CanFight;
	protected override void OnEnd()
	{
		if ( Npc is Titanfall2Npc actor ) actor.CancelNpcOrdnance();
		if ( Npc is not Titanfall2Npc { AiOwnsMovement: true } ) Npc.Movement?.Stop();
		Npc.Animation.ClearLookTarget();
	}
}

public sealed class Titanfall2AttackTask : BaseTask
{
	protected override TaskResult OnUpdate() => Npc is Titanfall2Npc actor && actor.TickCombatTactics()
		? TaskResult.Running : TaskResult.Success;
}
