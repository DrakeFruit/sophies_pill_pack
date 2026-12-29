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

		UpdateFactions( players );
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
