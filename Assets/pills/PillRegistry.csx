/// <summary>
/// All registered pills, built fresh from <see cref="PillCatalog"/> on each query.
/// Deliberately stateless: cached script objects would go stale when scripts hot-reload.
/// </summary>
public static class PillRegistry
{
	public static PillDefinition[] GetAll()
	{
		return PillCatalog.Build();
	}

	public static PillDefinition Get( string id )
	{
		if ( string.IsNullOrEmpty( id ) ) return null;

		foreach ( var def in PillCatalog.Build() )
		{
			if ( string.Equals( def.Id, id, StringComparison.OrdinalIgnoreCase ) )
				return def;
		}

		return null;
	}
}
