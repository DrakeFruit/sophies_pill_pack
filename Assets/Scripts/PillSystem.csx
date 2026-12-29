/// <summary>
/// Scene-wide pill rules. Exists in every scene automatically and listens for player events:
/// gives every spawned player a <see cref="PillPlayer"/>, blocks weapon pickups while morphed,
/// and cleans up pills on death.
/// </summary>
/// <remarks>
/// Breen scripts cannot implement the Global/Local.IPlayerEvents nested interfaces (the type is
/// unavailable to script base lists), so the per-frame work is done by polling here and in PillPlayer.
/// </remarks>
public sealed class PillSystem : GameObjectSystem
{
	// Entity relationship overrides currently applied to NPCs for morphed players.
	readonly List<BaseNpc> _overrideNpcs = new();
	readonly List<GameObject> _overridePlayers = new();

	public PillSystem( Scene scene ) : base( scene )
	{
		Listen( GameObjectSystem.Stage.StartUpdate, 100, UpdateSystem, "PillSystem.Update" );
	}

	void UpdateSystem()
	{
		if ( !Scene.IsValid() ) return;

		var players = Scene.GetAllComponents<Player>().ToArray();

		// Every peer keeps a PillPlayer on each connection's PlayerData object, so the synced pill state
		// survives the body swap. Done first because the host faction pass below relies on it.
		foreach ( var player in players )
		{
			if ( player == null || !player.IsValid() ) continue;
			if ( !player.PlayerData.IsValid() || player.PlayerData.GameObject.IsDestroyed ) continue;

			PillUtil.EnsurePillPlayer( player.PlayerData.GameObject );
		}

		if ( !Networking.IsHost ) return;

		EnsurePillNetworks( players );
		UpdateFactions( players );
	}

	void EnsurePillNetworks( Player[] players )
	{
		foreach ( var player in players )
		{
			if ( player == null || !player.IsValid() || !player.PlayerData.IsValid() ) continue;

			var owner = player.PlayerData.Network.Owner;
			if ( owner == null ) continue;
			if ( PillNetwork.FindFor( owner ) != null ) continue;

			var go = new GameObject( true, "Pill Network" );
			var type = Game.TypeLibrary.GetType( typeof( PillNetwork ) );
			var net = type != null ? go.Components.Create( type ) as PillNetwork : null;
			if ( net == null || !go.NetworkSpawn( owner ) )
			{
				if ( go.IsValid() ) go.Destroy();
				continue;
			}

			go.Network.SetOwnerTransfer( OwnerTransfer.Fixed );
		}

		foreach ( var component in Game.ActiveScene.GetAllComponents( typeof( PillNetwork ) ) )
		{
			var net = component as PillNetwork;
			if ( net == null || !net.IsValid() || !net.GameObject.IsValid() ) continue;
			var owner = net.Network.Owner;
			if ( owner == null ) continue;
			if ( PlayerData.For( owner ) != null ) continue;
			net.GameObject.Destroy();
		}
	}

	/// <summary>
	/// Makes NPCs see a morphed player as the pill's faction instead of the player faction.
	/// The engine resolves anything with a PlayerController as Factions.Player, so the host
	/// applies the stance as a per-entity relationship override and clears it again on exit.
	/// </summary>
	void UpdateFactions( Player[] players )
	{
		var npcs = Scene.GetAllComponents<BaseNpc>().ToArray();

		foreach ( var npc in npcs )
		{
			if ( npc == null || !npc.IsValid() ) continue;

			foreach ( var player in players )
			{
				if ( player == null || !player.IsValid() ) continue;

				var pill = PillUtil.GetPillPlayer( player );
				var def = pill != null && pill.IsMorphed ? pill.ActivePill : null;
				var custom = def != null && def.Faction != PillFaction.Player;

				// Source 1 NPCs resolve combat targets through the PlayerController on the pill root,
				// while the engine and older checks may use the human object itself. Override both.
				UpdateOverride( npc, player.GameObject, custom, def );

				var body = pill != null && pill.IsMorphed ? pill.PillBody : null;
				if ( body != null && body.IsValid() && body != player.GameObject )
				{
					UpdateOverride( npc, body, custom, def );
				}
			}
		}

		// Forget pairs whose NPC or player has gone away.
		for ( var i = _overrideNpcs.Count - 1; i >= 0; i-- )
		{
			var npc = _overrideNpcs[i];
			var player = _overridePlayers[i];

			if ( npc != null && npc.IsValid() && player != null && player.IsValid() ) continue;

			_overrideNpcs.RemoveAt( i );
			_overridePlayers.RemoveAt( i );
		}
	}

	void UpdateOverride( BaseNpc npc, GameObject target, bool custom, PillDefinition def )
	{
		if ( target == null || !target.IsValid() ) return;

		var index = FindOverride( npc, target );
		if ( custom )
		{
			var stance = GetStance( npc.Faction, def.Faction );
			if ( index < 0 )
			{
				_overrideNpcs.Add( npc );
				_overridePlayers.Add( target );
				npc.SetRelationship( target, stance, priority: 100 );
			}
			else if ( npc.GetDisposition( target ) != stance )
			{
				// Keep the override in place even if combat tried to make them hostile.
				npc.SetRelationship( target, stance, priority: 100 );
			}
		}
		else if ( index >= 0 )
		{
			npc.ClearRelationship( target );
			_overrideNpcs.RemoveAt( index );
			_overridePlayers.RemoveAt( index );
		}
	}

	int FindOverride( BaseNpc npc, GameObject player )
	{
		for ( var i = 0; i < _overrideNpcs.Count; i++ )
		{
			if ( _overrideNpcs[i] == npc && _overridePlayers[i] == player ) return i;
		}

		return -1;
	}

	/// <summary>
	/// The built-in Factions stances: how an NPC of <paramref name="npcFaction"/> regards a member
	/// of <paramref name="target"/>. Unlisted pairs are Neutral.
	/// </summary>
	Disposition GetStance( string npcFaction, PillFaction target )
	{
		if ( target == PillFaction.Neutral ) return Disposition.Neutral;

		if ( npcFaction == Factions.Ally )
		{
			if ( target == PillFaction.Player ) return Disposition.Friendly;
			if ( target == PillFaction.Enemy || target == PillFaction.Monster ) return Disposition.Hostile;
		}
		else if ( npcFaction == Factions.Enemy )
		{
			if ( target == PillFaction.Player || target == PillFaction.Ally || target == PillFaction.Citizen ) return Disposition.Hostile;
		}
		else if ( npcFaction == Factions.Citizen )
		{
			if ( target == PillFaction.Enemy || target == PillFaction.Monster ) return Disposition.Fearful;
		}
		else if ( npcFaction == Factions.Monster )
		{
			if ( target == PillFaction.Player || target == PillFaction.Ally || target == PillFaction.Citizen || target == PillFaction.Enemy ) return Disposition.Hostile;
		}

		return Disposition.Neutral;
	}
}
