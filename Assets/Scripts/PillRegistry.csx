using System.Collections.Generic;

/// <summary>
/// Finds every <see cref="PillDefinition"/> resource, including pills shipped by other addons.
/// Scans both source <c>.pill</c> files (editor) and compiled <c>.pill_c</c> files (published games).
/// </summary>
public static class PillRegistry
{
	/// <summary>Folder convention for pill resources. Other packs drop their .pill files in here too.</summary>
	public const string Folder = "pills";

	public static PillDefinition[] GetAll()
	{
		var pills = new List<PillDefinition>();
		var seen = new List<string>();

		foreach ( var path in FindPillPaths() )
		{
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

	/// <summary>True when this pill has no mount requirement, or its required mount is actually mounted.</summary>
	public static bool IsAvailable( PillDefinition def )
	{
		if ( def == null ) return false;
		if ( string.IsNullOrWhiteSpace( def.RequiredMount ) ) return true;

		var mount = Sandbox.Mounting.Directory.Get( def.RequiredMount );
		return mount != null && mount.IsMounted;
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

	static List<string> FindPillPaths()
	{
		var paths = new List<string>();

		foreach ( var file in FileSystem.Mounted.FindFile( Folder, "*.pill", true ) )
			AddPath( paths, NormalizePath( file ) );

		// Published addon packages ship compiled resources only.
		foreach ( var file in FileSystem.Mounted.FindFile( Folder, "*.pill_c", true ) )
		{
			var path = NormalizePath( file );
			if ( path.EndsWith( "_c", StringComparison.OrdinalIgnoreCase ) )
				path = path.Substring( 0, path.Length - 2 );
			AddPath( paths, path );
		}

		return paths;
	}

	static void AddPath( List<string> paths, string path )
	{
		if ( ContainsIgnoreCase( paths, path ) ) return;
		paths.Add( path );
	}

	static string NormalizePath( string file )
	{
		var path = file.Replace( '\\', '/' ).TrimStart( '/' );
		if ( !path.StartsWith( Folder + "/", StringComparison.OrdinalIgnoreCase ) )
			path = Folder + "/" + path;
		return path;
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
