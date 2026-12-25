using Sandbox.UI;

/// <summary>
/// Centre panel of the Pills tab: the engine's virtual grid (same control the spawn tabs use)
/// filled with pill tiles for one pack.
/// </summary>
public sealed class PillGridPanel : Panel
{
	public PillGridPanel( string pack )
	{
		var items = new List<object>();
		foreach ( var def in PillRegistry.GetAll() )
		{
			if ( def.Pack == pack ) items.Add( def );
		}

		var grid = AddChild( new VirtualGrid() );
		grid.ItemSize = new Vector2( 140f, 140f );
		grid.Style.Width = Length.Fraction( 1f );
		grid.Style.Height = Length.Fraction( 1f );
		grid.Style.PaddingLeft = 16f;
		grid.Style.PaddingRight = 16f;
		grid.Style.PaddingTop = 16f;
		grid.Style.PaddingBottom = 16f;
		grid.Style.RowGap = 12f;
		grid.Style.ColumnGap = 12f;

		Action<Panel, object> buildCell = ( cell, item ) => BuildPillTile( cell, item );
		grid.OnCreateCell = buildCell;
		grid.AddItems( items );
	}

	static void BuildPillTile( Panel cell, object item )
	{
		var def = item as PillDefinition;
		if ( def == null ) return;

		cell.Style.FlexDirection = FlexDirection.Column;
		cell.Style.AlignItems = Align.Center;
		cell.Style.JustifyContent = Justify.Center;
		cell.Style.RowGap = 6f;
		cell.Style.BorderTopLeftRadius = 10f;
		cell.Style.BorderTopRightRadius = 10f;
		cell.Style.BorderBottomLeftRadius = 10f;
		cell.Style.BorderBottomRightRadius = 10f;
		cell.Style.BackgroundColor = new Color( 1f, 1f, 1f, 0.06f );
		cell.Style.Cursor = "pointer";
		cell.Tooltip = def.Description;

		var fallbackIcon = def.Icon;
		if ( string.IsNullOrEmpty( fallbackIcon ) ) fallbackIcon = "medication";

		var hasCustomTexture = def.IconTexture != null && def.IconTexture.IsValid;
		var autoThumbnail = def.AutoThumbnail && !hasCustomTexture;

		if ( hasCustomTexture || autoThumbnail )
		{
			var thumb = cell.AddChild( new PillThumb( fallbackIcon ) );
			thumb.StaticTexture = hasCustomTexture ? def.IconTexture : null;
			thumb.ThumbPath = autoThumbnail ? "thumb:" + def.ResourcePath : null;
		}
		else
		{
			var icon = cell.AddChild( new IconPanel( fallbackIcon, null ) );
			icon.Style.FontSize = 46f;
			icon.Style.Width = 56f;
			icon.Style.Height = 56f;
			icon.Style.TextAlign = TextAlign.Center;
		}

		var label = cell.AddChild( new Label( def.Name ) );
		label.Style.FontSize = 13f;
		label.Style.FontWeight = 600;
		label.Style.TextAlign = TextAlign.Center;
		label.Style.FontColor = new Color( 1f, 1f, 1f, 0.9f );

		var id = def.ResourceName;
		Action click = () => PillUtil.ApplyLocal( id );
		cell.AddEventListener( "onclick", click );
	}
}

/// <summary>
/// The preview image on a pill tile. Shows the pill's custom IconTexture, or streams in the
/// auto-generated <c>thumb:</c> preview through <see cref="ThumbnailLoader"/> (the same loader the
/// spawn menu's entity icons use), keeping the material icon as a fallback until it arrives.
/// </summary>
public sealed class PillThumb : Panel
{
	public Texture StaticTexture { get; set; }
	public string ThumbPath { get; set; }

	IconPanel _icon;
	bool _done;

	public PillThumb( string fallbackIcon )
	{
		Style.Width = 92f;
		Style.Height = 92f;
		Style.FlexShrink = 0;
		Style.BackgroundRepeat = BackgroundRepeat.NoRepeat;
		Style.BackgroundSizeX = Length.Contain;
		Style.BackgroundSizeY = Length.Contain;

		_icon = AddChild( new IconPanel( fallbackIcon, null ) );
		_icon.Style.FontSize = 52f;
		_icon.Style.Width = 60f;
		_icon.Style.Height = 60f;
		_icon.Style.TextAlign = TextAlign.Center;
	}

	public override void Tick()
	{
		base.Tick();
		if ( _done ) return;

		Texture texture = null;

		if ( StaticTexture != null && StaticTexture.IsValid )
		{
			texture = StaticTexture;
		}
		else if ( !string.IsNullOrEmpty( ThumbPath ) )
		{
			var state = ThumbnailLoader.Get( ThumbPath, IsVisible, out var loaded );
			if ( state == ThumbnailLoader.State.Loading ) return;
			if ( state == ThumbnailLoader.State.Ready && loaded != null && loaded.IsValid )
				texture = loaded;
		}

		_done = true;
		if ( texture == null ) return;

		Style.SetBackgroundImage( texture );
		if ( _icon != null ) _icon.Style.Display = DisplayMode.None;
	}
}
