using Sandbox.UI;

/// <summary>
/// Centre panel of the Pills tab. Uses the same SpawnMenuContent / MixedVirtualGrid / SpawnMenuIcon
/// structure and styles as the built-in Weapons, NPCs and Entities tabs.
/// </summary>
public sealed class PillGridPanel : Panel
{
	public PillGridPanel( string pack )
	{
		ElementName = "spawnmenucontent";
		StyleSheet.AddInline( "SpawnMenuContent { width: 100%; height: 100%; flex-direction: column; position: relative; } SpawnMenuContent > .body { position: relative; flex-grow: 1; min-height: 0px; width: 100%; } SpawnMenuIcon { flex-direction: column; justify-content: center; align-items: center; flex-grow: 1; width: 100%; height: 100%; position: relative; overflow: visible; border-radius: 7px; cursor: pointer; } SpawnMenuIcon .thumb { width: 100%; height: 100%; background-repeat: no-repeat; background-position: center; background-size: contain; opacity: 1; } SpawnMenuIcon .thumbnail { transition: opacity 0.15s ease-out, transform 0.08s ease-out; } SpawnMenuIcon .thumb-skeleton { position: absolute; left: 18%; top: 18%; right: 18%; bottom: 18%; border-radius: 6px; background-color: rgba( 128, 128, 128, 0.18 ); overflow: hidden; pointer-events: none; display: none; } SpawnMenuIcon .thumb-skeleton .shimmer { width: 100%; height: 100%; background: linear-gradient( to right, rgba( 255, 255, 255, 0 ) 0%, rgba( 255, 255, 255, 0.18 ) 50%, rgba( 255, 255, 255, 0 ) 100% ); } SpawnMenuIcon.thumb-loading .thumb { opacity: 0; } SpawnMenuIcon.thumb-loading .thumb-skeleton { display: flex; } SpawnMenuIcon .title { position: absolute; left: 1px; right: 1px; bottom: 1px; height: 28px; padding: 0 6px; justify-content: center; align-items: center; background-color: #212729; color: #f1f5f2; font-family: Inter; font-size: 11px; font-weight: 500; text-align: center; opacity: 0; pointer-events: none; } SpawnMenuIcon:hover .thumbnail { transform: translateY( -2px ); filter: brightness( 1.08 ); } SpawnMenuIcon:hover .title { opacity: 1; } SpawnMenuIcon:active .thumbnail { transform: scale( 0.94 ); } .labeled-grid:not(.size-small) SpawnMenuIcon { padding-bottom: 28px; } .labeled-grid:not(.size-small) SpawnMenuIcon .title { opacity: 1; height: 26px; padding: 0 8px; justify-content: flex-start; text-align: left; background-color: transparent; color: #dbe1df; font-size: 12px; font-weight: 600; } .labeled-grid:not(.size-small) SpawnMenuIcon:hover .title { white-space: normal; height: auto; min-height: 26px; padding: 4px 8px; background-color: #212729; border-radius: 0 0 6px 6px; } .size-large SpawnMenuIcon .title { height: 32px; font-size: 12px; }", "pills-grid" );

		var body = AddChild( new Panel() );
		body.AddClass( "body" );
		body.AddClass( "menuinner" );

		var items = new List<object>();
		foreach ( var def in PillRegistry.GetAll() )
		{
			if ( def.Pack != pack || !PillRegistry.IsAvailable( def ) ) continue;
			items.Add( def );
		}

		var iconSize = SpawnMenuIconSizeExtensions.Current;
		var grid = body.AddChild( new MixedVirtualGrid() );
		grid.AddClass( CssClassFor( iconSize ) );
		grid.AddClass( "labeled-grid" );
		grid.ItemSize = ItemSizeFor( iconSize );

		Action<Panel, object> buildCell = ( cell, item ) => BuildPillTile( cell, item );
		grid.OnCreateCell = buildCell;
		grid.AddItems( items );
	}

	static void BuildPillTile( Panel cell, object item )
	{
		var def = item as PillDefinition;
		if ( def == null ) return;

		cell.AddChild( new PillTile( def ) );
	}

	static string CssClassFor( SpawnMenuIconSize size )
	{
		if ( size == SpawnMenuIconSize.Small ) return "size-small";
		if ( size == SpawnMenuIconSize.Large ) return "size-large";
		return "size-medium";
	}

	static Vector2 ItemSizeFor( SpawnMenuIconSize size )
	{
		if ( size == SpawnMenuIconSize.Small ) return new Vector2( 75f, 75f );
		if ( size == SpawnMenuIconSize.Large ) return new Vector2( 171f, 171f );
		return new Vector2( 123f, 123f );
	}
}

/// <summary>
/// A pill tile laid out like SpawnMenuIcon (same thumbnail/title/hover styles).
/// </summary>
public sealed class PillTile : Panel
{
	Panel _thumb;
	IconPanel _icon;
	string _thumbPath;
	bool _done;

	public PillTile( PillDefinition def )
	{
		ElementName = "spawnmenuicon";
		Tooltip = def.Description;

		var skeleton = AddChild( new Panel() );
		skeleton.AddClass( "thumb-skeleton" );
		var shimmer = skeleton.AddChild( new Panel() );
		shimmer.AddClass( "shimmer" );

		_thumb = AddChild( new Panel() );
		_thumb.AddClass( "thumb" );
		_thumb.AddClass( "thumbnail" );

		var fallback = string.IsNullOrEmpty( def.Icon ) ? "medication" : def.Icon;
		_icon = _thumb.AddChild( new IconPanel( fallback, null ) );
		_icon.Style.FontSize = 50f;
		_icon.Style.Width = Length.Fraction( 1f );
		_icon.Style.Height = Length.Fraction( 1f );
		_icon.Style.JustifyContent = Justify.Center;
		_icon.Style.AlignItems = Align.Center;

		if ( def.IconTexture != null && def.IconTexture.IsValid )
		{
			_thumb.Style.SetBackgroundImage( def.IconTexture );
			_icon.Style.Display = DisplayMode.None;
			_done = true;
		}
		else if ( def.AutoThumbnail )
		{
			_thumbPath = "thumb:" + def.ResourcePath;
			SetClass( "thumb-loading", true );
		}
		else
		{
			_done = true;
		}

		if ( SpawnMenuIconSizeExtensions.Current != SpawnMenuIconSize.Small )
		{
			var title = AddChild( new Label( def.Name ) );
			title.AddClass( "title" );
		}

		var id = def.ResourceName;
		Action click = () => PillUtil.ApplyLocal( id );
		AddEventListener( "onclick", click );
	}

	public override void Tick()
	{
		base.Tick();
		if ( _done ) return;

		if ( string.IsNullOrEmpty( _thumbPath ) )
		{
			_done = true;
			return;
		}

		var state = ThumbnailLoader.Get( _thumbPath, IsVisible, out var loaded );
		if ( state == ThumbnailLoader.State.Loading ) return;

		_done = true;
		SetClass( "thumb-loading", false );

		if ( state == ThumbnailLoader.State.Ready && loaded != null && loaded.IsValid )
		{
			_thumb.Style.SetBackgroundImage( loaded );
			_icon.Style.Display = DisplayMode.None;
		}
	}
}
