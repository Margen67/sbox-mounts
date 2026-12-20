namespace RuneScape;

// Revision 530, index 23, "main". Files 6..9 are loc, underlay, overlay and overlay2.
// Retain only cartographic data. No mapfunction sprites or main_labels.
internal sealed class WorldAtlas( Cache530 cache,Floors floors )
{
	struct Tile { public byte Base,Top,Shape,Upper,UpperShape,Wall; }
	readonly Lazy<Dictionary<int,Tile[]>> tiles = new(() => Read(cache));

	static Dictionary<int,Tile[]> Read( Cache530 reader )
	{
		var chunks = new Dictionary<int,Tile[]>();
		for ( int file = 6; file <= 9; file++ )
		{
			var data = reader.File(23,0,file);
			while ( data.Remaining > 0 )
			{
				bool sub = data.Byte() == 1;
				int x = sub ? data.Byte()*8 : 0, y = sub ? data.Byte()*8 : 0, size = sub ? 8 : 64;
				int id = data.Short();
				if ( !chunks.TryGetValue(id,out var chunk) ) chunks[id] = chunk = new Tile[4096];
				for ( int i = x; i < x+size; i++ )
				for ( int j = y; j < y+size; j++ )
				{
					ref var tile = ref chunk[i*64+j];
					byte value = (byte)data.Byte();
					if ( file == 7 ) tile.Base = value;
					else if ( file == 6 )
					{
						if ( (value&1)!=0 ) tile.Wall = (byte)data.Byte();
						if ( (value&2)!=0 ) data.Skip(3);
						if ( (value&4)!=0 ) data.Skip(3);
					}
					else if ( value != 0 )
					{
						byte shape = (byte)data.Byte();
						if ( file == 8 ) { tile.Top = value; tile.Shape = shape; }
						else { tile.Upper = value; tile.UpperShape = shape; }
					}
				}
			}
		}
		return chunks;
	}

	static bool Inside( int shape,int x,int y )
	{
		int index = shape>>2;
		if ( index == 0 || index >= WorldTerrain.Underlay.Length ) return true;
		for ( int i = 0; i < (shape&3); i++ ) (x,y) = (128-y,x);
		var outline = WorldTerrain.Underlay[index];
		bool inside = false;
		for ( int i = 0,j = outline.Length-2; i < outline.Length; j=i,i+=2 )
		{
			if ( (outline[i+1]>y) == (outline[j+1]>y) ) continue;
			if ( x < outline[i]+(outline[j]-outline[i])*(y-outline[i+1])/(outline[j+1]-outline[i+1]) ) inside = !inside;
		}
		return inside;
	}

	int Overlay( int rgb,int id,int shape,int x,int y )
	{
		if ( id == 0 || !floors.Over.TryGetValue(id,out var layer) || !Inside(shape,x,y) ) return rgb;
		if ( layer.MapColor >= 0 ) return layer.MapColor;
		if ( floors.Average.TryGetValue(layer.Texture,out int hsl) )
			return CacheModel.Channel(hsl,1.0/3)<<16 | CacheModel.Channel(hsl,0)<<8 | CacheModel.Channel(hsl,-1.0/3);
		return layer.Rgb == 0xff00ff ? rgb : layer.Rgb;
	}

	public Texture Preview( int cx,int cy )
	{
		// The atlas contains the surface only. Paddewwa lies below Edgeville.
		if ( cy >= 6400 ) cy -= 6400;
		const int width = 384;
		var pixels = new byte[width*width*4];
		var atlas = tiles.Value;
		for ( int j = 0; j < width; j++ )
		for ( int i = 0; i < width; i++ )
		{
			int x = cx-48+(i>>2), y = cy+47-(j>>2);
			if ( !atlas.TryGetValue((x>>6)*256+(y>>6),out var chunk) ) continue;
			var tile = chunk[(x&63)*64+(y&63)];
			int u = i&3, v = j&3;
			int rgb = floors.Under.GetValueOrDefault(tile.Base)?.Rgb ?? 0x345369;
			rgb = Overlay(rgb,tile.Top,tile.Shape,u*32+16,112-v*32);
			rgb = Overlay(rgb,tile.Upper,tile.UpperShape,u*32+16,112-v*32);
			int w = tile.Wall;
			bool red = w is >=5 and <=8 or >=13 and <=16 or >=21 and <=24 or 27 or 28;
			if ( red ) w -= w >= 27 ? 2 : 4;
			bool edge = w switch
			{
				1 => u==0, 2 => v==0, 3 => u==3, 4 => v==3,
				9 => u==0 || v==0, 10 => u==3 || v==0, 11 => u==3 || v==3, 12 => u==0 || v==3,
				17 => u==0 && v==0, 18 => u==3 && v==0, 19 => u==3 && v==3, 20 => u==0 && v==3,
				25 => u+v==3, 26 => u==v, _ => false
			};
			if ( edge ) rgb = red ? 0xcc0000 : 0xcccccc;
			int offset = 4*(j*width+i);
			pixels[offset] = (byte)(rgb>>16);
			pixels[offset+1] = (byte)(rgb>>8);
			pixels[offset+2] = (byte)rgb;
			pixels[offset+3] = 255;
		}
		return Texture.Create(width,width).WithData(pixels).WithMips().Finish();
	}
}
