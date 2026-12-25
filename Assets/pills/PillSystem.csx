/// <summary>
/// Scene-wide pill rules. Exists in every scene automatically and listens for player events:
/// gives every spawned player a <see cref="PillPlayer"/>, blocks weapon pickups while morphed,
/// and cleans up pills on death.
/// </summary>
public sealed class PillSystem : GameObjectSystem, Global.IPlayerEvents
{
	public PillSystem( Scene scene ) : base( scene )
	{
	}

	void Global.IPlayerEvents.OnPlayerSpawned( Player player )
	{
		if ( !Networking.IsHost || !player.IsValid() ) return;

		PillUtil.EnsurePillPlayer( player.GameObject );
	}

	void Global.IPlayerEvents.OnPlayerPickup( PlayerPickupEvent e )
	{
		var pill = PillUtil.GetPillPlayer( e.Player );
		if ( pill is not null && pill.IsMorphed )
			e.Cancelled = true;
	}

	void Global.IPlayerEvents.OnPlayerSwitchWeapon( PlayerSwitchWeaponEvent e )
	{
		var pill = PillUtil.GetPillPlayer( e.Player );
		if ( pill is not null && pill.IsMorphed )
			e.Cancelled = true;
	}

	void Global.IPlayerEvents.OnPlayerDrop( PlayerDropEvent e )
	{
		var pill = PillUtil.GetPillPlayer( e.Player );
		if ( pill is not null && pill.IsMorphed )
			e.Cancelled = true;
	}

	void Global.IPlayerEvents.OnPlayerDied( Player player, PlayerDiedParams args )
	{
		if ( !Networking.IsHost || !player.IsValid() ) return;

		var pill = PillUtil.GetPillPlayer( player );
		if ( pill is not null )
			pill.OnPlayerDiedHost();
	}
}
