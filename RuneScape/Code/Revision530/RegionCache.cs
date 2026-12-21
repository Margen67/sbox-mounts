namespace RuneScape;

internal static class RegionCache
{
	public static byte[] Read(int group,byte[] packed,int expanded,Func<byte[]> decode)
	{
		string path = $"rs/maps/{group:D5}.bin";
		try
		{
			if ( FileSystem.Data.FileExists(path) )
			{
				using var input = FileSystem.Data.OpenRead(path);
				if ( input.Length == packed.Length+expanded )
				{
					var original = new byte[packed.Length];
					input.ReadExactly(original);
					if ( original.AsSpan().SequenceEqual(packed) )
					{
						var output = new byte[expanded];
						input.ReadExactly(output);
						return output;
					}
				}
			}
		}
		catch ( IOException ) { }

		var result = decode();
		// The BZip2 decoder reuses the expanded length field for its header.
		System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(packed.AsSpan(5),expanded);
		try
		{
			FileSystem.Data.CreateDirectory("rs/maps");
			using var file = FileSystem.Data.OpenWrite(path);
			file.SetLength(0);
			file.Write(packed);
			file.Write(result);
		}
		catch ( IOException ) { }
		return result;
	}
}
