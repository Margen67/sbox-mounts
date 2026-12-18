using System.Text.Json;

namespace RuneScape;

internal sealed class NpcDefinition( int id )
{
	public int Id => id;
	public string Name = $"NPC {id}";
	public string Model => Id == 1769 ? "models/goblin.vmdl" : $"models/npcs/{Id / 100:D2}/{Id}.vmdl";
	public string Prefab => Id == 1769 ? "lumbridge_goblin" : Id.ToString();
	public int[] Models = [];
	public int[] Children = [];
	public Dictionary<int,int> Colors = new();
	public Dictionary<int,Vector3> Offsets = new();
	public bool Attack;
	public int Bas = -1, Width = 128, Height = 128;
	public int Hp = 1, Strength = 1, AttackTicks = 4, Melee = -1, Hurt = -1, Death = -1;
	public int StrengthBonus;
	public int MaxHit => Math.Max( 1, (int)Math.Floor( 0.5 + (Strength + 9) * (StrengthBonus + 64) / 640.0 ) );
	public int[] Audio = [];

	public static Dictionary<int,NpcDefinition> Load( Cache530 cache )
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
			if ( !all.TryGetValue( Number( "id" ), out var npc ) ) continue;
			npc.Hp = Math.Max( 1, Number( "lifepoints", 1 ) );
			npc.Strength = Number( "strength_level", 1 );
			npc.AttackTicks = Math.Max( 1, Number( "attack_speed", 4 ) );
			if ( row.TryGetProperty( "bonuses", out var bonuses ) )
				int.TryParse( bonuses.ToString().Split( ',' ).ElementAtOrDefault( 11 ), out npc.StrengthBonus );
			npc.Melee = Number( "melee_animation" );
			npc.Hurt = Number( "defence_animation" );
			npc.Death = Number( "death_animation" );
			if ( row.TryGetProperty( "combat_audio", out var audio ) )
				npc.Audio = audio.ToString().Split( ',' ).Select( x => int.TryParse( x, out int n ) ? n : -1 ).ToArray();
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
				case >= 30 and <= 34: Attack |= r.Text().Equals( "Attack", StringComparison.OrdinalIgnoreCase ); break;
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
				case 12: case 100: case 101: case 119: case 125: case 128: r.Skip( 1 ); break;
				case >= 13 and <= 16: case 95: case 102: case 103: case 114: case 115:
				case 122: case 123: case 126: case 137: case 138: r.Skip( 2 ); break;
				case 135: case 136: r.Skip( 3 ); break;
				case 113: r.Skip( 4 ); break;
				case 17: r.Skip( 8 ); break;
				case 134: r.Skip( 9 ); break;
				case 41: r.Skip( 4 * r.Byte() ); break;
				case 42: r.Skip( r.Byte() ); break;
				case 60: r.Skip( 2 * r.Byte() ); break;
				default: throw new InvalidDataException( $"NPC {id}: unknown opcode {op}" );
			}
		}
	}
}
