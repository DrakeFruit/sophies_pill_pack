using System.Collections.Generic;

/// <summary>
/// Finds every <see cref="PillDefinition"/> resource on the mounted filesystem (any .pill file under
/// a "pills" folder), so any pill pack can add pills just by shipping .pill files.
/// </summary>
public static class PillRegistry
{
	/// <summary>Folder convention for pill resources. Other packs drop their .pill files in here too.</summary>
	public const string Folder = "pills";

	public static PillDefinition[] GetAll()
	{
		var pills = new List<PillDefinition>();
		var seen = new List<string>();

		foreach ( var file in FileSystem.Mounted.FindFile( Folder, "*.pill", true ) )
		{
			// FindFile returns paths relative to the searched folder.
			var path = file.Replace( '\\', '/' );
			if ( !path.StartsWith( Folder + "/", StringComparison.OrdinalIgnoreCase ) )
				path = Folder + "/" + path;

			var def = GameResource.Load<PillDefinition>( path );
			if ( def == null ) continue;

			var id = def.ResourceName;
			if ( string.IsNullOrEmpty( id ) ) continue;
			if ( ContainsIgnoreCase( seen, id ) ) continue;

			seen.Add( id );
			pills.Add( def );
		}

		return pills.ToArray();
	}

	public static PillDefinition Get( string id )
	{
		if ( string.IsNullOrEmpty( id ) ) return null;

		foreach ( var def in GetAll() )
		{
			if ( string.Equals( def.ResourceName, id, StringComparison.OrdinalIgnoreCase ) )
				return def;
		}

		return null;
	}

	static bool ContainsIgnoreCase( List<string> list, string value )
	{
		foreach ( var item in list )
		{
			if ( string.Equals( item, value, StringComparison.OrdinalIgnoreCase ) ) return true;
		}

		return false;
	}
}
