/// <summary>
/// Helpers for working with script components without generic calls (the script runtime cannot
/// instantiate generic methods with script-declared type arguments, e.g. GetComponent&lt;PillPlayer&gt;()).
/// </summary>
public static class PillUtil
{
	/// <summary>The pill state of a player's connection. Found through PlayerData, so it still resolves while the body is a pill.</summary>
	public static PillPlayer GetPillPlayer( Player player )
	{
		if ( player == null || !player.IsValid() || !player.PlayerData.IsValid() ) return null;
		return GetPillPlayer( player.PlayerData.GameObject );
	}

	public static PillPlayer GetPillPlayer( GameObject go )
	{
		if ( go == null || !go.IsValid() ) return null;
		return go.Components.Get( typeof( PillPlayer ) ) as PillPlayer;
	}

	/// <summary>Adds a <see cref="PillPlayer"/> to the game object using the type library, if it doesn't have one.</summary>
	public static PillPlayer EnsurePillPlayer( GameObject go )
	{
		if ( go == null || !go.IsValid() ) return null;

		var existing = GetPillPlayer( go );
		if ( existing != null ) return existing;

		var type = Game.TypeLibrary.GetType( typeof( PillPlayer ) );
		if ( type == null )
		{
			Log.Warning( "Pill pack: PillPlayer type is not available in the type library yet." );
			return null;
		}

		return go.Components.Create( type ) as PillPlayer;
	}

	/// <summary>Ask the host to morph the local player into a pill.</summary>
	public static void ApplyLocal( string id )
	{
		var player = Player.FindLocalPlayer();
		if ( !player.IsValid() ) return;

		var pill = GetPillPlayer( player );
		if ( pill == null ) return;

		pill.RequestApply( id );
	}

	/// <summary>Ask the host to end the local player's pill.</summary>
	public static void RestoreLocal()
	{
		var player = Player.FindLocalPlayer();
		if ( !player.IsValid() ) return;

		var pill = GetPillPlayer( player );
		if ( pill == null ) return;

		pill.RequestRestore();
	}
}
