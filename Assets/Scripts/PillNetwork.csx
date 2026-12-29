/// <summary>
/// Per-connection network bridge for pills. PillPlayer lives on PlayerData and is added at runtime on
/// each peer, so its RPCs and synced fields aren't network-linked. This component is spawned by the
/// host as a normal networked object, so client->host requests and host sync work reliably.
/// </summary>
[Category( "Pills" )]
public sealed class PillNetwork : Component
{
	public static PillNetwork FindFor( Connection owner )
	{
		if ( owner == null || !Game.ActiveScene.IsValid() ) return null;

		foreach ( var component in Game.ActiveScene.GetAllComponents( typeof( PillNetwork ) ) )
		{
			var net = component as PillNetwork;
			if ( net == null || !net.IsValid() || !net.GameObject.IsValid() ) continue;
			if ( net.Network.Owner == owner ) return net;
		}

		return null;
	}

	[Rpc.Host]
	public void RequestApply( string pillId )
	{
		if ( Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		var pill = ResolvePill();
		if ( pill != null ) pill.HostApplyFromNetwork( pillId );
	}

	[Rpc.Host]
	public void RequestRestore()
	{
		if ( Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		var pill = ResolvePill();
		if ( pill != null ) pill.HostRestoreFromNetwork();
	}

	[Rpc.Host]
	public void RequestBehaviorAction( string action )
	{
		if ( Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( string.IsNullOrWhiteSpace( action ) ) return;
		var pill = ResolvePill();
		if ( pill != null ) pill.HostActionFromNetwork( action );
	}

	PillPlayer ResolvePill()
	{
		var player = Player.FindForConnection( Network.Owner );
		if ( player != null && player.IsValid() && player.PlayerData.IsValid() )
		{
			var pill = PillUtil.GetPillPlayer( player.PlayerData.GameObject );
			if ( pill != null ) return pill;
		}

		var data = PlayerData.For( Network.Owner );
		if ( data != null && data.IsValid() )
			return PillUtil.GetPillPlayer( data.GameObject );

		return null;
	}
}
