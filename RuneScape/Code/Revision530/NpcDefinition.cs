using System.Text.Json;

namespace RuneScape;

internal sealed class NpcDefinition( int id )
{
	public int Id => id;
	public string Name = $"NPC {id}";
	public string Model => $"models/npcs/{Id:D5}.vmdl";
	public string Prefab => Id.ToString( "D5" );
	public int[] Models = [];
	public int[] Children = [];
	public Dictionary<int,int> Colors = new(), Textures = new();
	public Dictionary<int,Vector3> Offsets = new();
	public bool Attack, Aggressive, Mobile, ObjectNpc;
	public bool GoblinRig => Bas == 86;
	bool talk, stats, resourceAction;
	int movementFlags;
	public string Title => "NPC " + (string.IsNullOrEmpty( Name ) || Name == "null" ? Prefab : $"{Prefab} {Name}");
	public int Bas = -1, Width = 128, Height = 128;
	public int Roam = 11;
	public int Hp = 1, Strength = 1, AttackTicks = 4, Melee = -1, Hurt = -1, Death = -1;
	public int StrengthBonus;
	public int MaxHit => Math.Max( 1, (int)Math.Floor( 0.5 + (Strength + 9) * (StrengthBonus + 64) / 640.0 ) );
	public int[] Audio = [];

	public static Dictionary<int,NpcDefinition> Load( Cache530 cache, Dictionary<(int,int),List<Placement>> placements = null )
	{
		var all = new Dictionary<int,NpcDefinition>();
		foreach ( var (group, files) in cache.Table( 18 ) )
		{
			foreach ( int file in files )
			{
				int id = group * 128 + file;
				var npc = new NpcDefinition( id );
				npc.Read( cache.File( 18, group, file ) );
				all.Add( id, npc );
			}
		}

		// Join server values once, before registering any lazy prefab loaders.
		using var stream = cache.Configs();
		using var document = JsonDocument.Parse( stream );
		foreach ( var row in document.RootElement.EnumerateArray() )
		{
			int Number( string key, int fallback = -1 ) =>
				row.TryGetProperty( key, out var value ) && int.TryParse( value.ToString(), out int n ) ? n : fallback;
			int Animation( string key ) => Number( key ) is > 0 and var clip ? clip : -1;
			if ( !all.TryGetValue( Number( "id" ), out var npc ) ) continue;
			npc.Aggressive = row.TryGetProperty( "aggressive", out var aggressive ) && bool.TryParse( aggressive.ToString(), out var attacks ) && attacks;
			npc.stats = Number( "lifepoints" ) > 0;
			npc.Hp = Math.Max( 1, Number( "lifepoints", 1 ) );
			npc.Roam = Math.Max(0,Number("movement_radius",11));
			npc.Strength = Number( "strength_level", 1 );
			npc.AttackTicks = Math.Max( 1, Number( "attack_speed", 4 ) );
			if ( row.TryGetProperty( "bonuses", out var bonuses ) )
				int.TryParse( bonuses.ToString().Split( ',' ).ElementAtOrDefault( 11 ), out npc.StrengthBonus );
			npc.Melee = Animation( "melee_animation" );
			npc.Hurt = Animation( "defence_animation" );
			npc.Death = Animation( "death_animation" );
			if ( row.TryGetProperty( "combat_audio", out var audio ) )
				npc.Audio = audio.ToString().Split( ',' ).Select( x => int.TryParse( x, out int n ) ? n : -1 ).ToArray();
		}
		// The fourth field in every server spawn specifies whether that
		// placement walks. A definition can have both stationary and roaming spawns.
		using var spawns = cache.Configs( "npc_spawns" );
		using var locations = JsonDocument.Parse( spawns );
		var walks = new Dictionary<int,bool>();
		foreach ( var row in locations.RootElement.EnumerateArray() )
		{
			int number = int.Parse( row.GetProperty( "npc_id" ).ToString() );
			bool moves = false;
			foreach ( var location in row.GetProperty( "loc_data" ).ToString().Split( '}' ) )
			{
				int start = location.IndexOf( '{' );
				if ( start < 0 ) continue;
				var fields = location[(start+1)..].Split( ',' );
				if ( fields.Length < 5 ) continue;
				bool mobile = fields[3].Trim() == "1";
				moves |= mobile;
				if ( placements == null ) continue;
				int x = int.Parse( fields[0] ), y = int.Parse( fields[1] );
				var key = (x>>6,y>>6);
				if ( !placements.TryGetValue( key, out var list ) ) placements[key] = list = new();
				list.Add( new( number,x,y,int.Parse( fields[2] ),mobile,int.Parse( fields[4] ) ) );
			}
			walks[number] = moves || walks.GetValueOrDefault( number );
		}
		foreach ( var npc in all.Values )
		{
			if ( !npc.Attack && !npc.stats ) npc.Hp = 3;
			bool hasWalk = false;
			if ( npc.Bas >= 0 && cache.Table( 2 )[32].Contains( npc.Bas ) )
			{
				var bas = cache.File( 2, 32, npc.Bas );
				if ( bas.Remaining >= 6 )
				{
					bas.Skip( bas.Remaining - 5 );
					int idle = bas.Short(), walk = bas.Short();
					hasWalk = walk != 65535 && walk != idle;
				}
			}
			npc.Mobile = hasWalk && walks.GetValueOrDefault( npc.Id, (npc.movementFlags & 2) != 0 );
			npc.ObjectNpc = !npc.Attack && !npc.Aggressive && npc.Melee < 0 && !npc.talk && !npc.stats &&
				(npc.Name == "Fishing spot" || npc.resourceAction || (!npc.Mobile && npc.Bas < 0));
		}
		return all;
	}

