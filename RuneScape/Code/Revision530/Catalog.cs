using System.Text.Json;

namespace RuneScape;

// Cache indices 16 (scenery) and 19 (items) use 256 definitions per group.
internal sealed class CatalogEntry( int id )
{
	public int Id => id;
	public string Name;
	public int Animation = -1;
	public bool Opens;
	public readonly List<string> Actions = new();
	public string Title => (Weapon ? "Weapon " : Item ? "Item " : "Object ") + (string.IsNullOrWhiteSpace( Name ) || Name == "null" ? id.ToString("D5") : $"{id:D5} {Name}");
	public int[] Models = [];
	public Dictionary<int,int> Colors;
	public Vector3 Scale = Vector3.One, Offset;
	public string PlacedModel(int shape) => Shapes != null && Shapes.TryGetValue(shape,out int part) && Models[0] != part
		? $"models/objects/{Id:D5}_{shape:D2}.vmdl" : Model;
	public CatalogEntry Variant(int part) => new(Id) { Models = [part], Colors = Colors, Textures = Textures, Name = Name,
		Scale = Scale, Offset = Offset, Mirror = Mirror, Animation = Animation };
	public int WallOffset = 16;
	public int ContourType, ContourAmount;
	public bool Contour => ContourType != 0;
	public bool Mirror, Weapon, Item, Melee, Shadow = true;
	public int RangedMax, AttackSequence;
	public int BlockWalk = 2;
	public int Width = 1, Length = 1, Sound = -1, Range, DelayMin, DelayMax, AttackTicks;
	public int[] RandomSounds = [];
	public Dictionary<int,int> Shapes;
	public Dictionary<int,int> Textures;
	public int[] Variants;
	int linked = -1;
	public string Category => Weapon ? "weapons" : Item ? "items" : "objects";
	public string Path => $"{Category}/{id:D5}";
	public string Model => $"models/{Category}/{id:D5}.vmdl";

	public static IEnumerable<CatalogEntry> Read( Cache530 cache )
	{
		foreach ( var obj in Objects(cache) ) yield return obj;

		using var input = cache.Configs( "item_configs" );
		using var items = JsonDocument.Parse( input );
		var equipment = new Dictionary<int,JsonElement>();
		foreach ( var row in items.RootElement.EnumerateArray() )
			if ( row.TryGetProperty( "equipment_slot", out var slot ) && slot.ToString() == "3" )
				equipment[int.Parse( row.GetProperty( "id" ).ToString() )] = row;
		foreach ( var (group, files) in cache.Table( 19 ) )
		foreach ( int file in files )
		{
			int item = group * 256 + file;
			var entry = new CatalogEntry( item ) { Item = true };
			if ( equipment.TryGetValue( item, out var row ) )
			{
				entry.Weapon = true;
				if ( row.TryGetProperty("attack_anims",out var sequences) )
					foreach ( string number in sequences.ToString().Split(',') )
						if ( int.TryParse(number,out int clip) && clip>0 ) { entry.AttackSequence=clip; break; }
				if ( row.TryGetProperty("weapon_interface",out var category) && int.TryParse(category.ToString(),out int style) &&
					style is >=16 and <=19 && row.TryGetProperty("attack_speed",out var delay) &&
					int.TryParse(delay.ToString(),out entry.AttackTicks) && entry.AttackTicks>0 )
				{
					int bonus = 0;
					if ( row.TryGetProperty("bonuses",out var stats) ) int.TryParse(stats.ToString().Split(',').ElementAtOrDefault(14),out bonus);
					// RangeSwingHandler, accurate style, level 99, no ammunition equipment slot.
					entry.RangedMax = (int)Math.Floor(0.5+(99+3+8)*Math.Max(64,bonus+64)/640.0);
				}
				// WeaponInterface.WeaponInterfaces ordinals. Require an actual configured
				// attack animation and speed, excluding projectiles and utility items.
				entry.Melee = row.TryGetProperty( "weapon_interface", out var type ) &&
					int.TryParse( type.ToString(), out var kind ) && kind is >= 1 and <= 11 or 14 or 15 or 22 or 23 &&
					row.TryGetProperty( "attack_speed", out var speed ) && int.TryParse( speed.ToString(), out entry.AttackTicks ) && entry.AttackTicks > 0 &&
					row.TryGetProperty( "attack_anims", out var clips ) && clips.ToString().Split( ',' ).Any( s => int.TryParse( s, out int clip ) && clip > 0 );
			}
			entry.ReadItem( cache.File( 19, group, file ) );
			if ( entry.Models[0] < 0 && entry.linked >= 0 )
				entry.ReadItem( cache.File( 19, entry.linked >> 8, entry.linked & 255 ) );
			yield return entry;
		}
	}

