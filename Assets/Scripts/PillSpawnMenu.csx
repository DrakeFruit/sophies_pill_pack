using Sandbox.UI;

/// <summary>
/// The "Pills" tab in the spawn menu, mirroring the original Pill Pack layout:
/// pack categories in the left tree, pill tiles in the centre grid, and an Exit Pill setting.
/// </summary>
[Title( "Pills" )]
[Icon( "medication" )]
[Order( 2100 )]
public sealed class PillsPage : BaseSpawnMenu
{
	protected override void Rebuild()
	{
		var seen = new HashSet<string>();

		foreach ( var def in PillRegistry.GetAll() )
		{
			if ( !PillRegistry.IsAvailable( def ) ) continue;

			var pack = def.Pack;
			if ( string.IsNullOrEmpty( pack ) ) pack = "Pills";
			if ( !seen.Add( pack ) ) continue;

			var packName = pack;
			Func<Panel> makePanel = () => new PillGridPanel( packName );
			AddOption( PackIcon( packName ), packName, makePanel );
		}

		AddHeader( "Settings" );
		Action restore = () => PillUtil.RestoreLocal();
		AddAction( "logout", "Exit Pill", restore );
	}

	static string PackIcon( string pack )
	{
		if ( string.Equals( pack, "Half-Life", StringComparison.OrdinalIgnoreCase ) ) return "science";
		return "category";
	}
}
