namespace Source1.Bgt;

public sealed class Mount : SourceGameMount
{
	public override long AppId => 2450;
	public override string Ident => "bgt";
	public override string Title => "Bloody Good Time";
	protected override string ContentDirectory => "pm";
	// Steam depot archives include the game directory in every entry.
	private protected override string ArchiveRoot => "pm/";

	internal override void PlayNpcEvent( Sandbox.Npcs.BaseNpc npc, SourceModelSequenceData sequence, SourceModelSequenceData.Event evt, AnimationPlayer player )
	{
		if ( evt.Id is 6004 or 6005 && npc is Character { Voice: "Guard" } guard )
			guard.Step( evt.Id == 6004, sequence.Activity == "ACT_RUN" );
	}
}
