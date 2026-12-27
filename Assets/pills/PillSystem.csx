/// <summary>
/// Scene-wide pill rules. Exists in every scene automatically and listens for player events:
/// gives every spawned player a <see cref="PillPlayer"/>, blocks weapon pickups while morphed,
/// and cleans up pills on death.
/// </summary>
public sealed class PillSystem : GameObjectSystem, Global.IPlayerEvents
{
	// Entity relationship overrides currently applied to NPCs for morphed players.
	readonly List<Sandbox.Npcs.BaseNpc> _overrideNpcs = new();
	readonly List<GameObject> _overridePlayers = new();

	public PillSystem( Scene scene ) : base( scene )
	{
		Listen( GameObjectSystem.Stage.StartUpdate, 100, UpdateFactions, "PillSystem.Factions" );
	}

	/// <summary>
	/// Makes NPCs see a morphed player as the pill's faction instead of the player faction.
	/// The engine resolves anything with a PlayerController as Factions.Player, so the host
	/// applies the stance as a per-entity relationship override and clears it again on exit.
	/// </summary>
	void UpdateFactions()
	{
		if ( !Networking.IsHost || !Scene.IsValid() ) return;

		var npcs = Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().ToArray();
		var players = Scene.GetAllComponents<Player>().ToArray();

		foreach ( var npc in npcs )
		{
			if ( npc == null || !npc.IsValid() ) continue;

			foreach ( var player in players )
			{
				if ( player == null || !player.IsValid() ) continue;

				var pill = PillUtil.GetPillPlayer( player );
				var def = pill != null && pill.IsMorphed ? pill.ActivePill : null;
				var custom = def != null && def.Faction != PillFaction.Player;

				var index = FindOverride( npc, player.GameObject );

				if ( custom )
				{
					var stance = GetStance( npc.Faction, def.Faction );

					if ( index < 0 )
					{
						_overrideNpcs.Add( npc );
						_overridePlayers.Add( player.GameObject );
						npc.SetRelationship( player.GameObject, stance );
					}
					else if ( npc.GetDisposition( player.GameObject ) != stance )
					{
						// Keep the override in place even if combat tried to make them hostile.
						npc.SetRelationship( player.GameObject, stance );
					}
				}
				else if ( index >= 0 )
				{
					npc.ClearRelationship( player.GameObject );
					_overrideNpcs.RemoveAt( index );
					_overridePlayers.RemoveAt( index );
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

	int FindOverride( Sandbox.Npcs.BaseNpc npc, GameObject player )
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
	Sandbox.Npcs.Disposition GetStance( string npcFaction, PillFaction target )
	{
		if ( npcFaction == Sandbox.Npcs.Factions.Ally )
		{
			if ( target == PillFaction.Player ) return Sandbox.Npcs.Disposition.Friendly;
			if ( target == PillFaction.Enemy || target == PillFaction.Monster ) return Sandbox.Npcs.Disposition.Hostile;
		}
		else if ( npcFaction == Sandbox.Npcs.Factions.Enemy )
		{
			if ( target == PillFaction.Player || target == PillFaction.Ally || target == PillFaction.Citizen ) return Sandbox.Npcs.Disposition.Hostile;
		}
		else if ( npcFaction == Sandbox.Npcs.Factions.Citizen )
		{
			if ( target == PillFaction.Enemy || target == PillFaction.Monster ) return Sandbox.Npcs.Disposition.Fearful;
		}
		else if ( npcFaction == Sandbox.Npcs.Factions.Monster )
		{
			if ( target == PillFaction.Player || target == PillFaction.Ally || target == PillFaction.Citizen || target == PillFaction.Enemy ) return Sandbox.Npcs.Disposition.Hostile;
		}

		return Sandbox.Npcs.Disposition.Neutral;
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

	void Global.IPlayerEvents.OnPlayerDamage( Player player, PlayerDamageParams args )
	{
		if ( !Networking.IsHost || !player.IsValid() || args.DamageTaken <= 0f || player.Health <= 0f )
			return;

		var pill = PillUtil.GetPillPlayer( player );
		pill?.OnPlayerDamagedHost( args );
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
