using System.Text.Json;

namespace RuneScape;

// Cache indices 16 (scenery) and 19 (items) use 256 definitions per group.
internal sealed class CatalogEntry( int id )
{
	public int Id => id;
	public string Name;
	public string Title => string.IsNullOrWhiteSpace( Name ) || Name == "null" ? id.ToString() : $"{id} {Name}";
	public int[] Models = [];
	public Dictionary<int,int> Colors;
	public Vector3 Scale = Vector3.One, Offset;
	public bool Mirror, Weapon;
	public int[] Variants;
	int linked = -1;
	public string Category => Weapon ? "weapons" : "objects";
	public string Path => $"{Category}/{id}";
	public string Model => $"models/{Category}/{id / 100:D3}/{id}.vmdl";

	public static IEnumerable<CatalogEntry> Read( Cache530 cache )
	{
		var objects = new Dictionary<int,CatalogEntry>();
		foreach ( var (group, files) in cache.Table( 16 ) )
		foreach ( int file in files )
		{
			var entry = new CatalogEntry( group * 256 + file );
			entry.ReadObject( cache.File( 16, group, file ) );
			objects.Add( entry.Id, entry );
		}
		foreach ( var entry in objects.Values )
		{
			// No player varbits exist in Sandbox. Use the first visible form.
			if ( entry.Models.Length == 0 && entry.Variants != null )
			{
				foreach ( int child in entry.Variants )
				{
					if ( !objects.TryGetValue( child, out var form ) || form.Models.Length == 0 ) continue;
					entry.Models = form.Models;
					entry.Scale = form.Scale;
					entry.Colors = form.Colors;
					entry.Offset = form.Offset;
					entry.Mirror = form.Mirror;
					break;
				}
			}
			yield return entry;
		}

		using var input = cache.Configs( "item_configs" );
		using var items = JsonDocument.Parse( input );
		foreach ( var row in items.RootElement.EnumerateArray() )
		{
			// EquipmentSlot.WEAPON is slot 3. "Wield" alone includes shields and ammunition.
			if ( !row.TryGetProperty( "equipment_slot", out var slot ) || slot.ToString() != "3" ) continue;
			int item = int.Parse( row.GetProperty( "id" ).ToString() );
			var entry = new CatalogEntry( item ) { Weapon = true };
			entry.ReadItem( cache.File( 19, item >> 8, item & 255 ) );
			if ( entry.Models[0] < 0 && entry.linked >= 0 )
				entry.ReadItem( cache.File( 19, entry.linked >> 8, entry.linked & 255 ) );
			yield return entry;
		}
	}

	void Recolor( Buffer530 r )
	{
		Colors = new();
		for ( int i = r.Byte(); i > 0; i-- ) Colors[r.Short()] = r.Short();
	}

	static void Params( Buffer530 r )
	{
		for ( int i = r.Byte(); i > 0; i-- )
		{
			bool text = r.Byte() == 1;
			r.Skip( 3 );
			if ( text ) r.Text(); else r.Skip( 4 );
		}
	}

	void ReadObject( Buffer530 r )
	{
		for ( int op = r.Byte(); op != 0; op = r.Byte() )
		{
			switch ( op )
			{
				case 1:
					// Typed models are alternatives for different placements.
					int selected = -1;
					for ( int n = r.Byte(); n > 0; n-- )
					{
						int mesh = r.Short(), shape = r.Byte();
						if ( selected < 0 || shape == 10 ) selected = mesh;
					}
					if ( selected >= 0 ) Models = [selected];
					break;
				case 5: Models = r.Shorts( r.Byte() ); break;
				case 2: Name = r.Text(); break;
				case >= 30 and <= 34: r.Text(); break;
				case 40: Recolor( r ); break;
				case 41: r.Skip( r.Byte() * 4 ); break;
				case 42: r.Skip( r.Byte() ); break;
				case 62: Mirror = true; break;
				case 65: Scale.y = r.Short() / 128f; break;
				case 66: Scale.z = r.Short() / 128f; break;
				case 67: Scale.x = r.Short() / 128f; break;
				case 70: Offset.y = (short)r.Short(); break;
				case 71: Offset.z = -(short)r.Short(); break;
				case 72: Offset.x = -(short)r.Short(); break;
				case 77: case 92:
					r.Skip( 4 );
					int fallback = op == 92 ? r.Short() : 65535;
					Variants = [.. r.Shorts( r.Byte() + 1 ), fallback];
					break;
				case 79: r.Skip( 5 ); r.Skip( r.Byte() * 2 ); break;
				case 17: case 18: case 21: case 22: case 23: case 27: case 64: case 73: case 74:
				case 82: case >= 88 and <= 91: case >= 94 and <= 97: break;
				case 14: case 15: case 19: case 28: case 29: case 39: case 69: case 75: case 81: case 101: r.Skip( 1 ); break;
				case 24: case 60: case 68: case 93: case 102: r.Skip( 2 ); break;
				case 78: case 99: case 100: r.Skip( 3 ); break;
				case 249: Params( r ); break;
				default: throw new InvalidDataException( $"Scenery {id}: opcode {op}" );
			}
		}
	}

	void ReadItem( Buffer530 r )
	{
		int inventory = -1, held = -1, extra = -1, third = -1;
		for ( int op = r.Byte(); op != 0; op = r.Byte() )
		{
			switch ( op )
			{
				case 1: inventory = r.Short(); break;
				case 2: Name = r.Text(); break;
				case 3: case >= 30 and <= 39: r.Text(); break;
				case 97: linked = r.Short(); break;
				case 23: held = r.Short(); break;
				case 24: extra = r.Short(); break;
				case 78: third = r.Short(); break;
				case 40: Recolor( r ); break;
				case 41: r.Skip( r.Byte() * 4 ); break;
				case 42: r.Skip( r.Byte() ); break;
				case 11: case 16: case 65: break;
				case 96: case >= 113 and <= 115: r.Skip( 1 ); break;
				case >= 4 and <= 8: case 25: case 26: case 79: case >= 90 and <= 93: case 95:
				case 98: case >= 110 and <= 112: case 121: case 122: r.Skip( 2 ); break;
				case >= 125 and <= 130: r.Skip( 3 ); break;
				case 12: case >= 100 and <= 109: r.Skip( 4 ); break;
				case 249: Params( r ); break;
				default: throw new InvalidDataException( $"Item {id}: opcode {op}" );
			}
		}
		Models = held < 0 ? [inventory] : new[] { held, extra, third }.Where( x => x >= 0 ).ToArray();
	}
}