	public static IEnumerable<CatalogEntry> Objects(Cache530 cache)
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
					entry.Opens |= form.Opens;
					if ( entry.Actions.Count == 0 ) entry.Actions.AddRange(form.Actions);
					entry.Name ??= form.Name;
					entry.Scale = form.Scale;
					entry.Colors = form.Colors;
					entry.Offset = form.Offset;
					entry.Mirror = form.Mirror;
					entry.Textures = form.Textures;
					entry.Shapes = form.Shapes;
					entry.Animation = form.Animation;
					entry.ContourType = form.ContourType;
					entry.ContourAmount = form.ContourAmount;
					break;
				}
			}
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
					// RT4 keeps the first detail set when all floors are visible.
					int count = r.Byte();
					if ( Models.Length != 0 ) { r.Skip(count*3); break; }
					int selected = -1;
					for ( int n = count; n > 0; n-- )
					{
						int mesh = r.Short(), shape = r.Byte();
						(Shapes ??= new())[shape] = mesh;
						if ( selected < 0 || shape == 10 ) selected = mesh;
					}
					if ( selected >= 0 ) Models = [selected];
					break;
				case 5:
					int size = r.Byte();
					if ( Models.Length != 0 ) r.Skip(size*2);
					else Models = r.Shorts(size);
					break;
				case 2: Name = r.Text(); break;
				case >= 30 and <= 34:
					string action = r.Text();
					if ( string.IsNullOrWhiteSpace(action) || action.ToLowerInvariant() is "examine" or "hidden" or "null" ) break;
					Opens |= action == "Open";
					Actions.Add(action);
					break;
				case 40: Recolor( r ); break;
				case 41:
					Textures = new();
					for ( int i = r.Byte(); i > 0; i-- ) Textures[r.Short()] = r.Short();
					break;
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
				case 14: Width = r.Byte(); break;
				case 15: Length = r.Byte(); break;
				case 17: case 74: BlockWalk = 0; break;
				case 27: BlockWalk = 1; break;
				case 88: Shadow = false; break;
				case 78: Sound = r.Short(); Range = r.Byte(); break;
				case 79:
					DelayMin = r.Short(); DelayMax = r.Short(); Range = r.Byte();
					RandomSounds = r.Shorts( r.Byte() );
					break;
				case 21: ContourType = 1; break;
				case 81: ContourType = 2; ContourAmount = r.Byte()*256; break;
				case 93: ContourType = 3; ContourAmount = r.Short(); break;
				case 94: ContourType = 4; break;
				case 95: ContourType = 5; break;
				case 18: case 22: case 23: case 64: case 73:
				case 82: case >= 89 and <= 91: case 96: case 97: break;
				case 28: WallOffset = r.Byte(); break;
				case 19: case 29: case 39: case 69: case 75: case 101: r.Skip( 1 ); break;
				case 24: Animation = r.Short(); break;
				case 60: case 68: case 102: r.Skip( 2 ); break;
				case 99: case 100: r.Skip( 3 ); break;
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
				case 41:
					Textures = new();
					for ( int i = r.Byte(); i > 0; i-- ) Textures[r.Short()] = r.Short();
					break;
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
		Models = !Weapon || held < 0 ? [inventory] : new[] { held, extra, third }.Where( x => x >= 0 ).ToArray();
	}
}
