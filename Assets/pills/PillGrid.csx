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
		cell.Style.RowGap = 8f;
		cell.Style.BorderTopLeftRadius = 10f;
		cell.Style.BorderTopRightRadius = 10f;
		cell.Style.BorderBottomLeftRadius = 10f;
		cell.Style.BorderBottomRightRadius = 10f;
		cell.Style.BackgroundColor = new Color( 1f, 1f, 1f, 0.06f );
		cell.Style.Cursor = "pointer";
		cell.Tooltip = def.Description;

		var icon = cell.AddChild( new IconPanel( def.Icon, null ) );
		icon.Style.FontSize = 46f;
		icon.Style.Width = 56f;
		icon.Style.Height = 56f;
		icon.Style.TextAlign = TextAlign.Center;

		var label = cell.AddChild( new Label( def.Name ) );
		label.Style.FontSize = 13f;
		label.Style.FontWeight = 600;
		label.Style.TextAlign = TextAlign.Center;
		label.Style.FontColor = new Color( 1f, 1f, 1f, 0.9f );

		var id = def.Id;
		Action click = () => PillUtil.ApplyLocal( id );
		cell.AddEventListener( "onclick", click );
	}
}
