using System;
using System.Text;

namespace Nu2;

// GIZ "blowup" stores reusable scenery templates followed by their placements.
// Only the initial appearance is relevant here, not destruction or rewards.
internal sealed class Gizmos( byte[] bytes ) : BinaryData( bytes )
{
	int pos, end;

	int Take( int size )
	{
		if ( size < 0 || size > end - pos ) throw new InvalidDataException( "Truncated GIZ section" );
		pos += size;
		return pos - size;
	}

	string Text( int size ) => Encoding.Latin1.GetString( Data, Take( size ), size ).TrimEnd( '\0' );
	string Text() => Text( Data[Take( 1 )] );

	internal Dictionary<string, List<SceneData.Pose>> Read()
	{
		var result = new Dictionary<string, List<SceneData.Pose>>( StringComparer.OrdinalIgnoreCase );
		pos = 0;
		end = Data.Length;
		if ( Int( Take( 4 ) ) != 1 ) throw new InvalidDataException( "Unsupported GIZ file" );
		while ( pos < end )
		{
			int length = Int( Take( 4 ) );
			if ( length == 0 ) break;
			if ( length is < 1 or > 64 ) throw new InvalidDataException( "Invalid GIZ section name" );
			string name = Text( length );
			int size = Int( Take( 4 ) );
			int start = Take( size );
			if ( name != "blowup" || size == 0 ) continue;
			end = pos;
			pos = start;
			int version = Int( Take( 4 ) );
			if ( version is < 21 or > 31 ) throw new InvalidDataException( $"Unsupported blowup version {version}" );
			int templates = Count( Take( 4 ), 32 );
			int placements = Count( Take( 4 ), 100 );
			var models = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			for ( int i = 0; i < templates; i++ )
			{
				string key = Text();
				models[key] = Text();
				int references = version >= 27 ? 9 : version >= 26 ? 7 : 5;
				for ( int j = 0; j < references; j++ ) Text();
				Take( 13 );
				Text();
				Take( 10 );
				if ( Data[Take( 1 )] != 0 ) Take( 36 );
				for ( int j = 0; j < (version >= 22 ? 4 : 1); j++ ) Text();
				Take( 9 );
				Text();
				Text();
				if ( version >= 23 ) Take( 4 );
				if ( version >= 24 ) Take( 4 );
			}

			int stride = version switch { 31 => 118, 30 => 114, 28 => 114, >= 23 => 110, _ => 106 };
			for ( int i = 0; i < placements; i++ )
			{
				string key = Text();
				Text(); // instance name
				int p = Take( stride );
				if ( !models.TryGetValue( key, out var model ) || model.Length == 0 ) continue;
				if ( !result.TryGetValue( model, out var list ) ) result[model] = list = [];
				list.Add( SceneData.Pose.FromAngles( Point( p ), Short( p + 12 ), Short( p + 14 ), Short( p + 16 ) ) );
			}
			if ( pos != end ) throw new InvalidDataException( $"Unexpected blowup v{version} record size" );
			break;
		}
		return result;
	}
}
