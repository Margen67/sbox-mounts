using System;
using System.Text;

namespace Nu2;

public sealed class CompleteSaga : BaseGameMount
{
	const long AppId = 32440;
	public override string Ident => "lswtcs";
	public override string Title => "LEGO Star Wars: The Complete Saga";
	public override long? SteamAppId => AppId;
	BaseFileSystem files;
	readonly Dictionary<string, DatEntry> entries = new( StringComparer.OrdinalIgnoreCase );
	internal readonly Dictionary<string, string> Levels = new( StringComparer.OrdinalIgnoreCase );
	internal readonly Dictionary<string, string> Music = new( StringComparer.OrdinalIgnoreCase );

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) ) return;
		files = context.GetFileSystem( AppId );
		IsInstalled = files?.FileExists( "GAME.DAT" ) == true;
	}

	protected override void Shutdown()
	{
		entries.Clear();
		Levels.Clear();
		Music.Clear();
	}

	protected override Task Mount( MountContext context )
	{
		foreach ( var archive in files.FindFile( "", "*.DAT", false ).OrderBy( p => p, StringComparer.OrdinalIgnoreCase ) )
		{
			try
			{
				using var stream = files.OpenRead( archive );
				foreach ( var (path, entry) in DatEntry.Index( archive, stream ) ) entries[path] = entry;
			}
			catch ( Exception e )
			{
				Log.Warning( $"{archive}: {e.Message}" );
			}
		}

		foreach ( string path in entries.Keys )
		{
			if ( path.EndsWith( ".wav" ) ) context.Add( ResourceType.Sound, path, new AudioLoader( path, false ) );
			else if ( path.EndsWith( ".ghg" ) || path.EndsWith( ".gsc" ) )
			{
				string stem = path.EndsWith( "_pc.gsc" ) ? path[..^7] : path[..^4];
				if ( path.StartsWith( "levels/" ) && entries.ContainsKey( stem + ".ter" ) )
				{
					Levels.TryAdd( System.IO.Path.GetFileName( stem ), $"mount://{Ident}/{stem}.scene" );
					context.Add( ResourceType.Scene, stem, new LevelLoader( path, stem ) );
				}
				else context.Add( ResourceType.Model, path, new ModelLoader( path ) );
			}
		}

		foreach ( var file in files.FindFile( "Audio", "*.OGG", true ) )
		{
			string path = "Audio/" + file.Replace( '\\', '/' );
			context.Add( ResourceType.Sound, path, new AudioLoader( path, true ) );
			Music.TryAdd( System.IO.Path.GetFileNameWithoutExtension( path ), $"mount://{Ident}/{path}.vsnd" );
		}
		IsMounted = entries.Count > 0;
		Log.Info( $"TCS indexed {entries.Count} archive files, {Levels.Count} levels and {Music.Count} loose audio tracks" );
		return Task.CompletedTask;
	}

	internal byte[] Read( string path )
	{
		var entry = entries[path];
		using var stream = files.OpenRead( entry.Archive );
		return entry.Read( stream );
	}

	internal Dictionary<string, List<SceneData.Pose>> Props( string stem )
	{
		if ( !entries.ContainsKey( stem + ".giz" ) ) return null;
		try
		{
			return new Gizmos( Read( stem + ".giz" ) ).Read();
		}
		catch ( Exception e )
		{
			Log.Warning( $"{stem}.giz: {e.Message}" );
			return null;
		}
	}

	internal byte[] Lights( string stem ) => entries.ContainsKey( stem + ".rtl" ) ? Read( stem + ".rtl" ) : null;

	internal string Definitions( string stem ) => entries.ContainsKey( stem + ".txt" )
		? Encoding.Latin1.GetString( Read( stem + ".txt" ) ) : "";

	sealed class AudioLoader( string path, bool loose ) : ResourceLoader<CompleteSaga>
	{
		protected override object Load()
		{
			if ( !loose ) return SoundFile.FromWav( Path, Host.Read( path ) );
			using var stream = Host.files.OpenRead( path );
			if ( stream.Length > 128 * 1024 * 1024 ) throw new InvalidDataException( path );
			var data = new byte[stream.Length];
			stream.ReadExactly( data );
			return SoundFile.FromOgg( Path, data, new SoundFile.LoadOptions { Loop = path.StartsWith( "Audio/_MUSIC/", StringComparison.OrdinalIgnoreCase ) } );
		}
	}

	sealed class ModelLoader( string path ) : ResourceLoader<CompleteSaga>
	{
		protected override object Load() => new SceneData( Host.Read( path ) ).Build( Path, null );
	}
}