	void Read( Buffer530 r )
	{
		for ( int op = r.Byte(); op != 0; op = r.Byte() )
		{
			switch ( op )
			{
				case 1: Models = r.Shorts( r.Byte() ).Where( m => m != 65535 ).ToArray(); break;
				case 2: Name = r.Text(); break;
				case >= 30 and <= 34:
					string option = r.Text().ToLowerInvariant();
					Attack |= option == "attack";
					talk |= option is "talk-to" or "talk" or "trade" or "bank";
					resourceAction |= option is "net" or "lure" or "bait" or "cage" or "harpoon" or "fish" or "rod" or "big net" or "small net" or "mine" or "chop down";
					break;
				case 119: movementFlags = r.Byte(); break;
				case 40:
					for ( int i = r.Byte(); i > 0; i-- ) Colors[r.Short()] = r.Short();
					break;
				case 97: Width = r.Short(); break;
				case 98: Height = r.Short(); break;
				case 106: case 118:
					r.Skip( op == 118 ? 6 : 4 );
					Children = r.Shorts( r.Byte() + 1 );
					break;
				case 121:
					for ( int i = r.Byte(); i > 0; i-- )
						Offsets[r.Byte()] = new Vector3( (sbyte)r.Byte(), (sbyte)r.Byte(), (sbyte)r.Byte() );
					break;
				case 127: Bas = r.Short(); break;
				// The revision 530 record for Ak-Haranu ends in an unrecognized extension.
				case 159 when id == 1688: return;
				case 249:
					for ( int i = r.Byte(); i > 0; i-- )
					{
						bool text = r.Byte() == 1;
						r.Skip( 3 );
						if ( text ) r.Text(); else r.Skip( 4 );
					}
					break;
				case 93: case 99: case 107: case 109: case 111: break;
				case 12: case 100: case 101: case 125: case 128: r.Skip( 1 ); break;
				case >= 13 and <= 16: case 95: case 102: case 103: case 114: case 115:
				case 122: case 123: case 126: case 137: case 138: r.Skip( 2 ); break;
				case 135: case 136: r.Skip( 3 ); break;
				case 113: r.Skip( 4 ); break;
				case 17: r.Skip( 8 ); break;
				case 134: r.Skip( 9 ); break;
				case 41: for ( int i = r.Byte(); i > 0; i-- ) Textures[r.Short()] = r.Short(); break;
				case 42: r.Skip( r.Byte() ); break;
				case 60: r.Skip( 2 * r.Byte() ); break;
				default: throw new InvalidDataException( $"NPC {id}: unknown opcode {op}" );
			}
		}
	}
}

internal readonly record struct Placement( int Id, int X, int Y, int Plane, bool Mobile, int Facing );
