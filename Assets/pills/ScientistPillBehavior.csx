/// <summary>Scientist-specific voice responses.</summary>
public sealed class ScientistPillBehavior : PillBehavior
{
	static readonly string[] VoiceLines =
	{
		"sounds/npc/darren/idle.sound",
		"sounds/npc/darren/scared.sound",
		"sounds/npc/darren/stay.sound",
		"sounds/npc/darren/follow.sound",
		"sounds/npc/darren/stuck.sound"
	};

	TimeSince _lastAttackVoice;

	protected override void OnPillActivated()
	{
		if ( Networking.IsHost )
			PlaySound( VoiceLines[0] );
	}

	protected override void OnPillInput( string input )
	{
		if ( input == "attack1" && IsOwner && _lastAttackVoice > 0.4f )
		{
			_lastAttackVoice = 0f;
			RequestAction( "attack" );
		}
	}

	protected override void OnPillAction( string action )
	{
		if ( !Networking.IsHost || action != "attack" )
			return;

		var index = Random.Shared.Next( 0, VoiceLines.Length );
		PlaySound( VoiceLines[index] );
	}
}
